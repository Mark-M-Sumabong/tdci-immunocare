using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.CrewRecords;
using Npgsql;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--migrate</c>, the deployment step that runs once per release before the new version gets traffic:
/// <list type="number">
/// <item>Applies pending migrations with the migration owner's account (<c>ConnectionStrings:ImmunoCareMigrations</c>).</item>
/// <item>Gives the runtime account (<c>Database:RuntimeRole</c>) data access only, covering any new tables.</item>
/// <item>Brings the crew medical records up to date (<see cref="ICrewRecordMaintenance"/>), so the new version starts with them.</item>
/// </list>
/// Safe to run again. Exits without starting the HTTP server; exit code 0 on success. Connection details are
/// never printed.
/// </summary>
internal static class MigrateCommand
{
    public const string Flag = "--migrate";
    public const string MigrationsConnectionStringName = "ImmunoCareMigrations";
    public const string RuntimeRoleSetting = "Database:RuntimeRole";

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Before the host is built: makes the migration owner's connection the one the database services use, for this
    /// command only. Returns an error to print, or null.
    /// </summary>
    public static string? UseMigrationConnection(ConfigurationManager configuration, bool isDevelopment)
    {
        var owner = configuration.GetConnectionString(MigrationsConnectionStringName);
        if (string.IsNullOrWhiteSpace(owner))
        {
            // Development keeps one account (the developer owns the local database).
            return isDevelopment
                ? null
                : $"ConnectionStrings:{MigrationsConnectionStringName} is not set. Outside Development, migrations run with the migration owner's account, never the runtime account.";
        }

        configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            [$"ConnectionStrings:{Infrastructure.DependencyInjection.ConnectionStringName}"] = owner,
        });
        return null;
    }

    public static async Task<int> RunAsync(IServiceProvider services, IConfiguration configuration, bool isDevelopment)
    {
        var runtimeRole = configuration[RuntimeRoleSetting];
        if (string.IsNullOrWhiteSpace(runtimeRole) && !isDevelopment)
        {
            Console.Error.WriteLine($"{RuntimeRoleSetting} is not set. Outside Development, the runtime account's rights must be set after every migration. Nothing was changed.");
            return 1;
        }

        try
        {
            using var timeout = new CancellationTokenSource(Timeout);
            await using var scope = services.CreateAsyncScope();
            var migrator = scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>();

            var pending = await migrator.GetPendingMigrationsAsync(timeout.Token);
            if (pending.Count == 0)
            {
                Console.WriteLine("The database schema is up to date.");
            }
            else
            {
                Console.WriteLine($"Applying {pending.Count} migration(s):");
                foreach (var migration in pending)
                {
                    Console.WriteLine($"  {migration}");
                }

                await migrator.MigrateAsync(timeout.Token);
                Console.WriteLine("Migrations applied.");
            }

            if (string.IsNullOrWhiteSpace(runtimeRole))
            {
                Console.WriteLine($"{RuntimeRoleSetting} is not set: runtime rights unchanged (Development).");
            }
            else
            {
                await migrator.GrantRuntimeAccessAsync(runtimeRole, timeout.Token);
                Console.WriteLine($"Runtime role '{runtimeRole}': data access set (no schema changes, log tables append-only).");
            }

            // The schema is ready either way, and the API tries this again when it starts, so it never fails the deployment.
            await RebuildCrewProfilesCommand.RunAsync(services);
            return 0;
        }
        catch (RuntimeAccessException exception)
        {
            Console.Error.WriteLine($"Migration finished, but runtime rights were not set: {exception.Message}");
            return 1;
        }
        catch (PostgresException exception)
        {
            // The database's own error code and message name objects, never credentials.
            Console.Error.WriteLine($"Migration failed: {exception.SqlState} {exception.MessageText}");
            return 1;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Migration failed ({exception.GetType().Name}).");
            return 1;
        }
    }
}
