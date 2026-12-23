using ImmunoCare.Infrastructure.Persistence.Seeding;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--seed-staging-fixtures</c> (Staging only, environments.md Module 6): fills an empty staging database with
/// the fictional demo records and exits without starting the HTTP server. It never migrates: run --migrate first.
/// Errors print only their type, never connection details.
/// </summary>
internal static class SeedStagingFixturesCommand
{
    public const string Flag = "--seed-staging-fixtures";

    /// <summary>Why the command refuses to run in this environment, or null in Staging.</summary>
    public static string? Refusal(IHostEnvironment environment) => StagingFixtures.Refusal(environment.EnvironmentName, Flag);

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await using var scope = services.CreateAsyncScope();

            Console.WriteLine("Seeding the staging fixtures (fictional records)...");
            var result = await StagingFixtures.SeedAsync(scope.ServiceProvider, timeout.Token);
            if (result.PendingMigrations.Count > 0)
            {
                Console.Error.WriteLine($"The database lacks {result.PendingMigrations.Count} migration(s): run --migrate first. Nothing was changed.");
                return 1;
            }

            if (!result.Seeded)
            {
                Console.WriteLine("The database already contains clients. Nothing was changed.");
                return 0;
            }

            foreach (var (table, rows) in result.RowCounts)
            {
                Console.WriteLine($"  {table,-22} {rows,6:N0} rows");
            }

            Console.WriteLine($"  Cost estimates         {result.EstimatesAdded,6:N0}");
            Console.WriteLine("Staging fixtures seeded. Create sign-in accounts with --create-user.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Seeding the staging fixtures failed ({exception.GetType().Name}).");
            return 1;
        }
    }
}
