using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Approvals;

// A change asked for on a request and its life (medical-request-actions.md, Part 2, decision 3).

public enum ChangeRequestKind
{
    Edit,
    Reschedule,
    Escalation,
    Cancellation,
    Reopen,
}

/// <summary>
/// Approval kinds go Draft → PendingApproval → Applied, or Rejected, or Withdrawn. The final approval applies the change
/// in the same transaction, so there is no "approved but not applied" state. Escalations go Draft → Open → InReview →
/// Resolved, or Withdrawn, or Closed (the request closed while it was open).
/// </summary>
public enum ChangeRequestStatus
{
    Draft,
    PendingApproval,
    Applied,
    Rejected,
    Withdrawn,
    Open,
    InReview,
    Resolved,
    Closed,
}

/// <summary>A change request (table <c>ChangeRequests</c>).</summary>
public sealed class ChangeRequest : AuditableEntity, IClientOwned
{
    public const int ReasonCodeMaxLength = 50;
    public const int ReasonTextMaxLength = 500;
    public const int StepKeyMaxLength = 40;

    private static readonly HashSet<(ChangeRequestStatus From, ChangeRequestStatus To)> ApprovalMoves =
    [
        (ChangeRequestStatus.Draft, ChangeRequestStatus.PendingApproval),
        (ChangeRequestStatus.Draft, ChangeRequestStatus.Withdrawn),
        (ChangeRequestStatus.PendingApproval, ChangeRequestStatus.Applied),
        (ChangeRequestStatus.PendingApproval, ChangeRequestStatus.Rejected),
        (ChangeRequestStatus.PendingApproval, ChangeRequestStatus.Withdrawn),
    ];

    private static readonly HashSet<(ChangeRequestStatus From, ChangeRequestStatus To)> EscalationMoves =
    [
        (ChangeRequestStatus.Draft, ChangeRequestStatus.Open),
        (ChangeRequestStatus.Draft, ChangeRequestStatus.Withdrawn),
        (ChangeRequestStatus.Open, ChangeRequestStatus.InReview),
        (ChangeRequestStatus.Open, ChangeRequestStatus.Resolved),
        (ChangeRequestStatus.Open, ChangeRequestStatus.Withdrawn),
        (ChangeRequestStatus.Open, ChangeRequestStatus.Closed),
        (ChangeRequestStatus.InReview, ChangeRequestStatus.Open),
        (ChangeRequestStatus.InReview, ChangeRequestStatus.Resolved),
        (ChangeRequestStatus.InReview, ChangeRequestStatus.Withdrawn),
        (ChangeRequestStatus.InReview, ChangeRequestStatus.Closed),
    ];

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public ChangeRequestKind Kind { get; set; }

    public ChangeRequestStatus Status { get; set; }

    /// <summary>The version of <see cref="Payload"/>'s shape for this kind.</summary>
    public int PayloadVersion { get; set; } = 1;

    /// <summary>The kind's typed payload as JSON: what is asked for. Ids and codes; free text only in its own fields.</summary>
    public string Payload { get; set; } = "{}";

    /// <summary>The values the change replaced, as JSON, written when it is applied.</summary>
    public string? Before { get; set; }

    public string? ReasonCode { get; set; }

    /// <summary>The justification (500). Never logged, journalled or sent.</summary>
    public string? ReasonText { get; set; }

    public int? ApprovalInstanceId { get; set; }

    /// <summary>The Process Tracking step that was active when it was submitted, which its sub-event row sits under (X-8).</summary>
    public string? ParentStepKey { get; set; }

    /// <summary>An escalation's current level.</summary>
    public int? EscalationLevel { get; set; }

    public DateTimeOffset? SubmittedAt { get; set; }

    public int? SubmittedBy { get; set; }

    /// <summary>When it was applied, rejected, withdrawn, resolved or closed.</summary>
    public DateTimeOffset? FinishedAt { get; set; }

