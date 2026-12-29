using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.CrewRecords;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--rebuild-crew-profiles</c>: writes the records of requests finalized without one and works every crew
/// member's profile out again, e.g. after the requirements matrix was changed. Safe to run again, also while the API is
/// running. Exits without starting the HTTP server. Prints counts only.
/// </summary>
internal static class RebuildCrewProfilesCommand
{
    public const string Flag = "--rebuild-crew-profiles";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(30));
            await using var scope = services.CreateAsyncScope();
            return Report(await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(timeout.Token));
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Rebuilding the crew profiles failed ({exception.GetType().Name}).");
            return 1;
        }
    }

    /// <summary>Prints the counts; 1 when a request's record couldn't be written.</summary>
    public static int Report(CrewRecordMaintenanceResult result)
    {
        Console.WriteLine($"Crew records: {result.RecordsAdded:N0} added from finalized requests, {result.ProfilesChanged:N0} profiles changed.");
        if (result.RecordsFailed == 0)
        {
            return 0;
        }

        Console.Error.WriteLine($"{result.RecordsFailed:N0} finalized request(s) have no record yet; the log names them. They are tried again at the next start.");
        return 1;
    }
}

/// <summary>
/// Handles <c>--seed-demo-crew-records</c> (Development only): applies pending migrations, then gives the demo client's
/// crew fictional medical records, so the hub can be checked against known figures. Crew who already have a record are
/// left alone, and running it again changes nothing.
/// </summary>
internal static class SeedDemoCrewRecordsCommand
{
    public const string Flag = "--seed-demo-crew-records";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await using var scope = services.CreateAsyncScope();

            Console.WriteLine("Applying database migrations...");
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().MigrateAsync(timeout.Token);

            // The real records first, so nobody who has one gets a fictional one.
            RebuildCrewProfilesCommand.Report(await scope.ServiceProvider.GetRequiredService<ICrewRecordMaintenance>().RunAsync(timeout.Token));

            Console.WriteLine("Seeding fictional crew medical records...");
            var result = await scope.ServiceProvider.GetRequiredService<IDemoCrewRecordSeeder>().SeedAsync(timeout.Token);
            if (!result.Ready)
            {
                Console.WriteLine("The database has no demo client with an active user. Nothing was added.");
                return 0;
            }

            Console.WriteLine($"  Records added              {result.RecordsAdded,6:N0}");
            Console.WriteLine($"  Crew left without a record {result.WithoutRecord,6:N0}");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Seeding the demo crew records failed ({exception.GetType().Name}).");
            return 1;
        }
    }
}
