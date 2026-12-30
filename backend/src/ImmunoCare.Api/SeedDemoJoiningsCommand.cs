using ImmunoCare.Application.Abstractions;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--seed-demo-joinings</c> (Development only): applies pending migrations, then gives some of the demo client's
/// crew fictional joinings, so Workforce Readiness has something to show. Running it again changes nothing.
/// </summary>
internal static class SeedDemoJoiningsCommand
{
    public const string Flag = "--seed-demo-joinings";

    public static async Task<int> RunAsync(IServiceProvider services)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await using var scope = services.CreateAsyncScope();

            Console.WriteLine("Applying database migrations...");
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().MigrateAsync(timeout.Token);

            Console.WriteLine("Seeding fictional joinings...");
            var result = await scope.ServiceProvider.GetRequiredService<IDemoJoiningSeeder>().SeedAsync(timeout.Token);
            if (!result.Ready)
            {
                Console.WriteLine("The database has no demo client, or only inactive vessels. Nothing was added.");
                return 0;
            }

            Console.WriteLine($"  Vessels added              {result.VesselsAdded,6:N0}");
            Console.WriteLine($"  Planned joinings added     {result.Planned,6:N0}");
            Console.WriteLine($"  Overdue joinings added     {result.Overdue,6:N0}");
            Console.WriteLine($"  Crew put on board          {result.Onboard,6:N0}");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Seeding the demo joinings failed ({exception.GetType().Name}).");
            return 1;
        }
    }
}
