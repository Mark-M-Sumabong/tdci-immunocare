using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.Application.Communication;

// The Notes & Communication commands (medical-request-audit-communication.md, B1 to B8; contract in
// medical-request-detail.md, section 19). Each checks the permissions, the request access and the thread's sensitivity,
// then the status rules; writes a journal row (codes and counts, never a body); and, for outgoing updates, an outbox row
// with ids only. Anything refused saves nothing.

/// <summary>An external participant of a new thread.</summary>
/// <param name="Kind"><c>ClinicContact</c> or <c>CrewMember</c>.</param>
public sealed record ContactInput(string? Kind, int? Id);

/// <summary>POST .../{id}/threads. The idempotency key is a header.</summary>
public sealed record CreateThreadInput(
    string? Subject,
    string? Audience,
    string? Sensitivity,
    IReadOnlyList<int>? UserIds,
    IReadOnlyList<ContactInput>? Contacts,
    string? Body);

/// <summary>A message recorded on a contact's behalf (B1).</summary>
/// <param name="ContactKind"><c>ClinicContact</c> or <c>CrewMember</c>.</param>
/// <param name="Source"><c>Email</c>, <c>Phone</c> or <c>InPerson</c>.</param>
public sealed record RecordedInput(string? ContactKind, int? ContactId, string? Source, DateTimeOffset? ReceivedAt);

/// <summary>POST /api/threads/{threadId}/messages.</summary>
public sealed record PostMessageInput(string? Body, IReadOnlyList<int>? AttachmentIds, RecordedInput? Recorded);

/// <summary>PATCH /api/threads/{threadId}: any of the three; null leaves it.</summary>
/// <param name="Status"><c>Open</c> or <c>Closed</c>.</param>
/// <param name="Sensitivity">Only <c>Clinical</c> changes anything: it can't be lowered (B3).</param>
public sealed record UpdateThreadInput(uint? Version, string? Subject, string? Status, string? Sensitivity);

public sealed record EditMessageInput(string? Body, uint? Version);

public sealed record VersionInput(uint? Version);

/// <summary>POST .../{id}/note-items. Assignee and due date are for actions only.</summary>
public sealed record NoteItemInput(string? Kind, string? Text, int? SourceMessageId, int? AssigneeUserId, DateOnly? DueDate);

/// <summary>PATCH /api/note-items/{itemId}: the text, assignee and due date as they should be, and done for actions.</summary>
public sealed record UpdateNoteItemInput(uint? Version, string? Text, int? AssigneeUserId, DateOnly? DueDate, bool? Done);

/// <summary>The body of Send Update to Crew, Notify Approver and Broadcast to Team.</summary>
public sealed record OutgoingInput(string? Body);

public enum CommunicationOutcome
{
    Done,

    /// <summary>The same idempotency key already did this: the same answer again.</summary>
    Replayed,

    /// <summary>400 with field errors.</summary>
    Invalid,

    /// <summary>404: the request, thread, message or item isn't visible (including a Clinical thread without clinical access).</summary>
    NotFound,

    /// <summary>404 as well, but logged as <c>access.denied</c> with <see cref="CommunicationResult{T}.MissingPermission"/>.</summary>
    Refused,

    /// <summary>403 <c>not-yours</c>.</summary>
    NotYours,

    /// <summary>409 with <see cref="CommunicationResult{T}.Code"/>.</summary>
    Conflict,
}

/// <param name="RequestId">For a <c>request-closed</c> conflict: the request, for the access log's refusal entry (F2).</param>
public sealed record CommunicationResult<T>(
    CommunicationOutcome Outcome,
    T? Value = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    string? MissingPermission = null,
    int? RequestId = null)
    where T : class
{
    public static CommunicationResult<T> Ok(T value) => new(CommunicationOutcome.Done, value);

    public static CommunicationResult<T> Replay(T value) => new(CommunicationOutcome.Replayed, value);

    public static readonly CommunicationResult<T> NotFound = new(CommunicationOutcome.NotFound);

    public static CommunicationResult<T> RefusedFor(string permission) => new(CommunicationOutcome.Refused, MissingPermission: permission);

    public static CommunicationResult<T> Invalid(FieldErrors errors) => new(CommunicationOutcome.Invalid, Errors: errors.ToDictionary());

    public static CommunicationResult<T> Conflict(string code) => new(CommunicationOutcome.Conflict, Code: code);

    /// <summary>409 <c>request-closed</c> (B8), naming the request for the refusal's access log entry.</summary>
    public static CommunicationResult<T> Closed(int requestId) => new(CommunicationOutcome.Conflict, Code: CommunicationCodes.RequestClosed, RequestId: requestId);

    public static readonly CommunicationResult<T> NotYours = new(CommunicationOutcome.NotYours, Code: CommunicationCodes.NotYours);
}

/// <summary>A command's answer: what changed and its new version; <see cref="LooksClinical"/> drives the composer's notice.</summary>
public sealed record CommunicationChange(int? ThreadId = null, int? MessageId = null, int? NoteItemId = null, uint Version = 0, bool LooksClinical = false);

/// <summary>
/// The communication commands' database work (Infrastructure, Module 7): one unit of work, scoped to the session's client
/// by the query filter. Rows are loaded for update (<c>FOR UPDATE</c>), so the version checked is the version saved.
/// Disposing without <see cref="ICommunicationSession.CommitAsync"/> rolls back.
/// </summary>
public interface ICommunicationStore
{
    Task<ICommunicationSession> BeginAsync(CancellationToken cancellationToken);
}

public interface ICommunicationSession : IAsyncDisposable
{
    Task<CommunicationThread?> ThreadAsync(int threadId, CancellationToken cancellationToken);

    /// <summary>The request's most recent open thread of an audience, of those the viewer may see; null when it has none.</summary>
    Task<CommunicationThread?> ThreadForAsync(int requestId, ThreadAudience audience, bool canViewClinical, CancellationToken cancellationToken);

    Task<CommunicationMessage?> MessageAsync(int messageId, CancellationToken cancellationToken);

    Task<CommunicationNoteItem?> NoteItemAsync(int itemId, CancellationToken cancellationToken);

    Task<CommunicationRead?> ReadAsync(int threadId, int userId, CancellationToken cancellationToken);

    Task<CommunicationThread?> ThreadByKeyAsync(Guid key, CancellationToken cancellationToken);

    Task<CommunicationMessage?> MessageByKeyAsync(Guid key, CancellationToken cancellationToken);

