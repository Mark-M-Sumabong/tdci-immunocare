using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

// Document verification on the Documents tab (medical-request-document-verification.md): requirement levels, the
// requirements snapshot taken at submission, the review history, and the rejection reasons.

/// <summary>How much a package's document requirement counts (D1). Stored by name: never rename a value.</summary>
public enum RequirementLevel
{
    /// <summary>Needed to submit (Step 4) and, verified, to approve (D4).</summary>
    Required,

    /// <summary>Welcome, never needed.</summary>
    Optional,

    /// <summary>Needed only when its condition applies to the request; never blocks submission.</summary>
    Conditional,
}

/// <summary>Whether a requirement applies to a request (D1). Stored by name: never rename a value.</summary>
public enum RequirementApplicability
{
    Applies,
    DoesNotApply,

    /// <summary>An input the condition needs is missing: shown as "To Be Confirmed", never as Missing.</summary>
    Unknown,
}

/// <summary>A reviewable document's review (D2). Stored by name: never rename a value.</summary>
public enum DocumentVerificationStatus
{
    PendingReview,
    Verified,
    Rejected,
}

/// <summary>What a review history row records. Stored by name: never rename a value.</summary>
public enum DocumentReviewAction
{
    Verified,
    Rejected,
    Replaced,
    ApplicabilitySet,
}

/// <summary>
/// One document requirement of a submitted request (table <c>MedicalRequestDocumentRequirements</c>, D1): the package's
/// rule as it stood at submission and what it evaluated to, plus a reviewer's override. Later rule changes don't touch it.
/// </summary>
public sealed class MedicalRequestDocumentRequirement : AuditableEntity, IClientOwned
{
    public const int ConditionMaxLength = 2000;
    public const int OverrideReasonMaxLength = 500;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int DocumentTypeId { get; set; }

    public DocumentType DocumentType { get; set; } = null!;

    public RequirementLevel Level { get; set; }

    /// <summary>The condition rule's JSON for a Conditional requirement; null otherwise.</summary>
    public string? Condition { get; set; }

    /// <summary>What the condition evaluated to at submission; Applies for Required and Optional.</summary>
    public RequirementApplicability Evaluation { get; set; }

    /// <summary>A reviewer's decision that the requirement applies (true) or not (false); null when not overridden.</summary>
    public bool? OverrideApplies { get; set; }

    public string? OverrideReason { get; set; }

    public int? OverrideBy { get; set; }

    public DateTimeOffset? OverrideAt { get; set; }

    /// <summary>Written by the backfill for a request submitted before snapshots existed.</summary>
    public bool Backfilled { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    /// <summary>The override when there is one, otherwise the evaluation.</summary>
    public RequirementApplicability Applicability => OverrideApplies switch
    {
        true => RequirementApplicability.Applies,
        false => RequirementApplicability.DoesNotApply,
        null => Evaluation,
    };

    /// <summary>Records a reviewer's override of a Conditional requirement (D1). Only Conditional requirements take one.</summary>
    public void SetApplicability(bool applies, string reason, int by, DateTimeOffset at)
    {
        if (Level != RequirementLevel.Conditional)
        {
            throw new InvalidOperationException("Only a Conditional requirement takes an applicability override.");
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Length > OverrideReasonMaxLength || by <= 0)
        {
            throw new ArgumentException("An override needs a reason of at most 500 characters and who made it.");
        }

        OverrideApplies = applies;
        OverrideReason = reason;
        OverrideBy = by;
        OverrideAt = at;
    }
}

/// <summary>
/// One review action on a request's documents (table <c>MedicalRequestDocumentReviews</c>): verify, reject, replace or
/// an applicability override, with who, when, the reason code and the idempotency key. Append-only; never file names
/// or free text (those are on the attachment or requirement, in the change history like other notes, never in logs).
/// </summary>
public sealed class MedicalRequestDocumentReview : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public DocumentReviewAction Action { get; set; }

    /// <summary>The document acted on: verified, rejected, or the one replaced.</summary>
    public int? AttachmentId { get; set; }

    /// <summary>For Replaced: the new document.</summary>
    public int? NewAttachmentId { get; set; }

    /// <summary>For ApplicabilitySet: the requirement.</summary>
    public int? RequirementId { get; set; }

    /// <summary>For Rejected: the rejection reason's code. For ApplicabilitySet: <c>applies</c> or <c>does-not-apply</c>.</summary>
    public string? Code { get; set; }

    public int ActedBy { get; set; }

    public DateTimeOffset ActedAt { get; set; }

    /// <summary>The <c>Idempotency-Key</c>, unique per client and request: a retry finds this row.</summary>
    public Guid IdempotencyKey { get; set; }
}

/// <summary>
/// Why a document was rejected (D5), a client lookup: <c>illegible</c>, <c>expired</c>, <c>wrong-document</c>,
/// <c>incomplete</c>, <c>other</c>. Codes are stored and never change; names may. <see cref="OtherCode"/> needs text.
/// </summary>
public sealed class DocumentRejectionReason : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;

    public const string OtherCode = "other";

    public int ClientId { get; set; }

    public required string Code { get; set; }

    public required string Name { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;
}
