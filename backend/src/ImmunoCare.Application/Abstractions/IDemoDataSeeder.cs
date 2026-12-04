namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// Fills an empty database with realistic, clearly fictional demo data so the dashboard
/// can run before real data exists. Never touches a database that already holds crew.
/// </summary>
public interface IDemoDataSeeder
{
    Task<DemoSeedResult> SeedAsync(CancellationToken cancellationToken);
}

/// <param name="Seeded">False when the database already held crew, so nothing was written.</param>
/// <param name="RowCounts">Rows written per table (empty when nothing was seeded).</param>
public sealed record DemoSeedResult(bool Seeded, IReadOnlyDictionary<string, int> RowCounts);
