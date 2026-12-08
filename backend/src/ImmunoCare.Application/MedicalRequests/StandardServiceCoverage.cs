using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// The service types and packages every client starts with (docs/architecture/medical-request-draft.md, section 11.3).
/// Service type codes equal the standard purpose codes (<see cref="StandardLookups"/>), so a purpose preselects the
/// service with its code. Codes are stored and must never change; names may. Added by the Step 2 migration for
/// existing clients and by the start-up sync for later ones; a client's own edits are never overwritten.
/// </summary>
public static class StandardServiceCoverage
{
    public const string SeafarerPemePackageCode = "PEME-SEAFARER-STD";

    /// <summary>The clinician's evaluation, added to the standard package with the Clinic Scheduled task (S4).</summary>
    public const string FitToWorkEvaluation = "Fit-to-Work Evaluation";

    /// <summary>The PEME package's typical turnaround (section 12.7): results 4 working days after the appointment.</summary>
    public const int PemeTurnaroundWorkingDays = 4;

    public static readonly IReadOnlyList<StandardServiceType> ServiceTypes =
    [
        new(StandardLookups.PemeCode, "PEME", "Pre-Employment Medical Examination", false, 10),
        new(StandardLookups.FitToWorkCode, "Fit to Work", "Return to Work / Fitness Check", false, 20),
        new(StandardLookups.PeriodicCode, "Periodic Medical", "Annual / Regular", false, 30),
        new(StandardLookups.VaccinationCode, "Vaccination", "Immunization", false, 40),
        new(StandardLookups.DiagnosticCode, "Diagnostic Tests", "X-ray, ECG, Lab, etc.", false, 50),
        new(StandardLookups.OtherCode, "Other Medical", "Specify", true, 90),
    ];

    public static readonly IReadOnlyList<StandardPackage> Packages =
    [
        new(
            SeafarerPemePackageCode,
            "Standard PEME Package – Seafarer (STCW / Flag State Compliant)",
            StandardLookups.PemeCode,
            [StandardLookups.PemeCode],
            10,
            [
                new("Medical History & Physical Exam", false, ProcedureKind.Examination),
                new("Laboratory Tests (CBC, Urinalysis, etc.)", false, ProcedureKind.Laboratory),
                new("Chest X-ray", false, ProcedureKind.Imaging),
                new("ECG", false, ProcedureKind.Diagnostic),
                new("Vision & Hearing Test", false, ProcedureKind.Examination),
                new("Drug & Alcohol Test", true, ProcedureKind.DrugTest),
                new(FitToWorkEvaluation, false, ProcedureKind.Evaluation),
                new("Seafarer Medical Certificate (STCW / Flag State)", false, ProcedureKind.Deliverable),
                new("Digital Results to ImmunoCare", false, ProcedureKind.Deliverable),
            ],
            PemeTurnaroundWorkingDays),
    ];
}

public sealed record StandardServiceType(string Code, string Name, string Description, bool RequiresOtherText, int SortOrder);

/// <param name="PurposeCode">The only purpose the package is for; null for any.</param>
/// <param name="ServiceTypeCodes">The service types the package covers.</param>
/// <param name="Inclusions">In display order.</param>
/// <param name="TypicalTurnaroundWorkingDays">Working days from the appointment to the results; null when unknown.</param>
public sealed record StandardPackage(
    string Code,
    string Name,
    string? PurposeCode,
    IReadOnlyList<string> ServiceTypeCodes,
    int SortOrder,
    IReadOnlyList<StandardInclusion> Inclusions,
    int? TypicalTurnaroundWorkingDays = null);

/// <param name="IsConditional">"If required".</param>
/// <param name="Kind">What it is (S4); a deliverable isn't a procedure.</param>
public sealed record StandardInclusion(string Name, bool IsConditional, ProcedureKind Kind = ProcedureKind.Examination);

/// <summary>
/// Adds the standard service types and packages (<see cref="StandardServiceCoverage"/>) a client is missing, by
/// code. Existing rows are never changed, and a package's service types and inclusions are written only when the
/// package itself is added, so a client's own edits are kept. Run after <see cref="IStandardLookupSync"/>: a package
/// refers to its purpose. Safe to run any number of times.
/// </summary>
public interface IStandardServiceCoverageSync
{
    Task SyncAllClientsAsync(CancellationToken cancellationToken);

    Task SyncClientAsync(int clientId, CancellationToken cancellationToken);
}
