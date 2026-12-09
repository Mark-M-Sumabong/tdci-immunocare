using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

// The Results & Clearance stage (medical-request-detail.md, section 12): summary-level results only. Detailed values
// (lab numbers, findings, diagnoses) stay in the clinic's uploaded reports.

/// <summary>The overall medical result (R4). Fixed in code, because the rules depend on it. Stored by name: never rename a value.</summary>
public enum MedicalResult
{
    FitToWork,
    FitWithRestrictions,
    Unfit,
    PendingFurtherEvaluation,
}

/// <summary>The medical clearance that goes with the result (R4). Stored by name: never rename a value.</summary>
public enum MedicalClearance
{
    Cleared,
    ConditionallyCleared,
    NotCleared,
    Pending,
}

/// <summary>A test's result status (R4): chosen by the recorder, suggested by the result code. Stored by name.</summary>
public enum ResultStatus
{
    Cleared,
    Flagged,
}

/// <summary>The rules that tie the result, the clearance and their details together (R4, R5, R12). The one place this is decided.</summary>
public static class ClearanceRules
{
    public const int RestrictionSummaryMaxLength = 500;

    private static readonly IReadOnlyDictionary<MedicalResult, IReadOnlyList<MedicalClearance>> Allowed =
        new Dictionary<MedicalResult, IReadOnlyList<MedicalClearance>>
        {
            [MedicalResult.FitToWork] = [MedicalClearance.Cleared],
            [MedicalResult.FitWithRestrictions] = [MedicalClearance.ConditionallyCleared, MedicalClearance.NotCleared],
            [MedicalResult.Unfit] = [MedicalClearance.NotCleared],
            [MedicalResult.PendingFurtherEvaluation] = [MedicalClearance.Pending],
        };

    /// <summary>The clearances allowed with the result, in the order the dialog offers them.</summary>
    public static IReadOnlyList<MedicalClearance> AllowedFor(MedicalResult result) => Allowed[result];

    public static bool IsConsistent(MedicalResult result, MedicalClearance clearance) => Allowed[result].Contains(clearance);

    /// <summary>Only Fit with Restrictions has (and needs) a restriction summary.</summary>
    public static bool NeedsRestrictionSummary(MedicalResult result) => result == MedicalResult.FitWithRestrictions;

    /// <summary>Cleared and Conditionally Cleared have a Valid Until date; the others have none.</summary>
    public static bool NeedsValidity(MedicalClearance clearance) =>
        clearance is MedicalClearance.Cleared or MedicalClearance.ConditionallyCleared;

    /// <summary>A clearance certificate is required where the crew member is cleared (R12).</summary>
    public static bool NeedsCertificate(MedicalClearance clearance) => NeedsValidity(clearance);

    /// <summary>
    /// The Fit-to-Work evaluation's result code: the overall result itself (R4), so it is never entered twice. Codes
    /// are stored and never change.
    /// </summary>
    public static string EvaluationCode(MedicalResult result) => result switch
    {
        MedicalResult.FitToWork => "fit-to-work",
        MedicalResult.FitWithRestrictions => "fit-with-restrictions",
        MedicalResult.Unfit => "unfit",
        _ => "pending-further-evaluation",
    };

    /// <summary>The evaluation's result status: Cleared only when fit to work without restrictions.</summary>
    public static ResultStatus EvaluationStatus(MedicalResult result) =>
        result == MedicalResult.FitToWork ? ResultStatus.Cleared : ResultStatus.Flagged;
}

/// <summary>
/// A result a test of one kind can have (R4), a client lookup: e.g. <c>negative</c> for a drug test. Seeded and
/// marked for review by the medical officer. Codes are stored and never change; names may.
/// </summary>
public sealed class ResultCode : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    public ProcedureKind Kind { get; set; }

    /// <summary>For example <c>within-normal</c>: lower-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    /// <summary>The status the dialog suggests with this result (e.g. Flagged for Abnormal); the recorder decides.</summary>
    public ResultStatus SuggestedStatus { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// How long a clearance is valid (R5), per client: for one purpose, or the client's default when
/// <see cref="PurposeId"/> is null. Seeded and marked for review by the medical officer; no regulatory limit is
/// hard-coded. TODO(validity-by-age-flag): the crew data has no date of birth or flag state yet.
/// </summary>
public sealed class ClearanceValidityRule : AuditableEntity, IClientOwned
{
    /// <summary>A sanity range, not a regulatory limit.</summary>
    public const int MinMonths = 1;

    public const int MaxMonthsLimit = 60;

    public int ClientId { get; set; }

    /// <summary>A purpose of the client; null for the client's default rule.</summary>
    public int? PurposeId { get; set; }

    public int DefaultMonths { get; set; }

    public int MaxMonths { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>Why recorded results were corrected (R7), a client lookup. No free text goes with it.</summary>
public sealed class ResultCorrectionReason : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    /// <summary>For example <c>entry-error</c>.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// The results and clearance as recorded or corrected (table <c>MedicalRequestResultChanges</c>, R7): a full copy of
/// the values after each change, so a correction keeps what was recorded before. Append-only.
/// </summary>
public sealed class MedicalRequestResultChange : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    /// <summary>False for the first recording; true for a correction.</summary>
    public bool IsCorrection { get; set; }

    /// <summary>A correction's <see cref="ResultCorrectionReason.Code"/>; null for the first recording.</summary>
    public string? ReasonCode { get; set; }

    public MedicalResult MedicalResult { get; set; }

    public MedicalClearance Clearance { get; set; }

    /// <summary>Health data: never logged or sent without clinical access. TODO(field-encryption).</summary>
    public string? RestrictionSummary { get; set; }

    public DateTimeOffset ResultsReleasedAt { get; set; }

    public DateOnly? ClearanceValidUntil { get; set; }

    /// <summary>Each test's result after the change, as JSON: <c>[{"procedureId":1,"code":"normal","status":"Cleared"}]</c>.</summary>
    public required string ProcedureResults { get; set; }

    /// <summary>The final documents after the change, as a JSON array of attachment ids.</summary>
    public required string DocumentIds { get; set; }

    public int ChangedBy { get; set; }

    public DateTimeOffset ChangedAt { get; set; }

    public Guid IdempotencyKey { get; set; }
}

/// <summary>A document linked to the results as final (R12): an attachment of the same request.</summary>
public sealed class MedicalRequestResultDocument : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int MedicalRequestAttachmentId { get; set; }
}

/// <summary>One test's result as recorded (R4).</summary>
public sealed record ProcedureResult(int ProcedureId, string ResultCode, ResultStatus Status);

/// <summary>
/// The results and clearance to record or correct (R4, R5, R12). The application has checked the codes, the
/// documents' types, the validity rule and the times; <see cref="MedicalRequest.RecordResults"/> enforces what it can
/// without lookups.
/// </summary>
/// <param name="Procedures">A result for each Completed test but the evaluation, and for no other.</param>
/// <param name="DocumentIds">The final documents: attachments of the request.</param>
public sealed record ResultsRecord(
    IReadOnlyList<ProcedureResult> Procedures,
    MedicalResult MedicalResult,
    MedicalClearance Clearance,
    string? RestrictionSummary,
    DateTimeOffset ResultsReleasedAt,
    DateOnly? ClearanceValidUntil,
    IReadOnlyList<int> DocumentIds,
    int RecordedBy,
    DateTimeOffset RecordedAt,
    Guid IdempotencyKey);
