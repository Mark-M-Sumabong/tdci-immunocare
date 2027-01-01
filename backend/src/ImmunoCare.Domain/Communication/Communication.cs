using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Communication;

// The Notes & Communication tab's model (medical-request-audit-communication.md, B1). Bodies and note text are never
// written to logs, the journal, outbox payloads or exception messages (B1).

/// <summary>Who a thread is with (B1).</summary>
public enum ThreadAudience
{
    InternalTeam,
    Clinic,
    Crew,
    Approver,
}

/// <summary>What a thread was started for.</summary>
public enum ThreadKind
{
    General,

    /// <summary>One round of a clarification (medical-request-actions.md, Part 3, X-19); never reused for other messages.</summary>
    Clarification,
}

/// <summary>A Clinical thread is visible only with view-clinical-documents (B3).</summary>
public enum ThreadSensitivity
{
    Standard,
    Clinical,
}

public enum ThreadStatus
{
    Open,
    Closed,
}

/// <summary>A thread participant: an internal user, or an external contact with no login.</summary>
public enum ParticipantKind
{
    User,
    ClinicContact,
    CrewMember,
}

public enum NoteItemKind
{
    KeyNote,
    Action,
    Decision,
}

public enum NotificationKind
{
    Mention,
    ApproverNotified,
    Broadcast,

    /// <summary>A change request's step is waiting for this user (medical-request-actions.md, Part 2).</summary>
    ApprovalRequested,

    /// <summary>This user's change request was applied or rejected.</summary>
    ApprovalDecided,

    /// <summary>A request was escalated to this user, or they are a CC of it.</summary>
    EscalationRaised,

    /// <summary>An escalation this user raised, or has, changed or ended.</summary>
    EscalationUpdated,

    /// <summary>This user is now the request's responsible person (medical-request-tracking.md, decision 2).</summary>
    RequestAssigned,

    /// <summary>This user no longer is.</summary>
    RequestUnassigned,

    // Written by the outbox dispatcher (outbox-dispatcher.md): what happened, never a reason or a medical outcome.

    /// <summary>A request waits for approval, and this user can approve it.</summary>
    RequestSubmitted,

    // For the requester and the responsible person.
    RequestApproved,
    RequestRejected,
    RequestScheduled,
    RequestRescheduled,
    RequestCancelled,
    RequestEdited,

    /// <summary>Results were recorded or corrected; which of the two isn't said.</summary>
    RequestResultsUpdated,
    RequestCompleted,

    // Clarifications (medical-request-actions.md, Part 3, decision 8), written by their commands.

    /// <summary>An approver asks this user something about a request.</summary>
    ClarificationRequested,

    /// <summary>The question this user asked was answered.</summary>
    ClarificationAnswered,

    /// <summary>A question sent to this user no longer needs an answer.</summary>
    ClarificationWithdrawn,

    /// <summary>This user was asked to update a crew member's medical record (crew-medical-records.md, decision 11).</summary>
    RecordUpdateRequested,

    /// <summary>A medical summary was shared with this user (crew-medical-records.md, E4).</summary>
    MedicalSummaryShared,

    /// <summary>A record update waits for this user's decision (crew-medical-records.md, E2).</summary>
    RecordChangeSubmitted,

    /// <summary>This user's record update was applied or rejected.</summary>
    RecordChangeDecided,

    /// <summary>A deployment clearance waits for this officer's decision (crew-medical-records.md, E6).</summary>
    ClearanceSubmitted,

    /// <summary>This user's clearance was approved or rejected.</summary>
    ClearanceDecided,

    /// <summary>"Notify Planning &amp; Deployment": a clearance was issued. For everyone who may verify clearances.</summary>
    ClearanceIssued,

    /// <summary>A clearance this user asked for, or was told about, was revoked.</summary>
    ClearanceRevoked,

    /// <summary>
    /// The request's appointment no longer fits its clinic, because the clinic's hours, closures or services changed
    /// (clinic-management.md, L-2). For the requester; nothing was moved.
    /// </summary>
    AppointmentAffected,

    /// <summary>This user is a reviewer of a scheduled compliance review (crew-medical-records.md, H3).</summary>
    ComplianceReviewScheduled,

    /// <summary>The Compliance Report was shared with this user (H3).</summary>
    ComplianceReportShared,
}

/// <summary>A conversation about one request (table <c>CommunicationThreads</c>).</summary>
public sealed class CommunicationThread : AuditableEntity, IClientOwned
{
    public const int SubjectMaxLength = 200;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public required string Subject { get; set; }

    /// <summary>Set when the thread is created; never changed (B3).</summary>
    public ThreadAudience Audience { get; set; }

    /// <summary>Set when the thread is created; never changed.</summary>
    public ThreadKind Kind { get; set; }

    /// <summary>Can only be raised, Standard to Clinical (B3): lowering it would expose history.</summary>
    public ThreadSensitivity Sensitivity { get; set; }

    public ThreadStatus Status { get; set; }

    public DateTimeOffset? ClosedAt { get; set; }

