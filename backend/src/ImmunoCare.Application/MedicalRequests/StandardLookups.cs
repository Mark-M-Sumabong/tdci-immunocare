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

    /// <summary>
    /// Why a request was cancelled (medical-request-actions.md, C3). TODO(product-review): the codes and names are a
    /// proposal, marked for review. "other" and "medical-reason-generic" need a note. Existing clients got them from the
    /// RequestActionsData migration, and the medical reason (request actions, X-10) from the start-up sync.
    /// </summary>
    public static readonly IReadOnlyList<StandardUnit> CancelReasons =
    [
        new("crew-unavailable", "Crew member unavailable", 10),
        new("deployment-changed", "Deployment changed", 20),
        new("duplicate-request", "Duplicate request", 30),
        new("no-longer-required", "No longer required", 40),
        new(CancelReason.MedicalReasonCode, "Medical reason", 50),
        new(CancelReason.OtherCode, "Other", 90),
    ];

    /// <summary>
    /// Why a submitted document is rejected (medical-request-document-verification.md, D5). TODO(product-review): a
    /// proposal, marked for review. "other" needs a text. Added for existing clients by the DocumentVerificationData migration.
    /// </summary>
    public static readonly IReadOnlyList<StandardUnit> DocumentRejectionReasons =
    [
        new("illegible", "Illegible", 10),
        new("expired", "Expired", 20),
        new("wrong-document", "Wrong document", 30),
        new("incomplete", "Incomplete", 40),
        new(DocumentRejectionReason.OtherCode, "Other", 90),
    ];

    /// <summary>
    /// The result codes per procedure kind (medical-request-detail.md, R4), each with the status it suggests.
    /// TODO(product-review): a proposal, marked for review by the medical officer. Added for existing clients by the
    /// ResultsClearanceData migration. The evaluation has none: its code is the medical result.
    /// </summary>
    public static readonly IReadOnlyList<StandardResultCode> ResultCodes =
    [
        new(ProcedureKind.Examination, "normal", "Normal", ResultStatus.Cleared, 10),
        new(ProcedureKind.Examination, "abnormal", "Abnormal", ResultStatus.Flagged, 20),
        new(ProcedureKind.Imaging, "normal", "Normal", ResultStatus.Cleared, 10),
        new(ProcedureKind.Imaging, "abnormal", "Abnormal", ResultStatus.Flagged, 20),
        new(ProcedureKind.Diagnostic, "normal", "Normal", ResultStatus.Cleared, 10),
        new(ProcedureKind.Diagnostic, "abnormal", "Abnormal", ResultStatus.Flagged, 20),
        new(ProcedureKind.Laboratory, "within-normal", "Within Normal Limits", ResultStatus.Cleared, 10),
        new(ProcedureKind.Laboratory, "abnormal", "Abnormal", ResultStatus.Flagged, 20),
        new(ProcedureKind.DrugTest, "negative", "Negative", ResultStatus.Cleared, 10),
        new(ProcedureKind.DrugTest, "positive", "Positive", ResultStatus.Flagged, 20),
    ];

    /// <summary>
    /// Why recorded results were corrected (R7): codes only, so no medical detail is typed in. TODO(product-review):
    /// marked for review. Added for existing clients by the ResultsClearanceData migration.
    /// </summary>
    public static readonly IReadOnlyList<StandardUnit> ResultCorrectionReasons =
    [
        new("entry-error", "Entry error", 10),
        new("clinic-amended-report", "Clinic amended the report", 20),
        new("other", "Other", 90),
    ];

    /// <summary>
    /// Why a crew member who isn't cleared leaves the process (section 13, F9): codes only, so no medical detail is
    /// typed in. TODO(product-review): marked for review. Added for existing clients by the FitToWorkFinalData migration.
    /// </summary>
    public static readonly IReadOnlyList<StandardUnit> DispositionReasons =
    [
        new("replacement-requested", "Replacement requested", 10),
        new("reassigned", "Reassigned to another role", 20),
        new("contract-withdrawn", "Contract withdrawn", 30),
        new("other", "Other", 90),
    ];

    /// <summary>
    /// The client's default validity rule (R5): 12 months, at most 24. TODO(product-review): marked for review.
    /// The same as <see cref="ClearanceValidity.Fallback"/>, which applies while a client has no active rule.
    /// </summary>
    public static readonly ValidityRuleFacts DefaultValidityRule = ClearanceValidity.Fallback;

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

public sealed record StandardResultCode(ProcedureKind Kind, string Code, string Name, ResultStatus SuggestedStatus, int SortOrder);

/// <summary>
/// Adds the standard purposes, requesting units, reschedule, waive and correction reasons, result codes and the
/// default validity rule a client is missing. Never changes or removes rows, so a
/// client's own edits (names, order, deactivation) are kept. Safe to run any number of times.
/// </summary>
public interface IStandardLookupSync
{
    Task SyncAllClientsAsync(CancellationToken cancellationToken);

    Task SyncClientAsync(int clientId, CancellationToken cancellationToken);
}
