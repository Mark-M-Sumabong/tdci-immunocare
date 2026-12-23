using System.Security.Cryptography;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Infrastructure.Persistence.Seeding;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace ImmunoCare.DatabaseTests;

/// <summary>
/// Environments, Module 6: --seed-staging-fixtures on a new, empty database, the way staging runs it: migrated by the
/// migration owner, then seeded with the runtime account, which can't change the schema.
/// </summary>
public sealed class StagingFixturesTests
{
    private const string Flag = "--seed-staging-fixtures";

    [Theory]
    [InlineData("Staging")]
    [InlineData("staging")]
    public void InStaging_TheFixturesMayBeSeeded(string environment) => Assert.Null(StagingFixtures.Refusal(environment, Flag));

    [Theory]
    [InlineData("Production", "must never reach production")]
    [InlineData("Testing", "must never reach production")]
    [InlineData("Prod", "must never reach production")]
    [InlineData("Development", "use --seed-demo-data")]
    public void Elsewhere_TheyAreRefused(string environment, string expected)
    {
        var refusal = StagingFixtures.Refusal(environment, Flag);

        Assert.NotNull(refusal);
        Assert.Contains("only runs in the Staging environment", refusal);
        Assert.Contains(expected, refusal);
    }

    [DatabaseFact]
    public async Task OnAnEmptyMigratedDatabase_TheRuntimeAccountSeedsFictionalRecords_Once()
    {
        await using var database = await EmptyDatabase.CreateAsync();
        await using (var owner = TestDatabase.Services(database.Owner))
        await using (var scope = owner.CreateAsyncScope())
        {
            var migrator = scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>();
            await migrator.MigrateAsync(CancellationToken.None);
            await migrator.GrantRuntimeAccessAsync(database.RuntimeRole, CancellationToken.None);
        }

        await using var runtime = TestDatabase.Services(database.Runtime);
        StagingFixtureResult first;
        await using (var scope = runtime.CreateAsyncScope())
        {
            first = await StagingFixtures.SeedAsync(scope.ServiceProvider, CancellationToken.None);
        }

        Assert.Empty(first.PendingMigrations);
        Assert.True(first.Seeded);
        Assert.True(first.RowCounts.Values.Sum() > 0);
        // The PEME policy and prices are there, so requests created in staging are priced. The seeded requests have no
        // package, so the backfill finds nothing to price, as on a fresh developer database.
        Assert.True(await ScalarAsync<long>(database.Owner, """SELECT count(*) FROM "ClinicPriceListItems" """) > 0);
        Assert.True(await ScalarAsync<long>(database.Owner, """SELECT count(*) FROM "CoveragePolicies" """) > 0);
        Assert.Equal(
            (long)first.EstimatesAdded,
            await ScalarAsync<long>(database.Owner, """SELECT count(*) FROM "MedicalRequestCostEstimates" """));
        // Every company is labelled fictional, and no sign-in account was created.
        Assert.Equal(0L, await ScalarAsync<long>(database.Owner, """SELECT count(*) FROM "Clients" WHERE "Name" NOT LIKE '%(fictional%'"""));
        Assert.Equal(0L, await ScalarAsync<long>(database.Owner, """SELECT count(*) FROM "Users" """));

        await using (var scope = runtime.CreateAsyncScope())
        {
            var again = await StagingFixtures.SeedAsync(scope.ServiceProvider, CancellationToken.None);
            Assert.False(again.Seeded);
        }
    }

    [DatabaseFact]
    public async Task WithAPendingMigration_NothingIsWritten()
    {
        await using var database = await EmptyDatabase.CreateAsync();
        await using var owner = TestDatabase.Services(database.Owner);
        await using var scope = owner.CreateAsyncScope();

        var result = await StagingFixtures.SeedAsync(scope.ServiceProvider, CancellationToken.None);

        Assert.NotEmpty(result.PendingMigrations);
        Assert.False(result.Seeded);
        Assert.Equal(0L, await ScalarAsync<long>(database.Owner, """SELECT count(*) FROM pg_tables WHERE schemaname = 'public'"""));
    }

    private static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return (T)(await command.ExecuteScalarAsync())!;
    }

    /// <summary>A new database with nothing in it, and a runtime login with no rights yet; both dropped at the end.</summary>
    private sealed class EmptyDatabase : IAsyncDisposable
    {
        private readonly string name;

        private EmptyDatabase(string name, string runtimeRole, string owner, string runtime)
        {
            this.name = name;
            RuntimeRole = runtimeRole;
            Owner = owner;
            Runtime = runtime;
        }

        public string RuntimeRole { get; }

        public string Owner { get; }

        public string Runtime { get; }

        public static async Task<EmptyDatabase> CreateAsync()
        {
            var server = TestDatabase.ServerConnectionString!;
            var suffix = Guid.NewGuid().ToString("N")[..10];
            var name = $"immunocare_test_stg_{suffix}";
            var role = $"immunocare_test_stgrt_{suffix}";
            // Letters and digits only: safe inside the DDL below, which can't take parameters.
            var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            await ExecuteAsync(server, $"""CREATE DATABASE "{name}";""", $"""CREATE ROLE "{role}" LOGIN PASSWORD '{password}';""");
            return new EmptyDatabase(
                name,
                role,
                new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString,
                new NpgsqlConnectionStringBuilder(server) { Database = name, Username = role, Password = password }.ConnectionString);
        }

        public async ValueTask DisposeAsync()
        {
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync(
                TestDatabase.ServerConnectionString!,
                $"""DROP DATABASE IF EXISTS "{name}" WITH (FORCE);""",
                $"""DROP ROLE IF EXISTS "{RuntimeRole}";""");
        }

        private static async Task ExecuteAsync(string connectionString, params string[] statements)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync();
            foreach (var sql in statements)
            {
                await using var command = new NpgsqlCommand(sql, connection);
                await command.ExecuteNonQueryAsync();
            }
        }
    }
}
