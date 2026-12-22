namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// Gives the fictional demo client the Cost &amp; Coverage tab's seed (medical-request-cost-tab.md, C3.1), for business
/// review: the PEME coverage policy, the PEME price lists of HealthFirst and MetroHealth, and the PEME benchmark.
/// Development seed data only. Only adds what is missing, and touches only the demo client.
/// </summary>
public interface IDemoCostSeeder
{
    Task<DemoCostSeedResult> SeedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Removes the demo client's backfilled estimates that have no rows and are their request's only estimate, so the
    /// backfill can price them again now that the prices exist (a start of the API before the seed backfills them empty).
    /// Never touches an estimate an action took.
    /// </summary>
    Task<int> RemoveEmptyBackfillsAsync(CancellationToken cancellationToken);
}

/// <param name="DemoClientFound">False when the database has no demo client, so nothing was written.</param>
/// <param name="MissingInclusions">Price-list items not added because the package lacks the inclusion they price.</param>
public sealed record DemoCostSeedResult(bool DemoClientFound, int PoliciesAdded, int PriceItemsAdded, int BenchmarksAdded, IReadOnlyList<string> MissingInclusions);
