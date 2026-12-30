using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

// The Fit-to-Work / Final stage (medical-request-detail.md, section 13): Finalize & Release to Deployment closes a
// Results & Clearance request, writes the crew member's clearance and hands the crew member to the receiving team.

/// <summary>
/// The crew member's readiness after finalizing (F1, F3). Stored by name: never rename a value.
/// <see cref="Expired"/> is never stored; it is worked out on read once Valid Until has passed (F5).
/// </summary>
public enum ClearanceReadiness
{
    ReadyForOnboarding,
    ReadyWithRestrictions,
    NotReady,
    Expired,
}

/// <summary>The rules of finalizing (F1, F9): the one place they are decided.</summary>
public static class FinalizationRules
{
    public const int ClosingNoteMaxLength = 500;

    /// <summary>Cleared, Conditionally Cleared and Not Cleared are finalized; Pending isn't (<c>results-pending</c>).</summary>
    public static bool CanFinalize(MedicalClearance clearance) => clearance != MedicalClearance.Pending;

    /// <summary>Not Cleared needs a disposition reason; the other outcomes take none.</summary>
    public static bool NeedsDisposition(MedicalClearance clearance) => clearance == MedicalClearance.NotCleared;

    /// <summary>The readiness stored at finalizing (F1): never <see cref="ClearanceReadiness.Expired"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">Pending, which isn't finalized.</exception>
    public static ClearanceReadiness ReadinessFor(MedicalClearance clearance) => clearance switch
    {
        MedicalClearance.Cleared => ClearanceReadiness.ReadyForOnboarding,
        MedicalClearance.ConditionallyCleared => ClearanceReadiness.ReadyWithRestrictions,
        MedicalClearance.NotCleared => ClearanceReadiness.NotReady,
        _ => throw new ArgumentOutOfRangeException(nameof(clearance), clearance, "A pending clearance isn't finalized."),
    };
}

/// <summary>
/// Why a crew member who isn't cleared leaves the process (F9), a client lookup: e.g. <c>replacement-requested</c>.
/// Seeded and marked for review. No free text goes with it, so no medical details are typed.
/// </summary>
public sealed class DispositionReason : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    /// <summary>For example <c>replacement-requested</c>: lower-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}

/// <summary>
/// A document a request needs before it is finalized (F4), per client: for a purpose, a package, or both. A row
/// applies to a request when each of the two it sets matches the request, so a request needs the union of its
/// purpose's rows and its package's rows. Seeded for PEME and marked for review.
/// </summary>
public sealed class FinalDocumentRequirement : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>A purpose of the client; null for any purpose.</summary>
    public int? PurposeId { get; set; }

    /// <summary>A package of the client; null for any package.</summary>
    public int? PackageId { get; set; }

    public int DocumentTypeId { get; set; }

    /// <summary>Required only for Cleared and Conditionally Cleared (the certificate); false for every outcome.</summary>
    public bool ClearedOnly { get; set; }

    public bool IsActive { get; set; } = true;

    public bool AppliesTo(int purposeId, int? packageId) =>
        IsActive && (PurposeId is null || PurposeId == purposeId) && (PackageId is null || PackageId == packageId);
}

/// <summary>
/// The crew member's medical clearance as finalized (table <c>CrewMedicalClearances</c>, F3): one row per request.
/// Finalizing marks the crew member's earlier current row of the same purpose superseded, so each crew member and
/// purpose has one current row. Ids, codes and dates only: no restriction text and no test results.
/// Readiness comes from the crew medical records that finalizing also files, not from <c>CrewMember.Readiness</c>,
/// <c>MedicalCertificates</c> or <c>ReadinessSnapshots</c>: those hold demo data that nothing reads any more.
/// </summary>
public sealed class CrewMedicalClearance : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    /// <summary>The finalized request: unique.</summary>
    public int MedicalRequestId { get; set; }

    /// <summary>The request's purpose: the clearance type (PEME, say).</summary>
    public int PurposeId { get; set; }

    public MedicalResult MedicalResult { get; set; }

    public MedicalClearance Clearance { get; set; }

    /// <summary>When the clinic released the results (the request's <see cref="MedicalRequest.ResultsReleasedAt"/>).</summary>
    public DateTimeOffset ClearedOn { get; set; }

    /// <summary>The last valid day; only for Cleared and Conditionally Cleared.</summary>
    public DateOnly? ValidUntil { get; set; }

    /// <summary>As finalized; never <see cref="ClearanceReadiness.Expired"/>, which is worked out on read (F5).</summary>
    public ClearanceReadiness Readiness { get; set; }

    public DateTimeOffset RecordedAt { get; set; }

    public int RecordedBy { get; set; }

    /// <summary>A later finalization of the same crew member and purpose replaced it.</summary>
    public bool Superseded { get; set; }
}

/// <summary>A finalization as <see cref="MedicalRequest.Finalize"/> applies it (F9). The application has checked the lookups and the documents.</summary>
/// <param name="ClosingNote">Optional, at most <see cref="FinalizationRules.ClosingNoteMaxLength"/> characters, trimmed.</param>
/// <param name="DispositionCode">A <see cref="DispositionReason"/> code: only, and always, for Not Cleared.</param>
public sealed record FinalizationRecord(int FinalizedBy, DateTimeOffset FinalizedAt, string? ClosingNote, string? DispositionCode, Guid IdempotencyKey);
