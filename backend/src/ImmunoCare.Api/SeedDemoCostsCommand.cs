using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--seed-demo-costs</c> (Development only): applies pending migrations, gives a developer database seeded
/// before the Cost &amp; Coverage tab its PEME policy, prices and benchmark (medical-request-cost-tab.md, C3.1, for
/// business review), prices the requests again whose backfilled estimate was empty, then runs the cost backfill, and
/// exits without starting the HTTP server. Touches only the demo client; running it again changes nothing. Errors print
/// only their type, never connection details.
/// </summary>
internal static class SeedDemoCostsCommand
{
    public const string Flag = "--seed-demo-costs";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await using var scope = services.CreateAsyncScope();

            Console.WriteLine("Applying database migrations...");
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().MigrateAsync(timeout.Token);

            Console.WriteLine("Seeding the demo costs (for business review)...");
            var seeder = scope.ServiceProvider.GetRequiredService<IDemoCostSeeder>();
            var result = await seeder.SeedAsync(timeout.Token);
            if (!result.DemoClientFound)
            {
                Console.WriteLine("The database has no demo client. Nothing was changed.");
                return 0;
            }

            Console.WriteLine($"  Coverage policies added    {result.PoliciesAdded,6:N0}");
            Console.WriteLine($"  Price-list items added     {result.PriceItemsAdded,6:N0}");
            Console.WriteLine($"  Benchmarks added           {result.BenchmarksAdded,6:N0}");
            foreach (var code in result.MissingInclusions)
            {
                Console.WriteLine($"  Not added (the package lacks its inclusion): {code}");
            }

            Console.WriteLine($"  Empty backfills removed    {await seeder.RemoveEmptyBackfillsAsync(timeout.Token),6:N0}");
            var backfill = await scope.ServiceProvider.GetRequiredService<ICostEstimateBackfill>().RunAsync(timeout.Token);
            Console.WriteLine($"  Estimates backfilled       {backfill.Added,6:N0}");
            Console.WriteLine($"  Requests without a package {backfill.WithoutPackage,6:N0} (nothing to price)");
            Console.WriteLine("Demo costs seeded.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Seeding the demo costs failed ({exception.GetType().Name}).");
            return 1;
        }
    }
}
