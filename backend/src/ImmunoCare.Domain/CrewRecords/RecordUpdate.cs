using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.CrewRecords;

// Record updates and next reviews (crew-medical-records.md, E2 and E8). Every enum here is stored by name: never rename a value.

/// <summary>What a record update does.</summary>
public enum RecordChangeType
{
    /// <summary>A newer certificate takes the chosen one's place.</summary>
    Update,

    /// <summary>A certificate is added.</summary>
    Add,

    /// <summary>The corrected certificate, or a corrected version of the examination, takes the chosen one's place.</summary>
    Correct,

    /// <summary>"No longer in use": the chosen certificate is withdrawn.</summary>
    EndUse,
}

public enum RecordChangePriority
{
    Normal,

    /// <summary>"High – Deployment Readiness".</summary>
    DeploymentReadiness,

    Urgent,
}

public enum RecordChangeStatus
{
    /// <summary>Only its author sees it.</summary>
    Draft,

    PendingApproval,
    Applied,
    Rejected,

    /// <summary>Taken back by its author before the decision.</summary>
    Withdrawn,
}

/// <summary>One field as it was and as the update makes it, when the update was submitted. Clinical.</summary>
/// <param name="Field">The field's code, e.g. <c>expiresOn</c>.</param>
/// <param name="Current">Null when empty. Dates are <c>yyyy-MM-dd</c>, choices their stored names.</param>
public sealed record RecordFieldChange(string Field, string? Current, string? Updated)
{
    public bool Changed => !string.Equals(Current, Updated, StringComparison.Ordinal);
}

/// <summary>
/// A change to a crew member's record (table <c>RecordUpdates</c>, E2), applied straight away or after an approval. The new
/// values are on a draft entry (<see cref="MedicalRecordEntry.RecordUpdateId"/>), which becomes the record when the update
/// is applied. Not <see cref="RecordUpdateRequest"/>, which only asks somebody to update a record.
/// </summary>
public sealed class RecordUpdate : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public RecordChangeType Type { get; set; }

    /// <summary>The certificate it changes; null for an examination, and when one is added.</summary>
    public int? CertificateId { get; set; }

    /// <summary>The examination it corrects.</summary>
    public int? EntryId { get; set; }

    /// <summary>A <see cref="RecordUpdateReason"/> code of the client.</summary>
    public required string ReasonCode { get; set; }

    /// <summary>"Needed by". It applies nothing by itself.</summary>
    public DateOnly? NeededBy { get; set; }

    public RecordChangePriority Priority { get; set; }

    /// <summary>The crew member's assignment it is needed for; optional.</summary>
    public int? DeploymentId { get; set; }

    /// <summary>Applying it also closes the crew member's open update request.</summary>
    public bool ClosesRequest { get; set; }

    public RecordChangeStatus Status { get; private set; } = RecordChangeStatus.Draft;

    /// <summary>Given at submission; null on a draft.</summary>
    public string? Number { get; private set; }

    /// <summary>Every field before and after, as submitted. Masked in the change history.</summary>
    public List<RecordFieldChange> Changes { get; private set; } = [];

    public DateTimeOffset? SubmittedAt { get; private set; }

    /// <summary>The <c>Idempotency-Key</c> of the submission.</summary>
    public Guid? SubmitKey { get; private set; }

    /// <summary>Applied, rejected or withdrawn.</summary>
    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>Who applied it directly, decided it, or withdrew it.</summary>
    public int? ClosedBy { get; private set; }

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    public bool IsDraft => Status == RecordChangeStatus.Draft;

    public bool IsPending => Status == RecordChangeStatus.PendingApproval;

    /// <summary>Draft → Pending Approval. An update that needs no approval is applied right after.</summary>
    public void Submit(string number, IEnumerable<RecordFieldChange> changes, Guid key, DateTimeOffset at)
    {
        Require(RecordChangeStatus.Draft);
        if (!RecordChangeNumber.IsValid(number) || key == Guid.Empty)
        {
            throw new ArgumentException("Submitting needs an update number and an idempotency key.", nameof(number));
        }

        Status = RecordChangeStatus.PendingApproval;
        Number = number;
        Changes = [.. changes];
        SubmitKey = key;
        SubmittedAt = at;
    }

    public void Apply(int by, DateTimeOffset at) => Close(RecordChangeStatus.Applied, by, at);

    public void Reject(int by, DateTimeOffset at) => Close(RecordChangeStatus.Rejected, by, at);

    public void Withdraw(int by, DateTimeOffset at) => Close(RecordChangeStatus.Withdrawn, by, at);

    private void Close(RecordChangeStatus status, int by, DateTimeOffset at)
    {
        Require(RecordChangeStatus.PendingApproval);
        Status = status;
        ClosedBy = by;
        ClosedAt = at;
    }

    private void Require(RecordChangeStatus status)
    {
        if (Status != status)
        {
            throw new InvalidOperationException($"The record update is {Status}, not {status}.");
        }
    }
}

/// <summary>
/// When a crew member's record is next looked at (table <c>CrewMedicalReviews</c>, E8): one row per crew member. "Review
/// due" is worked out on read from the date, and changes neither compliance nor readiness.
/// </summary>
public sealed class CrewMedicalReview : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    /// <summary>Null once cleared.</summary>
    public DateOnly? NextReviewOn { get; set; }

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    /// <summary>From that day on, until somebody sets a new date or clears it.</summary>
    public static bool IsDue(DateOnly? nextReviewOn, DateOnly today) => nextReviewOn <= today;
}
