using System.Security.Cryptography;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Infrastructure;
using ImmunoCare.Infrastructure.Context;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// A throwaway database on a real PostgreSQL server, set up the way production is:
/// <list type="bullet">
/// <item>the server account from <see cref="ServerVariable"/> is the migration owner (it creates the database);</item>
/// <item>a separate runtime login gets its rights through <see cref="IDatabaseMigrator.GrantRuntimeAccessAsync"/>;</item>
/// <item>the demo data is seeded (DEMO with crew, NEWCO empty), the standard roles synced, and one DEMO user created.</item>
/// </list>
/// The server account needs CREATEDB and CREATEROLE. Database and login are dropped at the end.
/// </summary>
public sealed class TestDatabase : IAsyncLifetime
{
    public const string ServerVariable = "IMMUNOCARE_TEST_DATABASE";
    public const string RequireVariable = "IMMUNOCARE_REQUIRE_DATABASE_TESTS";

    public static string? ServerConnectionString =>
        Environment.GetEnvironmentVariable(ServerVariable) is { Length: > 0 } value ? value : null;

    public static bool Required =>
        string.Equals(Environment.GetEnvironmentVariable(RequireVariable), "true", StringComparison.OrdinalIgnoreCase);

    private readonly string suffix = Guid.NewGuid().ToString("N")[..10];

    public string DatabaseName => $"immunocare_test_{suffix}";

    public string RuntimeRole => $"immunocare_test_rt_{suffix}";

    public string OwnerConnectionString { get; private set; } = "";

    public string RuntimeConnectionString { get; private set; } = "";

    public int DemoClientId { get; private set; }

    public int NewClientId { get; private set; }

    public int DemoUserId { get; private set; }

    public async Task InitializeAsync()
    {
        if (ServerConnectionString is not { } server)
        {
            if (Required)
            {
                throw new InvalidOperationException($"{RequireVariable} is true but {ServerVariable} is not set.");
            }

            return;
        }

        // Letters and digits only: safe inside the DDL below, which cannot take parameters.
        var runtimePassword = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        await ExecuteOnServerAsync(
            $"""CREATE DATABASE "{DatabaseName}";""",
            $"""CREATE ROLE "{RuntimeRole}" LOGIN PASSWORD '{runtimePassword}';""");

        OwnerConnectionString = new NpgsqlConnectionStringBuilder(server) { Database = DatabaseName }.ConnectionString;
        RuntimeConnectionString = new NpgsqlConnectionStringBuilder(server)
        {
            Database = DatabaseName,
            Username = RuntimeRole,
            Password = runtimePassword,
        }.ConnectionString;

        await using var owner = Services(OwnerConnectionString);
        await using (var scope = owner.CreateAsyncScope())
        {
            var migrator = scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>();
            await migrator.MigrateAsync(CancellationToken.None);
            await migrator.GrantRuntimeAccessAsync(RuntimeRole, CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<IDemoDataSeeder>().SeedAsync(CancellationToken.None);
            await scope.ServiceProvider.GetRequiredService<ISystemRoleSync>().SyncAllClientsAsync(CancellationToken.None);
        }

        await using (var connection = new NpgsqlConnection(OwnerConnectionString))
        {
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand("""SELECT "Id", "Code" FROM "Clients" """, connection);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                if (reader.GetString(1) == "DEMO") DemoClientId = reader.GetInt32(0);
                if (reader.GetString(1) == "NEWCO") NewClientId = reader.GetInt32(0);
            }
        }

        await using (var scope = owner.CreateAsyncScope())
        {
            var created = await scope.ServiceProvider.GetRequiredService<IUserAccounts>().CreateAsync(
                new NewUser("DEMO", "db.test@demo.example", "DB Test", Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), SystemRoles.Administrator),
                CancellationToken.None);
            DemoUserId = created.UserId ?? throw new InvalidOperationException($"Test user not created: {created.Outcome}.");
        }

    }

    public async Task DisposeAsync()
    {
        if (ServerConnectionString is null || OwnerConnectionString.Length == 0)
        {
            return;
        }

        NpgsqlConnection.ClearAllPools();
        await ExecuteOnServerAsync(
            $"""DROP DATABASE IF EXISTS "{DatabaseName}" WITH (FORCE);""",
            $"""DROP ROLE IF EXISTS "{RuntimeRole}";""");
    }

    /// <summary>The application's services on the given connection (owner or runtime), as the API wires them.</summary>
    public static ServiceProvider Services(string connectionString, Action<IServiceCollection>? configure = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [$"ConnectionStrings:{DependencyInjection.ConnectionStringName}"] = connectionString,
                // Step 4: files in memory (one store per service provider), never on a disk.
                ["Attachments:Storage:Provider"] = "InMemory",
            })
            .Build();
        var services = new ServiceCollection().AddLogging().AddInfrastructure(configuration);
        // The API brings the signed-in user's permissions; without a test's own, there are none.
        services.AddScoped<ICurrentPermissions, NoPermissions>();
        configure?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private sealed class NoPermissions : ICurrentPermissions
    {
        public bool Has(string permission) => false;
    }

    /// <summary>A scope acting for a client (and user), like one API request.</summary>
    public static AsyncServiceScope Request(ServiceProvider services, int? clientId, int? userId = null)
    {
        var scope = services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<RequestContext>();
        if (clientId is { } client) context.SetClient(client);
        if (userId is { } user) context.SetUser(user);
        return scope;
    }

    public async Task<T> ScalarAsync<T>(string sql, string? connectionString = null)
    {
        await using var connection = new NpgsqlConnection(connectionString ?? OwnerConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>
    /// Verifies the request's documents pending review, as a reviewer would before approving (document verification,
    /// D4): approval is refused while a needed document isn't verified.
    /// </summary>
    public async Task VerifyDocumentsAsync(int requestId, int reviewerId) => Assert.Null(await TryExecuteAsync(OwnerConnectionString, $$"""
        UPDATE "MedicalRequestAttachments" SET "VerificationStatus" = 'Verified', "ReviewedBy" = {{reviewerId}}, "ReviewedAt" = now()
        WHERE "MedicalRequestId" = {{requestId}} AND "VerificationStatus" = 'PendingReview'
        """));

    /// <summary>Runs SQL and returns the PostgreSQL error code, or null when it succeeded.</summary>
    public static async Task<string?> TryExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        try
        {
            // The migration tests send every migration as one command, which can pass Npgsql's 30 seconds on a busy computer.
            await using var command = new NpgsqlCommand(sql, connection) { CommandTimeout = 180 };
            await command.ExecuteNonQueryAsync();
            return null;
        }
        catch (PostgresException exception)
        {
            return exception.SqlState;
        }
    }

    private static async Task ExecuteOnServerAsync(params string[] statements)
    {
        await using var connection = new NpgsqlConnection(ServerConnectionString);
        await connection.OpenAsync();
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class DatabaseCollection : ICollectionFixture<TestDatabase>
{
    public const string Name = "Real database";
}