    public int? ClosedBy { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the command that created it, unique per client: a retry finds this row.</summary>
    public Guid? IdempotencyKey { get; set; }

    /// <summary>The concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    /// <summary>Raises the sensitivity; false (nothing changes) for an attempt to lower it.</summary>
    public bool ChangeSensitivity(ThreadSensitivity sensitivity)
    {
        if (sensitivity < Sensitivity)
        {
            return false;
        }

        Sensitivity = sensitivity;
        return true;
    }

    public void Close(int by, DateTimeOffset at)
    {
        Status = ThreadStatus.Closed;
        ClosedAt = at;
        ClosedBy = by;
    }

    public void Reopen()
    {
        Status = ThreadStatus.Open;
        ClosedAt = null;
        ClosedBy = null;
    }
}

/// <summary>
/// One participant of a thread (table <c>CommunicationParticipants</c>): exactly one of <see cref="UserId"/> and
/// <see cref="ContactId"/>, by <see cref="Kind"/>. Clinic contacts are <c>ClinicContacts</c> rows, crew are <c>CrewMembers</c>.
/// </summary>
public sealed class CommunicationParticipant : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int ThreadId { get; set; }

    public ParticipantKind Kind { get; set; }

    public int? UserId { get; set; }

    public int? ContactId { get; set; }

    public static CommunicationParticipant ForUser(int clientId, int threadId, int userId) =>
        new() { ClientId = clientId, ThreadId = threadId, Kind = ParticipantKind.User, UserId = userId };

    public static CommunicationParticipant ForContact(int clientId, int threadId, ExternalContactKind kind, int contactId) =>
        new()
        {
            ClientId = clientId,
            ThreadId = threadId,
            Kind = kind == ExternalContactKind.ClinicContact ? ParticipantKind.ClinicContact : ParticipantKind.CrewMember,
            ContactId = contactId,
        };
}

/// <summary>
/// A message (table <c>CommunicationMessages</c>). <see cref="ActorUserId"/> is always the internal user who posted it;
/// for a recorded message, the contact it is from is <see cref="OnBehalfOfKind"/> and <see cref="OnBehalfOfId"/>, and
/// the actor is its recorder (B1).
/// </summary>
public sealed class CommunicationMessage : AuditableEntity, IClientOwned
{
    /// <summary>The source text's limit (B2).</summary>
    public const int BodyMaxLength = 4000;

    /// <summary>The author (or recorder) can edit for this long after posting (B4, Q10).</summary>
    public static readonly TimeSpan EditWindow = TimeSpan.FromMinutes(15);

    public int ClientId { get; set; }

    public int ThreadId { get; set; }

    /// <summary>The source text (B2); parsed again on every read. Never logged.</summary>
    public required string Body { get; set; }

    public int ActorUserId { get; set; }

    public ExternalContactKind? OnBehalfOfKind { get; set; }

    public int? OnBehalfOfId { get; set; }

    public MessageSource Source { get; set; }

    /// <summary>When a recorded message was received (by email, phone or in person); null for posted messages.</summary>
    public DateTimeOffset? ReceivedAt { get; set; }

    public DateTimeOffset PostedAt { get; set; }

    public DateTimeOffset? EditedAt { get; set; }

    public DateTimeOffset? RetractedAt { get; set; }

    public int? RetractedBy { get; set; }

    /// <summary>A Standard thread's body matched the clinical keyword list when posted or edited (B3). Never blocks.</summary>
    public bool LooksClinical { get; set; }

    /// <summary>The outbox row of an outgoing update (B6); its delivery status.</summary>
    public int? OutboxMessageId { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the command that created it, unique per client: a retry finds this row.</summary>
    public Guid? IdempotencyKey { get; set; }

    public uint Version { get; set; }

    public bool IsRecorded => OnBehalfOfKind is not null;

    public bool IsRetracted => RetractedAt is not null;

    /// <summary>Only its author (or recorder), within <see cref="EditWindow"/> of posting, and not retracted (B4).</summary>
    public bool CanEdit(int userId, DateTimeOffset now) =>
        !IsRetracted && ActorUserId == userId && now - PostedAt <= EditWindow;

    /// <summary>Its author (or recorder), at any time, once (B4).</summary>
    public bool CanRetract(int userId) => !IsRetracted && ActorUserId == userId;

    /// <summary>Replaces the body; the previous body is returned for the revisions table. Check <see cref="CanEdit"/> first.</summary>
    public CommunicationMessageRevision Edit(string body, bool looksClinical, int by, DateTimeOffset at)
    {
        var revision = new CommunicationMessageRevision
        {
            ClientId = ClientId,
            MessageId = Id,
            Body = Body,
            RevisedBy = by,
            RevisedAt = at,
        };
        Body = body;
        LooksClinical = looksClinical;
        EditedAt = at;
        return revision;
    }

    /// <summary>Marks it retracted; the body stays stored for audit, and reads no longer return it (B4).</summary>
    public void Retract(int by, DateTimeOffset at)
    {
        RetractedAt = at;
        RetractedBy = by;
    }
}

/// <summary>A message's body before an edit (table <c>CommunicationMessageRevisions</c>, append-only).</summary>
public sealed class CommunicationMessageRevision : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MessageId { get; set; }