    Task<CommunicationNoteItem?> NoteItemByKeyAsync(Guid key, CancellationToken cancellationToken);

    /// <summary>What the mention rule (B5) needs about each user id, for this request; unknown ids are left out.</summary>
    Task<IReadOnlyList<MentionCandidate>> MentionCandidatesAsync(int requestId, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken);

    /// <summary>Active users of the client who can approve this request (B6): Notify Approver's recipients.</summary>
    Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The internal users taking part in a thread.</summary>
    Task<IReadOnlyList<int>> ParticipantUserIdsAsync(int threadId, CancellationToken cancellationToken);

    /// <summary>
    /// Whether a contact may be on the request's threads: an active contact of the request's clinic, or the request's own
    /// crew member.
    /// </summary>
    Task<bool> ContactAllowedAsync(int requestId, ExternalContactKind kind, int contactId, CancellationToken cancellationToken);

    /// <summary>
    /// The ids among <paramref name="attachmentIds"/> that are this request's files at the <c>communication</c> stage, not
    /// deleted, on no message yet, and uploaded by <paramref name="uploadedBy"/>; of a clinical document type only when
    /// <paramref name="allowClinical"/>.
    /// </summary>
    Task<IReadOnlyList<int>> UsableAttachmentIdsAsync(
        int requestId, int uploadedBy, bool allowClinical, IReadOnlyCollection<int> attachmentIds, CancellationToken cancellationToken);

    /// <summary>One of the user's own notifications, loaded for update; null when it isn't theirs.</summary>
    Task<InAppNotification?> NotificationAsync(int notificationId, int userId, CancellationToken cancellationToken);

    /// <summary>Whether this user already has a thread-read journal row for the thread since <paramref name="since"/>.</summary>
    Task<bool> ReadJournalledSinceAsync(int requestId, int threadId, int userId, DateTimeOffset since, CancellationToken cancellationToken);

    /// <summary>Adds a new row to be inserted at the next save.</summary>
    void Add(object entity);

    /// <summary>Saves (new rows get their ids; journal rows appended so far are written with them).</summary>
    Task SaveAsync(CancellationToken cancellationToken);

    /// <summary>Saves and commits.</summary>
    Task CommitAsync(CancellationToken cancellationToken);
}

