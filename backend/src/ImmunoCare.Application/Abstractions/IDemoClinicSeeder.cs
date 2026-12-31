namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// Gives the fictional demo client the three sample clinics of Create Medical Request Step 3, with contact details,
/// hours, services, accreditations and closures (docs/architecture/medical-request-draft.md, section 12.11, item 4).
/// Development seed data only. Each sample clinic is found by its name, or by the name of the demo clinic it takes
/// over (so existing requests and appointments keep pointing at it), or added. Only the demo client's clinics are
/// touched, one that somebody changed in the application is left alone, and running it again changes nothing.
/// </summary>
public interface IDemoClinicSeeder
{
    Task<DemoClinicSeedResult> SeedAsync(CancellationToken cancellationToken);
}

/// <param name="DemoClientFound">False when the database has no demo client, so nothing was written.</param>
/// <param name="Clinics">What happened to each sample clinic, in order.</param>
public sealed record DemoClinicSeedResult(bool DemoClientFound, IReadOnlyList<DemoClinicSeedOutcome> Clinics);

public sealed record DemoClinicSeedOutcome(string Name, DemoClinicChange Change);

public enum DemoClinicChange
{
    Added,

    /// <summary>An existing demo clinic was renamed to the sample clinic and given its details.</summary>
    TakenOver,

    Updated,
    Unchanged,

    /// <summary>Somebody changed it in the application, so it was left alone (clinic-management.md, L-3).</summary>
    KeptAsEdited,
}
