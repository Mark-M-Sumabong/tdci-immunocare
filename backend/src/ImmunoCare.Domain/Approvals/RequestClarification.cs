using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Approvals;

// A question an approver asks before deciding a new request (medical-request-actions.md, Part 3, decision 5).

public enum ClarificationStatus
{
    /// <summary>Only its writer sees it. Discarding deletes it.</summary>
    Draft,

    /// <summary>Sent; the approval waits.</summary>
    Open,

    /// <summary>Answered; the approvers can decide again.</summary>
    Answered,

    /// <summary>Over: see <see cref="ClarificationEnd"/>.</summary>
    Closed,

    /// <summary>Taken back by an approver before an answer.</summary>
    Withdrawn,
}

/// <summary>Why a clarification was closed.</summary>
public enum ClarificationEnd
{
    /// <summary>The request was approved or rejected after the answer.</summary>
    Decided,

    /// <summary>The answer led to another question.</summary>
    NewRound,

    RequestCancelled,
}

/// <summary>
/// One round of questions about a request that waits for approval. The request itself stays Pending Approval. The text is
/// a message in <see cref="ThreadId"/>; only a draft keeps its own.
/// </summary>
public sealed class RequestClarification : AuditableEntity, IClientOwned
{
    /// <summary>The first message's limit; replies in the thread have the usual one.</summary>
    public const int MessageMaxLength = 500;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public ClarificationStatus Status { get; private set; }

    /// <summary>1 for the first question; 0 while a draft.</summary>
    public int Round { get; private set; }

    /// <summary>A code of the clarification reasons; null only in an unfinished draft.</summary>
    public string? ReasonCode { get; private set; }

    /// <summary>Who wrote the draft and sent it.</summary>
    public int RequestedBy { get; private set; }

    /// <summary>Whom it is for. In a draft it can still be empty, and it gives nobody access.</summary>
    public List<RequestClarificationRecipient> Recipients { get; private set; } = [];

    /// <summary>A draft's text; cleared on sending, when it becomes a message. Never logged or audited.</summary>
    public string? DraftMessage { get; private set; }

    public List<int> DraftAttachmentIds { get; private set; } = [];

    public bool DraftCrewUpdate { get; private set; }

    public int? ThreadId { get; private set; }

    /// <summary>The message that asked.</summary>
    public int? MessageId { get; private set; }

    public DateTimeOffset? SentAt { get; private set; }

    /// <summary>When the answer is due. Nothing happens by itself when it passes.</summary>
    public DateTimeOffset? DueAt { get; private set; }

    public DateTimeOffset? AnsweredAt { get; private set; }

    public int? AnsweredBy { get; private set; }

    /// <summary>The message that answered; null when the request was only revised.</summary>
    public int? AnswerMessageId { get; private set; }

    /// <summary>The request or its documents were changed between sending and answering.</summary>
    public bool AnsweredWithRevision { get; private set; }

    /// <summary>When it was closed or withdrawn.</summary>
    public DateTimeOffset? EndedAt { get; private set; }

    public int? EndedBy { get; private set; }

    public ClarificationEnd? EndReason { get; private set; }

    /// <summary>The <c>Idempotency-Key</c> of the command that sent it.</summary>
    public Guid? IdempotencyKey { get; private set; }

    public Guid? AnswerIdempotencyKey { get; private set; }

    public Guid? WithdrawIdempotencyKey { get; private set; }

    /// <summary>The concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    /// <summary>When the approval's time started to run again; null while it waits, and for a draft.</summary>
    public DateTimeOffset? ResumedAt => AnsweredAt ?? EndedAt;

    public static RequestClarification StartDraft(int clientId, int requestId, int requestedBy) =>
        new() { ClientId = clientId, MedicalRequestId = requestId, RequestedBy = requestedBy };

    public void SaveDraft(string? reasonCode, string? message, IReadOnlyCollection<int> recipientUserIds, IReadOnlyCollection<int> attachmentIds, bool crewUpdate)
    {
        Require(ClarificationStatus.Draft);
        ReasonCode = reasonCode;
        DraftMessage = message;
        DraftAttachmentIds = [.. attachmentIds];
        DraftCrewUpdate = crewUpdate;
        SetRecipients(recipientUserIds);
    }

    public void Send(
        int round, string reasonCode, IReadOnlyCollection<int> recipientUserIds, int threadId, int messageId, DateTimeOffset at, DateTimeOffset dueAt, Guid key)
    {
        Require(ClarificationStatus.Draft);
        ArgumentOutOfRangeException.ThrowIfLessThan(round, 1);
        ArgumentOutOfRangeException.ThrowIfZero(recipientUserIds.Count);
        Status = ClarificationStatus.Open;
        Round = round;
        ReasonCode = reasonCode;
        SetRecipients(recipientUserIds);
        ThreadId = threadId;
        MessageId = messageId;
        SentAt = at;
        DueAt = dueAt.ToUniversalTime(); // counted on the office's clock
        IdempotencyKey = key;
        DraftMessage = null;
        DraftAttachmentIds = [];
        DraftCrewUpdate = false;
    }

    public void Answer(int by, DateTimeOffset at, int? messageId, bool withRevision, Guid key)
    {
        Require(ClarificationStatus.Open);
        if (messageId is null && !withRevision)
        {
            throw new InvalidOperationException("An answer needs a message or a revision.");
        }

        Status = ClarificationStatus.Answered;
        AnsweredAt = at;
        AnsweredBy = by;
        AnswerMessageId = messageId;
        AnsweredWithRevision = withRevision;
        AnswerIdempotencyKey = key;
    }

    public void Withdraw(int by, DateTimeOffset at, Guid key)
    {
        Require(ClarificationStatus.Open);
        Status = ClarificationStatus.Withdrawn;
        EndedAt = at;
        EndedBy = by;
        WithdrawIdempotencyKey = key;
    }

    /// <summary>An answered one closes with the decision or the next round; an open one only when the request is cancelled.</summary>
    public void Close(int? by, DateTimeOffset at, ClarificationEnd reason)
    {
        if (Status != ClarificationStatus.Answered && !(Status == ClarificationStatus.Open && reason == ClarificationEnd.RequestCancelled))
        {
            throw new InvalidOperationException($"A clarification that is {Status} can't be closed by {reason}.");
        }

        Status = ClarificationStatus.Closed;
        EndedAt = at;
        EndedBy = by;
        EndReason = reason;
    }

    private void SetRecipients(IReadOnlyCollection<int> userIds)
    {
        Recipients.RemoveAll(r => !userIds.Contains(r.UserId));
        Recipients.AddRange(userIds.Distinct().Where(id => Recipients.TrueForAll(r => r.UserId != id))
            .Select(id => new RequestClarificationRecipient { ClientId = ClientId, UserId = id }).ToList());
    }

    private void Require(ClarificationStatus status)
    {
        if (Status != status)
        {
            throw new InvalidOperationException($"The clarification is {Status}, not {status}.");
        }
    }
}

/// <summary>Someone a clarification is for.</summary>
public sealed class RequestClarificationRecipient : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int ClarificationId { get; set; }

    public int UserId { get; set; }
}