    public required string Body { get; set; }

    public int RevisedBy { get; set; }

    public DateTimeOffset RevisedAt { get; set; }
}

/// <summary>A file on a message: a <c>MedicalRequestAttachment</c> uploaded at the <c>communication</c> stage (B2).</summary>
public sealed class CommunicationMessageAttachment : AuditableEntity, IClientOwned
{
    /// <summary>At most this many files on one message (B2).</summary>
    public const int MaxPerMessage = 5;

    public int ClientId { get; set; }

    /// <summary>The thread's request: the database refuses a file of another request (B2).</summary>
    public int MedicalRequestId { get; set; }

    public int MessageId { get; set; }

    public int AttachmentId { get; set; }
}

/// <summary>An eligible user mentioned in a message (B5).</summary>
public sealed class CommunicationMention : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int MessageId { get; set; }

    public int UserId { get; set; }
}

/// <summary>A key note, action or decision of a request (table <c>CommunicationNoteItems</c>).</summary>
public sealed class CommunicationNoteItem : AuditableEntity, IClientOwned
{
    public const int TextMaxLength = 1000;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public NoteItemKind Kind { get; set; }

    /// <summary>Plain text in the message format (B2). Never logged.</summary>
    public required string Text { get; set; }

    /// <summary>The message it was made from, if any.</summary>
    public int? SourceMessageId { get; set; }

    /// <summary>
    /// Clinical when made from a message in a Clinical thread (B3): such an item is absent for viewers without
    /// view-clinical-documents, as the thread is. Like a thread's, it can only be raised.
    /// </summary>
    public ThreadSensitivity Sensitivity { get; set; }

    /// <summary>Actions only.</summary>
    public int? AssigneeUserId { get; set; }

    /// <summary>Actions only.</summary>
    public DateOnly? DueDate { get; set; }

    public DateTimeOffset? DoneAt { get; set; }

    public int? DoneBy { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the command that created it, unique per client: a retry finds this row.</summary>
    public Guid? IdempotencyKey { get; set; }

    public uint Version { get; set; }

    public bool IsDone => DoneAt is not null;

    /// <summary>Marks an action done or not done; false (nothing changes) for a note or decision, which have no state.</summary>
    public bool SetDone(bool done, int by, DateTimeOffset at)
    {
        if (Kind != NoteItemKind.Action)
        {
            return false;
        }

        DoneAt = done ? DoneAt ?? at : null;
        DoneBy = done ? DoneBy ?? by : null;
        return true;
    }
}

/// <summary>How far one user has read a thread (table <c>CommunicationReads</c>): unread = newer messages by others.</summary>
public sealed class CommunicationRead : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int ThreadId { get; set; }

    public int UserId { get; set; }

    public int LastReadMessageId { get; set; }

    public DateTimeOffset ReadAt { get; set; }

    /// <summary>Moves the marker forward only: reading an older page never makes newer messages unread again.</summary>
    public bool Advance(int messageId, DateTimeOffset at)
    {
        if (messageId <= LastReadMessageId)
        {
            return false;
        }

        LastReadMessageId = messageId;
        ReadAt = at;
        return true;
    }
}

/// <summary>A notification for one user in the app (table <c>InAppNotifications</c>): mentions, Notify Approver, Broadcast.</summary>
public sealed class InAppNotification : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int UserId { get; set; }

    public NotificationKind Kind { get; set; }

    /// <summary>The request it is about; null only for a notice about a crew record.</summary>
    public int? MedicalRequestId { get; set; }

    /// <summary>For <see cref="NotificationKind.RecordUpdateRequested"/>, instead of a request.</summary>
    public int? RecordUpdateRequestId { get; set; }

    /// <summary>For <see cref="NotificationKind.MedicalSummaryShared"/>, instead of a request.</summary>
    public int? MedicalSummaryId { get; set; }

    /// <summary>For the record change kinds, instead of a request: a <see cref="CrewRecords.RecordUpdate"/>.</summary>
    public int? RecordUpdateId { get; set; }

    /// <summary>For the clearance kinds, instead of a request.</summary>
    public int? DeploymentClearanceId { get; set; }

    /// <summary>For <see cref="NotificationKind.ComplianceReviewScheduled"/>, instead of a request.</summary>
    public int? ReviewTaskId { get; set; }

    /// <summary>For <see cref="NotificationKind.ComplianceReportShared"/>, instead of a request.</summary>
    public int? ComplianceShareId { get; set; }

    public int? ThreadId { get; set; }

    public int? MessageId { get; set; }

    /// <summary>For the approval and escalation kinds: the change request it is about.</summary>
    public int? ChangeRequestId { get; set; }

    /// <summary>The outbox message the dispatcher wrote it for: at most one notice per user and message. Null when a command wrote it.</summary>
    public int? OutboxMessageId { get; set; }

    public DateTimeOffset? ReadAt { get; set; }
}
