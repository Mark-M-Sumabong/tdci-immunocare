using ImmunoCare.Application.Abstractions;

namespace ImmunoCare.Api;

/// <summary>
/// Handles <c>--seed-demo-data</c>: applies pending migrations, then fills an empty database with
/// fictional demo data and exits without starting the HTTP server. A database that already holds
/// crew is left untouched. Errors print only their type, never connection details.
/// </summary>
internal static class SeedDemoDataCommand
{
    public static async Task<int> RunAsync(IServiceProvider services)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            await using var scope = services.CreateAsyncScope();

            Console.WriteLine("Applying database migrations...");
            await scope.ServiceProvider.GetRequiredService<IDatabaseMigrator>().MigrateAsync(timeout.Token);

            Console.WriteLine("Seeding demo data...");
            var result = await scope.ServiceProvider.GetRequiredService<IDemoDataSeeder>().SeedAsync(timeout.Token);
            if (!result.Seeded)
            {
                Console.WriteLine("The database already contains crew. Nothing was changed.");
                return 0;
            }

            foreach (var (table, rows) in result.RowCounts)
            {
                Console.WriteLine($"  {table,-22} {rows,6:N0} rows");
            }

            Console.WriteLine("Demo data seeded.");
            return 0;
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Seeding failed ({exception.GetType().Name}).");
            return 1;
        }
    }
}
