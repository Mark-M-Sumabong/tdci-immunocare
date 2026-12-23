using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.Infrastructure.Persistence.Seeding;

/// <summary>What <see cref="StagingFixtures.SeedAsync"/> did.</summary>
/// <param name="PendingMigrations">Migrations the database lacks; when any, nothing was changed.</param>
/// <param name="Seeded">False when the database already held clients, so nothing was changed.</param>
public sealed record StagingFixtureResult(
    IReadOnlyList<string> PendingMigrations,
    bool Seeded,
    IReadOnlyDictionary<string, int> RowCounts,
    int EstimatesAdded);

/// <summary>
/// Staging's data (environments.md, D6 and Module 6): the same fictional records as the developers' demo seeds (clients
/// and companies named "(fictional)", made-up crew, requests, clinics and prices), so staging never holds a real crew
/// member's data. It creates no sign-in accounts: those are made with --create-user, each with its own password.
/// Runs with the runtime account, so it never changes the schema: a pending migration stops it before any write.
/// Only an empty database is filled; running it again changes nothing.
/// </summary>
public static class StagingFixtures
{
    public const string Environment = "Staging";

    /// <summary>
    /// Why the fixtures may not be seeded in <paramref name="environmentName"/>, or null in Staging. The name is compared
    /// exactly as ASP.NET Core does (ignoring case).
    /// </summary>
    public static string? Refusal(string environmentName, string flag) =>
        string.Equals(environmentName, Environment, StringComparison.OrdinalIgnoreCase)
            ? null
            : string.Equals(environmentName, "Development", StringComparison.OrdinalIgnoreCase)
                ? $"{flag} only runs in the Staging environment. In Development, use --seed-demo-data, --seed-demo-clinics and --seed-demo-costs."
                : $"{flag} only runs in the Staging environment (current: {environmentName}): fictional records must never reach production.";

    public static async Task<StagingFixtureResult> SeedAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var pending = await services.GetRequiredService<IDatabaseMigrator>().GetPendingMigrationsAsync(cancellationToken);
        if (pending.Count > 0)
        {
            return new StagingFixtureResult(pending, false, new Dictionary<string, int>(), 0);
        }

        var data = await services.GetRequiredService<IDemoDataSeeder>().SeedAsync(cancellationToken);
        if (!data.Seeded)
        {
            return new StagingFixtureResult([], false, data.RowCounts, 0);
        }

        // The demo seed includes the sample clinics and the PEME policy and prices. The backfill (which the API also runs
        // at start-up) prices any submitted request with a package, so nothing waits for the next start.
        var estimates = await services.GetRequiredService<ICostEstimateBackfill>().RunAsync(cancellationToken);

        return new StagingFixtureResult([], true, data.RowCounts, estimates.Added);
    }
}
