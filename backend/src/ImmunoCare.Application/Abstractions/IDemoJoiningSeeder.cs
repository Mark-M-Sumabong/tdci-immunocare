namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// Gives about a quarter of the fictional demo client's active crew a planned joining, a few of them already past, and puts
/// some others on board (workforce-readiness.md, section 14). Development seed data only. A demo client
/// without any vessel gets the demo data's six first. Anyone with a planned or current
/// assignment is left alone, so running it again changes nothing.
/// </summary>
public interface IDemoJoiningSeeder
{
    Task<DemoJoiningSeedResult> SeedAsync(CancellationToken cancellationToken);
}

/// <param name="Ready">False when the database has no demo client, or only inactive vessels, so nothing was written.</param>
/// <param name="Overdue">Joinings whose date has passed; not in <paramref name="Planned"/>.</param>
public sealed record DemoJoiningSeedResult(bool Ready, int VesselsAdded, int Planned, int Overdue, int Onboard);
