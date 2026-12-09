using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// The purposes and requesting units every client starts with (a proposal for the product owner; see
/// docs/architecture/medical-request-draft.md, section 2.2). Codes are stored and must never change; names
/// may. The 2026-12 migration inserted these for the clients that existed then; <see cref="IStandardLookupSync"/>
/// adds them for clients created later.
/// </summary>
public static class StandardLookups
{
    public const string PemeCode = "PEME";
    public const string FitToWorkCode = "FIT-TO-WORK";
    public const string PeriodicCode = "PERIODIC";
    public const string VaccinationCode = "VACCINATION";
    public const string DiagnosticCode = "DIAGNOSTIC";
    public const string OtherCode = "OTHER";

    public const string HrManningCode = "HR-MANNING";

    public static readonly IReadOnlyList<StandardPurpose> Purposes =
    [
        new(PemeCode, "PEME (Pre-Employment Medical Examination)", MedicalRequestType.Peme, 10),
        new(FitToWorkCode, "Fit-to-Work Clearance", MedicalRequestType.FitToWork, 20),
        new(PeriodicCode, "Periodic Medical Examination", MedicalRequestType.Periodic, 30),
        new(VaccinationCode, "Vaccination / Immunization", MedicalRequestType.Other, 40),
        new(DiagnosticCode, "Diagnostic Tests", MedicalRequestType.SpecialExam, 50),
        new(OtherCode, "Other Medical Service", MedicalRequestType.Other, 90),
    ];

    public static readonly IReadOnlyList<StandardUnit> RequestingUnits =
    [
        new(HrManningCode, "HR – Manning & Deployment", 10),
        new("CREWING-OPS", "Crewing Operations", 20),
        new("MEDICAL", "Medical Department", 30),
        new("FLEET-PERSONNEL", "Fleet Personnel", 40),
    ];

    /// <summary>
    /// Why a confirmed appointment was moved (medical-request-detail.md, S5). TODO(product-review): the codes and
    /// names are a proposal, marked for review. Added for existing clients by the ClinicSchedulingData migration.
    /// </summary>
    public static readonly IReadOnlyList<StandardUnit> RescheduleReasons =
    [
        new("crew-unavailable", "Crew member unavailable", 10),
        new("clinic-request", "Requested by the clinic", 20),
        new("vessel-schedule-change", "Vessel schedule change", 30),
        new(CrewNoShowCode, "Crew member did not attend", 40),
        new("other", "Other", 90),
    ];

    /// <summary>A missed appointment, moved before check-in (M10). Added for existing clients by the MedicalExaminationData migration.</summary>
    public const string CrewNoShowCode = "crew-no-show";

    /// <summary>
    /// Why a procedure was waived (medical-request-detail.md, M4). TODO(product-review): the codes and names are a
    /// proposal, marked for review by the medical officer. Added for existing clients by the MedicalExaminationData migration.
    /// </summary>
    public static readonly IReadOnlyList<StandardUnit> WaiveReasons =
    [
        new("clinic-unable", "Clinic unable to perform", 10),
        new("crew-declined", "Crew member declined", 20),
        new("valid-recent-result", "Valid recent result on file", 30),
        new("not-indicated", "Not medically indicated", 40),
        new("other", "Other", 90),
    ];

    /// <summary>The standard purpose for requests of a dashboard category (used for requests made before purposes existed).</summary>
    public static string PurposeCodeFor(MedicalRequestType type) => type switch
    {
        MedicalRequestType.Peme => PemeCode,
        MedicalRequestType.FitToWork => FitToWorkCode,
        MedicalRequestType.Periodic => PeriodicCode,
        MedicalRequestType.SpecialExam => DiagnosticCode,
        _ => OtherCode,
    };
}

public sealed record StandardPurpose(string Code, string Name, MedicalRequestType ReportingType, int SortOrder);

public sealed record StandardUnit(string Code, string Name, int SortOrder);

/// <summary>
/// Adds the standard purposes, requesting units, reschedule reasons and waive reasons a client is missing. Never changes or removes rows, so a
/// client's own edits (names, order, deactivation) are kept. Safe to run any number of times.
/// </summary>
public interface IStandardLookupSync
{
    Task SyncAllClientsAsync(CancellationToken cancellationToken);

    Task SyncClientAsync(int clientId, CancellationToken cancellationToken);
}