    public int? FinishedBy { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the command that created it, unique per client.</summary>
    public Guid? IdempotencyKey { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the submit command, unique per client.</summary>
    public Guid? SubmitIdempotencyKey { get; set; }

    /// <summary>The concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    public bool IsEscalation => Kind == ChangeRequestKind.Escalation;

    /// <summary>Waiting on someone: pending approval, or an open escalation.</summary>
    public bool IsOpen => Status is ChangeRequestStatus.PendingApproval or ChangeRequestStatus.Open or ChangeRequestStatus.InReview;

    public bool IsFinished => Status is ChangeRequestStatus.Applied or ChangeRequestStatus.Rejected or ChangeRequestStatus.Withdrawn
        or ChangeRequestStatus.Resolved or ChangeRequestStatus.Closed;

    /// <summary>Who asked for it: the submitter, or the creator of a draft.</summary>
    public int? Requester => SubmittedBy ?? CreatedBy;

    public static bool CanMove(ChangeRequestKind kind, ChangeRequestStatus from, ChangeRequestStatus to) =>
        (kind == ChangeRequestKind.Escalation ? EscalationMoves : ApprovalMoves).Contains((from, to));

    public bool CanMoveTo(ChangeRequestStatus to) => CanMove(Kind, Status, to);

    public static ChangeRequest Draft(int clientId, int requestId, ChangeRequestKind kind, int payloadVersion, string payload, string? reasonCode, string? reasonText, Guid? key) =>
        new()
        {
            ClientId = clientId,
            MedicalRequestId = requestId,
            Kind = kind,
            Status = ChangeRequestStatus.Draft,
            PayloadVersion = payloadVersion,
            Payload = payload,
            ReasonCode = reasonCode,
            ReasonText = reasonText,
            IdempotencyKey = key,
        };

    /// <summary>Changes a draft's content.</summary>
    public void Revise(string payload, string? reasonCode, string? reasonText)
    {
        if (Status != ChangeRequestStatus.Draft)
        {
            throw new InvalidOperationException("Only a draft can be changed.");
        }

        Payload = payload;
        ReasonCode = reasonCode;
        ReasonText = reasonText;
    }

    /// <summary>Submits a draft: an approval kind waits for approval, an escalation opens at its level.</summary>
    public void Submit(int by, DateTimeOffset at, Guid? key, int? approvalInstanceId = null, int? escalationLevel = null)
    {
        MoveTo(IsEscalation ? ChangeRequestStatus.Open : ChangeRequestStatus.PendingApproval);
        SubmittedBy = by;
        SubmittedAt = at;
        SubmitIdempotencyKey = key;
        ApprovalInstanceId = approvalInstanceId;
        EscalationLevel = IsEscalation ? escalationLevel : null;
    }

    public void Apply(int by, DateTimeOffset at, string? before)
    {
        MoveTo(ChangeRequestStatus.Applied);
        Before = before;
        Finish(by, at);
    }

    public void Reject(int by, DateTimeOffset at)
    {
        MoveTo(ChangeRequestStatus.Rejected);
        Finish(by, at);
    }

    public void Withdraw(int by, DateTimeOffset at)
    {
        MoveTo(ChangeRequestStatus.Withdrawn);
        Finish(by, at);
    }

    /// <summary>An escalation's recipient acknowledged it.</summary>
    public void Acknowledge() => MoveTo(ChangeRequestStatus.InReview);

    /// <summary>An escalation moves up a level and waits for the new recipients' acknowledgement.</summary>
    public void EscalateTo(int level)
    {
        if (EscalationLevel is not { } current || level <= current)
        {
            throw new InvalidOperationException("An escalation only moves up.");
        }

        if (Status == ChangeRequestStatus.InReview)
        {
            MoveTo(ChangeRequestStatus.Open);
        }
        else if (Status != ChangeRequestStatus.Open)
        {
            throw new InvalidOperationException("Only an open escalation moves up.");
        }

        EscalationLevel = level;
    }

    public void Resolve(int by, DateTimeOffset at)
    {
        MoveTo(ChangeRequestStatus.Resolved);
        Finish(by, at);
    }

    /// <summary>The request closed while the escalation was open.</summary>
    public void Close(int by, DateTimeOffset at)
    {
        MoveTo(ChangeRequestStatus.Closed);
        Finish(by, at);
    }

    private void MoveTo(ChangeRequestStatus to)
    {
        if (!CanMoveTo(to))
        {
            throw new InvalidOperationException($"A {Kind} change request can't go from {Status} to {to}.");
        }

        Status = to;
    }

    private void Finish(int by, DateTimeOffset at)
    {
        FinishedBy = by;
        FinishedAt = at;
    }
}

/// <summary>Which change requests may be open on one request at the same time (decision 3).</summary>
public static class ChangeRequestConflicts
{
    public const string ChangePending = "change-pending";
    public const string EscalationOpen = "escalation-open";

    /// <summary>Edit, Reschedule and Cancellation exclude each other: one of them at a time per request.</summary>
    public static bool IsExclusive(ChangeRequestKind kind) =>
        kind is ChangeRequestKind.Edit or ChangeRequestKind.Reschedule or ChangeRequestKind.Cancellation;

    /// <summary>
    /// The conflict code when a change request of <paramref name="kind"/> can't be opened next to the request's
    /// <paramref name="open"/> ones (excluding itself), or null. Drafts never conflict; only submitting checks.
    /// </summary>
    public static string? Check(ChangeRequestKind kind, IEnumerable<(ChangeRequestKind Kind, ChangeRequestStatus Status)> open)
    {
        var waiting = open.Where(o => o.Status is ChangeRequestStatus.PendingApproval or ChangeRequestStatus.Open or ChangeRequestStatus.InReview).ToList();
        if (IsExclusive(kind) && waiting.Any(o => IsExclusive(o.Kind)))
        {
            return ChangePending;
        }

        if (kind == ChangeRequestKind.Escalation && waiting.Any(o => o.Kind == ChangeRequestKind.Escalation))
        {
            return EscalationOpen;
        }

        // Reopen applies only to a cancelled request, where nothing else can be pending; one at a time.
        return kind == ChangeRequestKind.Reopen && waiting.Any(o => o.Kind == ChangeRequestKind.Reopen) ? ChangePending : null;
    }
}
