using ImmunoCare.Application.Abstractions;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--seed-demo-clinics</c> (Development only): applies pending migrations, then gives a developer database
/// seeded before Create Medical Request Step 3 the three sample clinics (section 12.11, item 4 of
/// docs/architecture/medical-request-draft.md), and exits without starting the HTTP server. Touches only the demo
/// client's clinics; running it again changes nothing. Errors print only their type, never connection details.
/// </summary>
internal static class SeedDemoClinicsCommand
{
    public const string Flag = "--seed-demo-clinics";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await using var scope = services.CreateAsyncScope();

            Console.WriteLine("Applying database migrations...");
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().MigrateAsync(timeout.Token);

            Console.WriteLine("Seeding the demo clinics...");
            var result = await scope.ServiceProvider.GetRequiredService<IDemoClinicSeeder>().SeedAsync(timeout.Token);
            if (!result.DemoClientFound)
            {
                Console.WriteLine("The database has no demo client. Nothing was changed.");
                return 0;
            }

            foreach (var clinic in result.Clinics)
            {
                Console.WriteLine($"  {clinic.Name,-34} {Describe(clinic.Change)}");
            }

            Console.WriteLine("Demo clinics seeded.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Seeding the demo clinics failed ({exception.GetType().Name}).");
            return 1;
        }
    }

    private static string Describe(DemoClinicChange change) => change switch
    {
        DemoClinicChange.Added => "added",
        DemoClinicChange.TakenOver => "took over the original demo clinic",
        DemoClinicChange.Updated => "updated",
        DemoClinicChange.KeptAsEdited => "left alone: it was changed in the application",
        _ => "already up to date",
    };
}