/// <summary>The communication commands. Implemented by <see cref="CommunicationService"/>.</summary>
public interface ICommunicationCommands
{
    Task<CommunicationResult<CommunicationChange>> CreateThreadAsync(int requestId, CreateThreadInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> UpdateThreadAsync(int threadId, UpdateThreadInput input, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> PostMessageAsync(int threadId, PostMessageInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> EditMessageAsync(int messageId, EditMessageInput input, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> RetractMessageAsync(int messageId, VersionInput input, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> MarkThreadReadAsync(int threadId, int lastMessageId, CancellationToken cancellationToken);

    /// <summary>Creates a note, action or decision, directly or from a message (<see cref="NoteItemInput.SourceMessageId"/>).</summary>
    Task<CommunicationResult<CommunicationChange>> CreateNoteItemAsync(int requestId, NoteItemInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> UpdateNoteItemAsync(int itemId, UpdateNoteItemInput input, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> SendUpdateToCrewAsync(int requestId, OutgoingInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> NotifyApproverAsync(int requestId, OutgoingInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<CommunicationResult<CommunicationChange>> BroadcastAsync(int requestId, OutgoingInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Marks one of the current user's notifications read. Personal state: not journalled.</summary>
    Task<CommunicationResult<NotificationReadChange>> MarkNotificationReadAsync(int notificationId, CancellationToken cancellationToken);
}

/// <summary>A notification marked read.</summary>
public sealed record NotificationReadChange(int Id, DateTimeOffset ReadAt);

/// <summary>The request as a command sees it, after the access check.</summary>
/// <param name="ClientId">The session's client (never from the request body).</param>
public sealed record CommunicationContext(int UserId, int ClientId, RequestDetailData Request, RequestViewerContext Viewer)
{
    public bool CanViewClinical => Viewer.CanViewClinicalDocuments;

    public MedicalRequestStage Stage => Request.Stage;
}

/// <summary>Who may open a request's Notes &amp; Communication tab, shared by the commands and the queries.</summary>
public sealed class CommunicationAccess(IRequestDetailStore requests, ICurrentClient currentClient, ICurrentUser currentUser, ICurrentPermissions permissions)
{
    /// <summary>The signed-in user; null without one (or without a client).</summary>
    public int? UserId => currentClient.ClientId is null ? null : currentUser.UserId;

    public bool Has(string permission) => permissions.Has(permission);

    /// <summary>
    /// An answer to a clarification can be taken back by whoever wrote it, even when they can only read the request: it
    /// may hold a medical detail (medical-request-actions.md, section 28). Retracting only; editing stays with PostMessage.
    /// </summary>
    public bool MayRetractAsAnswer(CommunicationThread thread, CommunicationMessage message)
    {
        ArgumentNullException.ThrowIfNull(thread);
        ArgumentNullException.ThrowIfNull(message);
        return thread.Kind == ThreadKind.Clarification && message.ActorUserId == UserId && Has(Permissions.MedicalRequestsRespondClarification);
    }

    /// <summary>
    /// ViewCommunication and then <paramref name="permission"/> (refused without reading anything), then the request: null
    /// when the viewer can't open it, it is a draft, or the tab isn't visible to them.
    /// </summary>
    /// <param name="answering">For the files of a clarification's answer: a reader it waits for may add them.</param>
    public async Task<(string? MissingPermission, CommunicationContext? Context)> OpenAsync(
        int requestId, string? permission, CancellationToken cancellationToken, bool answering = false)
    {
        if (currentUser.UserId is not { } userId || currentClient.ClientId is not { } clientId)
        {
            return (null, null);
        }

        foreach (var needed in new[] { Permissions.MedicalRequestsViewCommunication, permission })
        {
            if (needed is not null && !permissions.Has(needed))
            {
                return (needed, null);
            }
        }

        var data = await requests.FindAsync(requestId, Tracking.RequestScopeViewer.From(userId, permissions), cancellationToken);
        if (data is null || data.Stage == MedicalRequestStage.Draft)
        {
            return (null, null);
        }

        // Someone who only reads the request, through their team or as view-all, reads its messages and writes nothing
        // (medical-request-tracking.md, T-3).
        if (data.ReadOnly && permission is not null
            && !(answering && data.AwaitsViewersAnswer && permissions.Has(Permissions.MedicalRequestsRespondClarification)))
        {
            return (permission, null);
        }

        var viewer = RequestDetailService.ViewerFor(data, userId, permissions);
        return RequestDetailTabs.Visible(viewer).Contains(RequestDetailTabs.Notes) ? (null, new CommunicationContext(userId, clientId, data, viewer)) : (null, null);
    }
}

/// <summary>The communication commands (B1 to B8). Every refusal saves nothing.</summary>
public sealed class CommunicationService(
    CommunicationAccess access,
    ICommunicationStore store,
    IRequestJournal journal,
    ICurrentPermissions permissions,
    TimeProvider clock) : ICommunicationCommands
{
    /// <summary>A thread's read is journalled once per user per thread in this window, as audit views are (A5).</summary>
    public static readonly TimeSpan ReadJournalWindow = TimeSpan.FromMinutes(30);

    /// <summary>A recorded message's time may be this far ahead of the server's clock (devices disagree a little).</summary>
    public static readonly TimeSpan ReceivedAtTolerance = TimeSpan.FromMinutes(5);

    public const string SubjectRequired = "Enter a subject of at most 200 characters.";
    public const string BodyRequired = "Write a message.";
    public const string BodyTooLong = "Use at most 4,000 characters.";
    public const string TextRequired = "Enter the text.";
    public const string TextTooLong = "Use at most 1,000 characters.";
    public const string IdempotencyKeyRequired = "Send an Idempotency-Key header (a UUID).";
    public const string AttachmentsUnusable = "Attach files you uploaded for this message. Clinical documents go in a Clinical thread.";

    // Subjects of the threads the outgoing actions start when the request has none yet (B6).
    public const string CrewThreadSubject = "Updates to crew";
    public const string ApproverThreadSubject = "Approver updates";

    public async Task<CommunicationResult<CommunicationChange>> CreateThreadAsync(int requestId, CreateThreadInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, Permissions.MedicalRequestsPostMessage, cancellationToken);
        if (Refusal(missing, context) is { } refusal)
        {
            return refusal;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        var subject = input.Subject?.Trim();
        if (string.IsNullOrEmpty(subject) || subject.Length > CommunicationThread.SubjectMaxLength)
        {
            errors.Add(CommunicationFields.Subject, SubjectRequired);
        }

        var audience = Parse<ThreadAudience>(input.Audience, CommunicationFields.Audience, "Choose who the thread is with.", errors);
        var sensitivity = input.Sensitivity is null
            ? ThreadSensitivity.Standard
            : Parse<ThreadSensitivity>(input.Sensitivity, CommunicationFields.Sensitivity, "Choose Standard or Clinical.", errors);
        if (sensitivity == ThreadSensitivity.Clinical && !context!.CanViewClinical)
        {
            // Nobody starts a thread they couldn't read.
            errors.Add(CommunicationFields.Sensitivity, "You can't start a Clinical thread.");
        }

        var body = Body(input.Body, errors);
        if (!errors.IsEmpty)
        {
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        if (!CommunicationRules.MayPost(audience, context!.Stage, recorded: false))
        {
            return CommunicationResult<CommunicationChange>.Closed(requestId);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.ThreadByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.MedicalRequestId == requestId
                ? CommunicationResult<CommunicationChange>.Replay(new CommunicationChange(ThreadId: earlier.Id, Version: earlier.Version))
                : KeyReused();
        }

        // Internal participants must be able to read the thread (B5's rule); external ones must belong to the request.
        var userIds = (input.UserIds ?? []).Where(id => id != context.UserId).Distinct().ToList();
        var eligible = CommunicationRules.Eligible(await session.MentionCandidatesAsync(requestId, userIds, cancellationToken), sensitivity);
        if (userIds.Any(id => !eligible.Contains(id)))
        {
            errors.Add("userIds", "Choose people who can read this thread.");
        }

        var contacts = new List<(ExternalContactKind Kind, int Id)>();
        foreach (var contact in input.Contacts ?? [])
        {
            if (!Enum.TryParse<ExternalContactKind>(contact.Kind, ignoreCase: false, out var kind) || contact.Id is not { } id
                || !ContactFits(audience, kind) || !await session.ContactAllowedAsync(requestId, kind, id, cancellationToken))
            {
                errors.Add("contacts", "Choose a contact of this request's clinic, or its crew member, for a thread with them.");
                break;
            }

            contacts.Add((kind, id));
        }

        if (!errors.IsEmpty)
        {
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        var now = clock.GetUtcNow();
        var clientId = context.ClientId;
        var thread = new CommunicationThread
        {
            ClientId = clientId,
            MedicalRequestId = requestId,
            Subject = subject!,
            Audience = audience,
            Sensitivity = sensitivity,
            Status = ThreadStatus.Open,
            IdempotencyKey = key,
        };
        session.Add(thread);
        await session.SaveAsync(cancellationToken);

        session.Add(CommunicationParticipant.ForUser(clientId, thread.Id, context.UserId));
        foreach (var userId in userIds)
        {
            session.Add(CommunicationParticipant.ForUser(clientId, thread.Id, userId));
        }

        foreach (var (kind, id) in contacts.Distinct())
        {
            session.Add(CommunicationParticipant.ForContact(clientId, thread.Id, kind, id));
        }

        Journal(thread, RequestEventCodes.ThreadCreated, (EventParams.Audience, audience), (EventParams.ThreadSensitivity, sensitivity));
        var message = await AddMessageAsync(session, journal, context.UserId, thread, body!, MessageSource.Portal, recorded: null, attachmentIds: [], key: null, now, cancellationToken);
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(thread.Id, message.Id, Version: thread.Version, LooksClinical: message.LooksClinical));
    }

    public async Task<CommunicationResult<CommunicationChange>> UpdateThreadAsync(int threadId, UpdateThreadInput input, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (refusal, context, thread) = await ThreadAsync(session, threadId, Permissions.MedicalRequestsPostMessage, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        if (thread!.CreatedBy != context!.UserId && !permissions.Has(Permissions.UsersManage))
        {
            // B1: the creator or Administrator (who holds every permission, users.manage among them).
            return CommunicationResult<CommunicationChange>.NotYours;
        }

        var errors = new FieldErrors();
        var subject = input.Subject?.Trim();
        if (input.Subject is not null && (string.IsNullOrEmpty(subject) || subject.Length > CommunicationThread.SubjectMaxLength))
        {
            errors.Add(CommunicationFields.Subject, SubjectRequired);
        }

        ThreadStatus? status = input.Status is null ? null : Parse<ThreadStatus>(input.Status, "status", "Choose Open or Closed.", errors);
        ThreadSensitivity? sensitivity = input.Sensitivity is null ? null : Parse<ThreadSensitivity>(input.Sensitivity, CommunicationFields.Sensitivity, "Choose Standard or Clinical.", errors);
        if (input.Version is null)
        {
            errors.Add(CommunicationFields.Version, "Send the thread's version.");
        }

        if (!errors.IsEmpty)
        {
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        if (input.Version != thread.Version)
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.Stale);
        }

        var changes = new List<string>();
        if (subject is not null && !string.Equals(subject, thread.Subject, StringComparison.Ordinal))
        {
            thread.Subject = subject;
            changes.Add("renamed");
        }

        if (sensitivity is { } raised && raised != thread.Sensitivity)
        {
            if (!thread.ChangeSensitivity(raised))
            {
                return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.SensitivityLowered);
            }

            if (!context.CanViewClinical)
            {
                errors.Add(CommunicationFields.Sensitivity, "You can't make a thread Clinical.");
                return CommunicationResult<CommunicationChange>.Invalid(errors);
            }

            changes.Add("sensitivity-raised");
        }

        if (status is { } next && next != thread.Status)
        {
            if (next == ThreadStatus.Closed)
            {
                thread.Close(context.UserId, clock.GetUtcNow());
                changes.Add("closed");
            }
            else
            {
                thread.Reopen();
                changes.Add("reopened");
            }
        }

        if (changes.Count == 0)
        {
            return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(thread.Id, Version: thread.Version));
        }

        Journal(thread, RequestEventCodes.ThreadUpdated, (EventParams.Audience, thread.Audience), (EventParams.Change, changes));
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(thread.Id, Version: thread.Version));
    }

    public async Task<CommunicationResult<CommunicationChange>> PostMessageAsync(int threadId, PostMessageInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var recordedInput = input.Recorded;
        await using var session = await store.BeginAsync(cancellationToken);
        var (refusal, context, thread) = await ThreadAsync(session, threadId, Permissions.MedicalRequestsPostMessage, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        if (recordedInput is not null && !permissions.Has(Permissions.MedicalRequestsRecordExternalMessage))
        {
            return CommunicationResult<CommunicationChange>.RefusedFor(Permissions.MedicalRequestsRecordExternalMessage);
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        var body = Body(input.Body, errors);
        var attachmentIds = (input.AttachmentIds ?? []).Distinct().ToList();
        if (attachmentIds.Count > CommunicationMessageAttachment.MaxPerMessage)
        {
            errors.Add(CommunicationFields.Attachments, "Attach at most 5 files.");
        }

        Recorded? recorded = null;
        if (recordedInput is not null)
        {
            recorded = await RecordedAsync(session, context!, thread!, recordedInput, errors, cancellationToken);
        }

        if (!errors.IsEmpty)
        {
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        if (await session.MessageByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.ThreadId == threadId
                ? CommunicationResult<CommunicationChange>.Replay(new CommunicationChange(threadId, earlier.Id, Version: earlier.Version, LooksClinical: earlier.LooksClinical))
                : KeyReused();
        }

        if (thread!.Status == ThreadStatus.Closed)
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.ThreadClosed);
        }

        if (!CommunicationRules.MayPost(thread.Audience, context!.Stage, recorded is not null))
        {
            return CommunicationResult<CommunicationChange>.Closed(thread.MedicalRequestId);
        }

        if (attachmentIds.Count > 0)
        {
            // Only the writer's own unattached files; a clinical document type only in a Clinical thread (B3), so a file is
            // never more sensitive than the thread that shows it.
            var usable = await session.UsableAttachmentIdsAsync(
                context.Request.Id, context.UserId, thread.Sensitivity == ThreadSensitivity.Clinical, attachmentIds, cancellationToken);
            if (usable.Count != attachmentIds.Count)
            {
                errors.Add(CommunicationFields.Attachments, AttachmentsUnusable);
                return CommunicationResult<CommunicationChange>.Invalid(errors);
            }
        }

        var message = await AddMessageAsync(
            session, journal, context.UserId, thread, body!, recorded?.Source ?? MessageSource.Portal, recorded, attachmentIds, key, clock.GetUtcNow(), cancellationToken);
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(thread.Id, message.Id, Version: message.Version, LooksClinical: message.LooksClinical));
    }

    public async Task<CommunicationResult<CommunicationChange>> EditMessageAsync(int messageId, EditMessageInput input, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (refusal, context, thread, message) = await MessageAsync(session, messageId, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        var errors = new FieldErrors();
        var body = Body(input.Body, errors);
        if (!errors.IsEmpty)
        {
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        if (message!.ActorUserId != context!.UserId)
        {
            return CommunicationResult<CommunicationChange>.NotYours;
        }

        if (input.Version != message.Version)
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.Stale);
        }

        if (message.IsRetracted)
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.Retracted);
        }

        var now = clock.GetUtcNow();
        if (!message.CanEdit(context.UserId, now))
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.EditWindowPassed);
        }

        if (thread!.Status == ThreadStatus.Closed)
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.ThreadClosed);
        }

        if (!CommunicationRules.MayPost(thread.Audience, context.Stage, message.IsRecorded))
        {
            return CommunicationResult<CommunicationChange>.Closed(thread.MedicalRequestId);
        }

        var before = MessageText.MentionedUserIds(message.Body).ToHashSet();
        session.Add(message.Edit(body!, CommunicationRules.LooksClinical(thread.Sensitivity, body!), context.UserId, now));

        // Users mentioned for the first time by the edit are mentioned and notified; nobody is notified twice.
        var added = MessageText.MentionedUserIds(body!).Where(id => !before.Contains(id)).ToList();
        var mentioned = await MentionAsync(session, context.UserId, thread, message, added, cancellationToken);
        Journal(thread, RequestEventCodes.MessageEdited, (EventParams.Audience, thread.Audience), (EventParams.Mentions, mentioned));
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(thread.Id, message.Id, Version: message.Version, LooksClinical: message.LooksClinical));
    }

    public async Task<CommunicationResult<CommunicationChange>> RetractMessageAsync(int messageId, VersionInput input, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (refusal, context, thread, message) = await MessageAsync(session, messageId, cancellationToken, retracting: true);
        if (refusal is not null)
        {
            return refusal;
        }

        if (message!.ActorUserId != context!.UserId)
        {
            return CommunicationResult<CommunicationChange>.NotYours;
        }

        if (input.Version != message.Version)
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.Stale);
        }

        if (!message.CanRetract(context.UserId))
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.Retracted);
        }

        message.Retract(context.UserId, clock.GetUtcNow());
        Journal(thread!, RequestEventCodes.MessageRetracted, (EventParams.Audience, thread!.Audience));
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(thread.Id, message.Id, Version: message.Version));
    }

    public async Task<CommunicationResult<CommunicationChange>> MarkThreadReadAsync(int threadId, int lastMessageId, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var (refusal, context, thread) = await ThreadAsync(session, threadId, permission: null, cancellationToken);
        if (refusal is not null)
        {
            return refusal;
        }

        if (await session.MessageAsync(lastMessageId, cancellationToken) is not { } message || message.ThreadId != threadId)
        {
            return CommunicationResult<CommunicationChange>.NotFound;
        }

        var now = clock.GetUtcNow();
        var read = await session.ReadAsync(threadId, context!.UserId, cancellationToken);
        if (read is null)
        {
            read = new CommunicationRead { ClientId = thread!.ClientId, ThreadId = threadId, UserId = context.UserId, LastReadMessageId = 0 };
            session.Add(read);
        }

        if (!read.Advance(message.Id, now))
        {
            return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(threadId, read.LastReadMessageId));
        }

        // A read is journalled once per visit (A5's window), so opening a thread again and again doesn't flood the trail.
        if (!await session.ReadJournalledSinceAsync(thread!.MedicalRequestId, threadId, context.UserId, now - ReadJournalWindow, cancellationToken))
        {
            Journal(thread, RequestEventCodes.ThreadRead, (EventParams.Audience, thread.Audience));
        }

        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(threadId, read.LastReadMessageId));
    }

    public async Task<CommunicationResult<CommunicationChange>> CreateNoteItemAsync(int requestId, NoteItemInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, Permissions.MedicalRequestsManageNoteItems, cancellationToken);
        if (Refusal(missing, context) is { } refusal)
        {
            return refusal;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        var kind = Parse<NoteItemKind>(input.Kind, CommunicationFields.Kind, "Choose a key note, an action or a decision.", errors);
        var text = NoteText(input.Text, errors);
        if (kind != NoteItemKind.Action && (input.AssigneeUserId is not null || input.DueDate is not null))
        {
            errors.Add(CommunicationFields.Assignee, "Only actions have an assignee and a due date.");
        }

        if (!errors.IsEmpty)
        {
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.NoteItemByKeyAsync(key, cancellationToken) is { } earlier)
        {
            return earlier.MedicalRequestId == requestId
                ? CommunicationResult<CommunicationChange>.Replay(new CommunicationChange(NoteItemId: earlier.Id, Version: earlier.Version))
                : KeyReused();
        }

        var sensitivity = ThreadSensitivity.Standard;
        if (input.SourceMessageId is { } sourceId)
        {
            var source = await session.MessageAsync(sourceId, cancellationToken);
            var sourceThread = source is null ? null : await session.ThreadAsync(source.ThreadId, cancellationToken);
            if (source is null || sourceThread is null || sourceThread.MedicalRequestId != requestId
                || !CommunicationRules.CanSee(sourceThread.Sensitivity, context!.CanViewClinical) || source.IsRetracted)
            {
                errors.Add(CommunicationFields.SourceMessage, "Choose a message of this request.");
                return CommunicationResult<CommunicationChange>.Invalid(errors);
            }

            sensitivity = sourceThread.Sensitivity;
        }

        if (input.AssigneeUserId is { } assignee && !await AssignableAsync(session, requestId, assignee, sensitivity, cancellationToken))
        {
            errors.Add(CommunicationFields.Assignee, "Choose someone who can see this request's communication.");
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        var item = new CommunicationNoteItem
        {
            ClientId = context!.ClientId,
            MedicalRequestId = requestId,
            Kind = kind,
            Text = text!,
            SourceMessageId = input.SourceMessageId,
            Sensitivity = sensitivity,
            AssigneeUserId = input.AssigneeUserId,
            DueDate = input.DueDate,
            IdempotencyKey = key,
        };
        session.Add(item);
        Journal(requestId, sensitivity, RequestEventCodes.NoteItemCreated, (EventParams.Kind, kind), (EventParams.Change, input.SourceMessageId is null ? "direct" : "from-message"));
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(NoteItemId: item.Id, Version: item.Version));
    }

    public async Task<CommunicationResult<CommunicationChange>> UpdateNoteItemAsync(int itemId, UpdateNoteItemInput input, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.NoteItemAsync(itemId, cancellationToken) is not { } item)
        {
            return CommunicationResult<CommunicationChange>.NotFound;
        }

        var (missing, context) = await access.OpenAsync(item.MedicalRequestId, Permissions.MedicalRequestsManageNoteItems, cancellationToken);
        if (Refusal(missing, context) is { } refusal)
        {
            return refusal;
        }

        if (!CommunicationRules.CanSee(item.Sensitivity, context!.CanViewClinical))
        {
            return CommunicationResult<CommunicationChange>.NotFound;
        }

        var errors = new FieldErrors();
        var text = NoteText(input.Text, errors);
        if (item.Kind != NoteItemKind.Action && (input.AssigneeUserId is not null || input.DueDate is not null || input.Done is not null))
        {
            errors.Add(CommunicationFields.Assignee, "Only actions have an assignee, a due date and a done state.");
        }

        if (!errors.IsEmpty)
        {
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        if (input.Version != item.Version)
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.Stale);
        }

        if (input.AssigneeUserId is { } assignee && assignee != item.AssigneeUserId
            && !await AssignableAsync(session, item.MedicalRequestId, assignee, item.Sensitivity, cancellationToken))
        {
            errors.Add(CommunicationFields.Assignee, "Choose someone who can see this request's communication.");
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        var changes = new List<string>();
        if (!string.Equals(text, item.Text, StringComparison.Ordinal))
        {
            item.Text = text!;
            changes.Add("edited");
        }

        if (item.Kind == NoteItemKind.Action)
        {
            if (input.AssigneeUserId != item.AssigneeUserId || input.DueDate != item.DueDate)
            {
                item.AssigneeUserId = input.AssigneeUserId;
                item.DueDate = input.DueDate;
                changes.Add("assigned");
            }

            if (input.Done is { } done && done != item.IsDone)
            {
                item.SetDone(done, context.UserId, clock.GetUtcNow());
                changes.Add(done ? "done" : "reopened");
            }
        }

        if (changes.Count == 0)
        {
            return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(NoteItemId: item.Id, Version: item.Version));
        }

        Journal(item.MedicalRequestId, item.Sensitivity, RequestEventCodes.NoteItemUpdated, (EventParams.Kind, item.Kind), (EventParams.Change, changes));
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(NoteItemId: item.Id, Version: item.Version));
    }

    public async Task<CommunicationResult<NotificationReadChange>> MarkNotificationReadAsync(int notificationId, CancellationToken cancellationToken)
    {
        await using var session = await store.BeginAsync(cancellationToken);
        var userId = access.UserId;
        if (userId is null || await session.NotificationAsync(notificationId, userId.Value, cancellationToken) is not { MedicalRequestId: { } requestId } notification)
        {
            return CommunicationResult<NotificationReadChange>.NotFound;
        }

        // The tab's rules apply to its notifications: ViewCommunication, the request, and the thread's sensitivity.
        var (missing, context) = await access.OpenAsync(requestId, permission: null, cancellationToken);
        if (missing is not null)
        {
            return CommunicationResult<NotificationReadChange>.RefusedFor(missing);
        }

        if (context is null
            || (notification.ThreadId is { } threadId
                && (await session.ThreadAsync(threadId, cancellationToken) is not { } thread || !CommunicationRules.CanSee(thread.Sensitivity, context.CanViewClinical))))
        {
            return CommunicationResult<NotificationReadChange>.NotFound;
        }

        if (notification.ReadAt is { } readAt)
        {
            return CommunicationResult<NotificationReadChange>.Ok(new NotificationReadChange(notification.Id, readAt));
        }

        var now = clock.GetUtcNow();
        notification.ReadAt = now;
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<NotificationReadChange>.Ok(new NotificationReadChange(notification.Id, now));
    }

    public Task<CommunicationResult<CommunicationChange>> SendUpdateToCrewAsync(int requestId, OutgoingInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        OutgoingAsync(requestId, input, idempotencyKey, ThreadAudience.Crew, cancellationToken);

    public Task<CommunicationResult<CommunicationChange>> NotifyApproverAsync(int requestId, OutgoingInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        OutgoingAsync(requestId, input, idempotencyKey, ThreadAudience.Approver, cancellationToken);

    public Task<CommunicationResult<CommunicationChange>> BroadcastAsync(int requestId, OutgoingInput input, string? idempotencyKey, CancellationToken cancellationToken) =>
        OutgoingAsync(requestId, input, idempotencyKey, ThreadAudience.InternalTeam, cancellationToken);

    /// <summary>
    /// The three outgoing actions (B6): post to the audience's thread (starting one for crew and approvers when there is
    /// none), notify in the app, and queue an outbox row with ids only. A crew update shows "Queued" until something can reach crew members.
    /// </summary>
    private async Task<CommunicationResult<CommunicationChange>> OutgoingAsync(
        int requestId, OutgoingInput input, string? idempotencyKey, ThreadAudience audience, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, Permissions.MedicalRequestsSendExternalUpdate, cancellationToken);
        if (Refusal(missing, context) is { } refusal)
        {
            return refusal;
        }

        var errors = new FieldErrors();
        var key = Key(idempotencyKey, errors);
        var body = Body(input.Body, errors);
        if (!errors.IsEmpty)
        {
            return CommunicationResult<CommunicationChange>.Invalid(errors);
        }

        if (!CommunicationRules.MaySendOutgoing(context!.Stage))
        {
            return CommunicationResult<CommunicationChange>.Closed(requestId);
        }

        await using var session = await store.BeginAsync(cancellationToken);
        if (await session.MessageByKeyAsync(key, cancellationToken) is { } earlier)
        {
            var earlierThread = await session.ThreadAsync(earlier.ThreadId, cancellationToken);
            return earlierThread?.MedicalRequestId == requestId && earlierThread.Audience == audience
                ? CommunicationResult<CommunicationChange>.Replay(new CommunicationChange(earlier.ThreadId, earlier.Id, Version: earlier.Version))
                : KeyReused();
        }

        var thread = await session.ThreadForAsync(requestId, audience, context.CanViewClinical, cancellationToken);
        var candidates = audience switch
        {
            ThreadAudience.Approver => (await session.ApproverUserIdsAsync(requestId, cancellationToken)).Where(id => id != context.UserId).Distinct().ToList(),
            ThreadAudience.InternalTeam => thread is null ? [] : (await session.ParticipantUserIdsAsync(thread.Id, cancellationToken)).Where(id => id != context.UserId).Distinct().ToList(),
            _ => [],
        };

        // Only people who can open what they are told about (B5's rule): a notification nobody can follow is noise, and a
        // participant may have lost access since the thread began.
        var eligible = candidates.Count == 0
            ? new HashSet<int>()
            : CommunicationRules.Eligible(
                await session.MentionCandidatesAsync(requestId, candidates, cancellationToken), thread?.Sensitivity ?? ThreadSensitivity.Standard);
        var recipients = candidates.Where(eligible.Contains).ToList();
        if (audience != ThreadAudience.Crew && recipients.Count == 0)
        {
            return CommunicationResult<CommunicationChange>.Conflict(CommunicationCodes.NoRecipients);
        }

        var clientId = context.ClientId;
        if (thread is null)
        {
            thread = await StartOutgoingThreadAsync(session, journal, clientId, requestId, audience, context.UserId, context.Request.Crew.Id, cancellationToken);
        }

        var now = clock.GetUtcNow();
        var message = await AddMessageAsync(session, journal, context.UserId, thread, body!, MessageSource.Portal, recorded: null, attachmentIds: [], key, now, cancellationToken);
        var kind = audience == ThreadAudience.Approver ? NotificationKind.ApproverNotified : NotificationKind.Broadcast;
        foreach (var userId in audience == ThreadAudience.Crew ? [] : recipients)
        {
            session.Add(new InAppNotification
            {
                ClientId = clientId,
                UserId = userId,
                Kind = kind,
                MedicalRequestId = requestId,
                ThreadId = thread.Id,
                MessageId = message.Id,
            });
        }

        var outbox = audience switch
        {
            ThreadAudience.Crew => new CrewUpdateRequestedEvent(clientId, requestId, thread.Id, message.Id, context.Request.Crew.Id).ToOutbox(),
            ThreadAudience.Approver => new ApproverNotifiedEvent(clientId, requestId, thread.Id, message.Id, recipients).ToOutbox(),
            _ => new TeamBroadcastEvent(clientId, requestId, thread.Id, message.Id, recipients).ToOutbox(),
        };
        await QueueAsync(session, message, outbox, now, cancellationToken);

        var code = audience switch
        {
            ThreadAudience.Crew => RequestEventCodes.CrewUpdateSent,
            ThreadAudience.Approver => RequestEventCodes.ApproverNotified,
            _ => RequestEventCodes.TeamBroadcast,
        };
        Journal(thread, code, (EventParams.Recipients, audience == ThreadAudience.Crew ? 1 : recipients.Count));
        await session.CommitAsync(cancellationToken);
        return CommunicationResult<CommunicationChange>.Ok(new CommunicationChange(thread.Id, message.Id, Version: message.Version));
    }

    /// <summary>
    /// Starts the Standard thread an outgoing message needs when the request has none (B6), with its writer and, for crew,
    /// the crew member. Shared with the crew reminder (medical-request-tracking.md, decision 8).
    /// </summary>
    internal static async Task<CommunicationThread> StartOutgoingThreadAsync(
        ICommunicationSession session,
        IRequestJournal journal,
        int clientId,
        int requestId,
        ThreadAudience audience,
        int userId,
        int crewMemberId,
        CancellationToken cancellationToken)
    {
        var thread = new CommunicationThread
        {
            ClientId = clientId,
            MedicalRequestId = requestId,
            Subject = audience == ThreadAudience.Crew ? CrewThreadSubject : ApproverThreadSubject,
            Audience = audience,
            Sensitivity = ThreadSensitivity.Standard,
            Status = ThreadStatus.Open,
        };
        session.Add(thread);
        await session.SaveAsync(cancellationToken);
        session.Add(CommunicationParticipant.ForUser(clientId, thread.Id, userId));
        if (audience == ThreadAudience.Crew)
        {
            session.Add(CommunicationParticipant.ForContact(clientId, thread.Id, ExternalContactKind.CrewMember, crewMemberId));
        }

        Journal(journal, thread, RequestEventCodes.ThreadCreated, (EventParams.Audience, audience), (EventParams.ThreadSensitivity, thread.Sensitivity));
        return thread;
    }

    /// <summary>Queues a message's outbox row (B6).</summary>
    internal static async Task QueueAsync(
        ICommunicationSession session, CommunicationMessage message, OutboxEvent outbox, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var row = new OutboxMessage
        {
            ClientId = message.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = now,
        };
        session.Add(row);
        await session.SaveAsync(cancellationToken);
        message.OutboxMessageId = row.Id;
    }

    /// <summary>Adds a message with its mentions, notifications, attachments and journal row (saved once, for its id).</summary>
    internal static async Task<CommunicationMessage> AddMessageAsync(
        ICommunicationSession session,
        IRequestJournal journal,
        int userId,
        CommunicationThread thread,
        string body,
        MessageSource source,
        Recorded? recorded,
        IReadOnlyList<int> attachmentIds,
        Guid? key,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var message = new CommunicationMessage
        {
            ClientId = thread.ClientId,
            ThreadId = thread.Id,
            Body = body,
            ActorUserId = userId,
            OnBehalfOfKind = recorded?.Kind,
            OnBehalfOfId = recorded?.ContactId,
            Source = source,
            ReceivedAt = recorded?.ReceivedAt,
            PostedAt = now,
            LooksClinical = CommunicationRules.LooksClinical(thread.Sensitivity, body),
            IdempotencyKey = key,
        };
        session.Add(message);
        await session.SaveAsync(cancellationToken);

        foreach (var attachmentId in attachmentIds)
        {
            session.Add(new CommunicationMessageAttachment { ClientId = thread.ClientId, MedicalRequestId = thread.MedicalRequestId, MessageId = message.Id, AttachmentId = attachmentId });
        }

        var mentioned = await MentionAsync(session, userId, thread, message, MessageText.MentionedUserIds(body), cancellationToken);
        if (recorded is not null)
        {
            journal.Append(Draft(thread.MedicalRequestId, thread.Sensitivity, RequestEventCodes.MessageRecorded,
                (EventParams.ThreadId, thread.Id), (EventParams.Audience, thread.Audience), (EventParams.MessageSource, source)) with
            {
                OnBehalfOfKind = recorded.Kind,
                OnBehalfOfId = recorded.ContactId,
                Source = source,
            });
        }
        else
        {
            Journal(journal, thread, RequestEventCodes.MessagePosted,
                (EventParams.Audience, thread.Audience), (EventParams.Attachments, attachmentIds.Count), (EventParams.Mentions, mentioned));
        }

        return message;
    }

    /// <summary>Mentions and notifies the eligible users among <paramref name="userIds"/> (B5), never the writer; returns how many.</summary>
    private static async Task<int> MentionAsync(
        ICommunicationSession session, int writerId, CommunicationThread thread, CommunicationMessage message, IReadOnlyList<int> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return 0;
        }

        var eligible = CommunicationRules.Eligible(await session.MentionCandidatesAsync(thread.MedicalRequestId, userIds, cancellationToken), thread.Sensitivity);
        var count = 0;
        foreach (var userId in userIds.Where(eligible.Contains))
        {
            session.Add(new CommunicationMention { ClientId = thread.ClientId, MessageId = message.Id, UserId = userId });
            count++;
            if (userId != writerId)
            {
                session.Add(new InAppNotification
                {
                    ClientId = thread.ClientId,
                    UserId = userId,
                    Kind = NotificationKind.Mention,
                    MedicalRequestId = thread.MedicalRequestId,
                    ThreadId = thread.Id,
                    MessageId = message.Id,
                });
            }
        }

        return count;
    }

    internal sealed record Recorded(ExternalContactKind Kind, int ContactId, MessageSource Source, DateTimeOffset ReceivedAt);

    /// <summary>
    /// A recorded message's details (B1): a clinic contact in a Clinic thread or the crew member in a Crew thread, by
    /// Email, Phone or InPerson, received at a time that isn't in the future. Null (with errors) otherwise.
    /// </summary>
    private async Task<Recorded?> RecordedAsync(
        ICommunicationSession session, CommunicationContext context, CommunicationThread thread, RecordedInput input, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<ExternalContactKind>(input.ContactKind, ignoreCase: false, out var kind) || input.ContactId is not { } contactId
            || !ContactFits(thread.Audience, kind) || !await session.ContactAllowedAsync(context.Request.Id, kind, contactId, cancellationToken))
        {
            errors.Add(CommunicationFields.Contact, "Choose the clinic contact or crew member this thread is with.");
            return null;
        }

        if (!Enum.TryParse<MessageSource>(input.Source, ignoreCase: false, out var source)
            || source is not (MessageSource.Email or MessageSource.Phone or MessageSource.InPerson))
        {
            errors.Add(CommunicationFields.Source, "Choose Email, Phone or In person.");
            return null;
        }

        if (input.ReceivedAt is not { } receivedAt || receivedAt > clock.GetUtcNow() + ReceivedAtTolerance)
        {
            errors.Add(CommunicationFields.ReceivedAt, "Enter when it was received; it can't be in the future.");
            return null;
        }

        return new Recorded(kind, contactId, source, receivedAt);
    }

    /// <summary>A clinic contact belongs on a Clinic thread, the crew member on a Crew thread.</summary>
    private static bool ContactFits(ThreadAudience audience, ExternalContactKind kind) =>
        (audience, kind) is (ThreadAudience.Clinic, ExternalContactKind.ClinicContact) or (ThreadAudience.Crew, ExternalContactKind.CrewMember);

    private static async Task<bool> AssignableAsync(ICommunicationSession session, int requestId, int userId, ThreadSensitivity sensitivity, CancellationToken cancellationToken) =>
        CommunicationRules.Eligible(await session.MentionCandidatesAsync(requestId, [userId], cancellationToken), sensitivity).Contains(userId);

    /// <summary>The thread, its request opened for the viewer, and the thread's visibility; a refusal otherwise.</summary>
    private async Task<(CommunicationResult<CommunicationChange>? Refusal, CommunicationContext? Context, CommunicationThread? Thread)> ThreadAsync(
        ICommunicationSession session, int threadId, string? permission, CancellationToken cancellationToken)
    {
        if (await session.ThreadAsync(threadId, cancellationToken) is not { } thread)
        {
            return (CommunicationResult<CommunicationChange>.NotFound, null, null);
        }

        var (missing, context) = await access.OpenAsync(thread.MedicalRequestId, permission, cancellationToken);
        if (Refusal(missing, context) is { } refusal)
        {
            return (refusal, null, null);
        }

        // B3: a Clinical thread is absent for a viewer without clinical access.
        return CommunicationRules.CanSee(thread.Sensitivity, context!.CanViewClinical)
            ? (null, context, thread)
            : (CommunicationResult<CommunicationChange>.NotFound, null, null);
    }

    private async Task<(CommunicationResult<CommunicationChange>? Refusal, CommunicationContext? Context, CommunicationThread? Thread, CommunicationMessage? Message)> MessageAsync(
        ICommunicationSession session, int messageId, CancellationToken cancellationToken, bool retracting = false)
    {
        if (await session.MessageAsync(messageId, cancellationToken) is not { } message)
        {
            return (CommunicationResult<CommunicationChange>.NotFound, null, null, null);
        }

        // Taking back one's own answer needs only that the request can still be read.
        var permission = retracting && await session.ThreadAsync(message.ThreadId, cancellationToken) is { } own && access.MayRetractAsAnswer(own, message)
            ? null
            : Permissions.MedicalRequestsPostMessage;
        var (refusal, context, thread) = await ThreadAsync(session, message.ThreadId, permission, cancellationToken);
        return (refusal, context, thread, message);
    }

    private static CommunicationResult<CommunicationChange>? Refusal(string? missing, CommunicationContext? context) =>
        missing is not null
            ? CommunicationResult<CommunicationChange>.RefusedFor(missing)
            : context is null ? CommunicationResult<CommunicationChange>.NotFound : null;

    private static CommunicationResult<CommunicationChange> KeyReused()
    {
        var errors = new FieldErrors();
        errors.Add("idempotencyKey", "This Idempotency-Key was already used for another action. Send a new one.");
        return CommunicationResult<CommunicationChange>.Invalid(errors);
    }

    private static Guid Key(string? idempotencyKey, FieldErrors errors)
    {
        if (Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) && key != Guid.Empty)
        {
            return key;
        }

        errors.Add("idempotencyKey", IdempotencyKeyRequired);
        return Guid.Empty;
    }

    private static string? Body(string? text, FieldErrors errors)
    {
        var body = MessageText.Normalize(text);
        if (body is null)
        {
            errors.Add(CommunicationFields.Body, BodyRequired);
        }
        else if (body.Length > CommunicationMessage.BodyMaxLength)
        {
            errors.Add(CommunicationFields.Body, BodyTooLong);
        }

        return body;
    }

    private static string? NoteText(string? input, FieldErrors errors)
    {
        var text = MessageText.Normalize(input);
        if (text is null)
        {
            errors.Add(CommunicationFields.Text, TextRequired);
        }
        else if (text.Length > CommunicationNoteItem.TextMaxLength)
        {
            errors.Add(CommunicationFields.Text, TextTooLong);
        }

        return text;
    }

    private static T Parse<T>(string? value, string field, string message, FieldErrors errors)
        where T : struct, Enum
    {
        // Names only: "1" or "Clinical,Standard" would parse as numbers or flags.
        if (value is not null && Enum.GetNames<T>().Contains(value, StringComparer.Ordinal))
        {
            return Enum.Parse<T>(value);
        }

        errors.Add(field, message);
        return default;
    }

    /// <summary>A thread's row carries the thread id (internal: never shown), so a store can find a user's reads of it.</summary>
    private void Journal(CommunicationThread thread, string code, params (string Name, object? Value)[] parameters) =>
        Journal(journal, thread, code, parameters);

    internal static void Journal(IRequestJournal journal, CommunicationThread thread, string code, params (string Name, object? Value)[] parameters) =>
        journal.Append(Draft(thread.MedicalRequestId, thread.Sensitivity, code, [(EventParams.ThreadId, thread.Id), .. parameters]));

    private void Journal(int requestId, ThreadSensitivity sensitivity, string code, params (string Name, object? Value)[] parameters) =>
        journal.Append(Draft(requestId, sensitivity, code, parameters));

    /// <summary>A journal row with the thread's sensitivity (B3): codes and counts only, never a body or a subject.</summary>
    private static RequestEventDraft Draft(int requestId, ThreadSensitivity sensitivity, string code, params (string Name, object? Value)[] parameters) =>
        RequestEventDraft.Of(requestId, code, parameters) with
        {
            Sensitivity = sensitivity == ThreadSensitivity.Clinical ? EventSensitivity.Clinical : EventSensitivity.Standard,
        };
}
