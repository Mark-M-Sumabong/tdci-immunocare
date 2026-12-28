using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Communication;

namespace ImmunoCare.Application.Communication;

// The Notes & Communication reads (section 19). A Clinical thread, its messages, notes made from it and notifications
// about it are absent for a viewer without clinical access (B3): left out here, before anything is counted.

/// <summary>Someone on a thread or a message: a user (with roles), a clinic contact (title and clinic), or the crew member.</summary>
/// <param name="Kind"><c>User</c>, <c>ClinicContact</c>, <c>CrewMember</c> or <c>System</c>.</param>
/// <param name="Detail">Roles for a user ("Approver"), "Clinic Coordinator · HealthFirst Clinic" for a contact, "Crew" for crew.</param>
/// <param name="ContactId">A clinic contact's or crew member's id, for recording a message from them; null for users.</param>
public sealed record PersonView(string Kind, string? Name, string? Detail, int? UserId = null, int? ContactId = null);

/// <param name="Kind"><c>General</c>, or <c>Clarification</c> for one round of a clarification.</param>
public sealed record ThreadSummaryView(
    int Id,
    string Subject,
    string Audience,
    string Sensitivity,
    string Status,
    DateTimeOffset CreatedAt,
    PersonView CreatedBy,
    DateTimeOffset LastActivityAt,
    int Unread,
    IReadOnlyList<PersonView> Participants,
    uint Version,
    string Kind = nameof(ThreadKind.General));

/// <summary>Unread messages per audience, and in all visible threads.</summary>
public sealed record AudienceCountsView(int All, int InternalTeam, int Clinic, int Crew, int Approver);

/// <param name="SystemNotifications">How many System Notifications there are (B9): no unread count, they are read-only.</param>
/// <param name="ClinicalKeywords">The words the composer's clinical notice looks for (B3).</param>
public sealed record ThreadsView(IReadOnlyList<ThreadSummaryView> Items, AudienceCountsView Unread, int SystemNotifications, IReadOnlyList<string> ClinicalKeywords);

/// <param name="Id">The attachment's id: its file is read at <c>GET /api/messages/{messageId}/attachments/{id}/content</c> (authorized, audited).</param>
/// <param name="DocumentType">The document type's name.</param>
public sealed record MessageAttachmentView(int Id, string FileName, string ContentType, long SizeBytes, string DocumentType);

/// <param name="Author">Who said it: the user, or the contact it was recorded for.</param>
/// <param name="RecordedBy">For a recorded message: the user who recorded it (B1).</param>
/// <param name="Source"><c>Portal</c>, <c>Email</c>, <c>Phone</c>, <c>InPerson</c> or <c>System</c>.</param>
/// <param name="Body">The parsed text (B2); null once retracted.</param>
/// <param name="Attachments">Null once retracted.</param>
/// <param name="Delivery">For an outgoing update (B6): <c>Notified</c> (in the app, with the message) for approvers
/// and the team; for crew <c>Queued</c>, or <c>Sent</c> once something can reach them. Null otherwise.</param>
/// <param name="Editable">The viewer may edit it now (their own, within the window, on a request they may write on).</param>
/// <param name="Retractable">The viewer may retract it now: their own, on a request they may write on, or their answer to a clarification.</param>
public sealed record MessageView(
    int Id,
    PersonView Author,
    PersonView? RecordedBy,
    string Source,
    DateTimeOffset? ReceivedAt,
    DateTimeOffset PostedAt,
    DateTimeOffset? EditedAt,
    bool Retracted,
    MessageDocument? Body,
    IReadOnlyList<MessageAttachmentView>? Attachments,
    bool LooksClinical,
    string? Delivery,
    bool Mine,
    bool Editable,
    bool Retractable,
    uint Version);

/// <param name="HasOlder">More messages before the first one returned (load with <c>before</c>).</param>
public sealed record MessagesView(IReadOnlyList<MessageView> Items, bool HasOlder);

public sealed record NoteItemView(
    int Id,
    string Kind,
    MessageDocument Text,
    int? SourceMessageId,
    int? SourceThreadId,
    PersonView? Assignee,
    DateOnly? DueDate,
    bool Done,
    DateTimeOffset? DoneAt,
    PersonView CreatedBy,
    DateTimeOffset CreatedAt,
    uint Version);

public sealed record NoteItemCountsView(int KeyNote, int Action, int Decision);

public sealed record NoteItemsView(IReadOnlyList<NoteItemView> Items, NoteItemCountsView Counts);

/// <param name="Kind"><c>Mention</c>, <c>ApproverNotified</c> or <c>Broadcast</c>.</param>
public sealed record NotificationView(int Id, string Kind, int? ThreadId, int? MessageId, string? ThreadSubject, PersonView? By, DateTimeOffset CreatedAt, bool Read);

/// <summary>A thread as the read store returns it.</summary>
public sealed record ThreadRow(CommunicationThread Thread, DateTimeOffset LastActivityAt);

/// <summary>A participant with its display name (and detail for a contact).</summary>
public sealed record ParticipantRow(int ThreadId, ParticipantKind Kind, int? UserId, int? ContactId, string? Name, string? Detail);

/// <summary>A message's unread facts, for <see cref="CommunicationRules.Unread"/>.</summary>
public sealed record UnreadRow(int ThreadId, int MessageId, int ActorUserId, bool Retracted);

/// <summary>A message with what its view needs.</summary>
/// <param name="ContactName">For a recorded message: the contact's name and detail.</param>
/// <param name="Delivered">For an outgoing update: whether its outbox row was processed. Only the crew's waits for that.</param>
public sealed record MessageRow(
    CommunicationMessage Message,
    string? ContactName,
    string? ContactDetail,
    IReadOnlyList<MessageAttachmentView> Attachments,
    bool? Delivered);

public sealed record NotificationRow(InAppNotification Notification, int? ActorUserId);

/// <summary>The communication reads (Infrastructure, Module 7). Client-scoped by the query filter; ids are of one request.</summary>
public interface ICommunicationReadStore
{
    Task<IReadOnlyList<ThreadRow>> ThreadsAsync(int requestId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ParticipantRow>> ParticipantsAsync(IReadOnlyCollection<int> threadIds, CancellationToken cancellationToken);

    /// <summary>Every message's unread facts in the threads, newer than the user's last read message in each.</summary>
    Task<IReadOnlyList<UnreadRow>> UnreadRowsAsync(IReadOnlyCollection<int> threadIds, int userId, CancellationToken cancellationToken);

    /// <summary>
    /// A page of a thread's messages, oldest first in the page: the newest <paramref name="pageSize"/> before
    /// <paramref name="before"/>, or every message after <paramref name="after"/> (the poll, B7), up to the page size.
    /// </summary>
    Task<(IReadOnlyList<MessageRow> Rows, bool HasOlder)> MessagesAsync(int threadId, int? before, int? after, int pageSize, CancellationToken cancellationToken);

    /// <summary>The request's note items, with the thread of their source message.</summary>
    Task<IReadOnlyList<(CommunicationNoteItem Item, int? SourceThreadId)>> NoteItemsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The user's notifications about the request, newest first, with who caused them.</summary>
    Task<IReadOnlyList<NotificationRow>> NotificationsAsync(int requestId, int userId, CancellationToken cancellationToken);

    /// <summary>B9: the request's journal rows of the Request, Approval, Scheduling, Examination and Documents categories, newest first.</summary>
    Task<IReadOnlyList<MedicalRequestEvent>> SystemEventsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Active users of the client whose name contains <paramref name="search"/> (any case; every user when empty), by
    /// name, at most <paramref name="limit"/>: the candidates the <c>@</c> picker checks against B5.
    /// </summary>
    Task<IReadOnlyList<int>> ActiveUserIdsAsync(string? search, int limit, CancellationToken cancellationToken);

    /// <summary>
    /// The people outside the company a thread of the request can include, or a message be recorded from (B1): the active
    /// contacts of the request's clinic, by name, then the request's crew member. Names and titles only.
    /// </summary>
    Task<IReadOnlyList<PersonView>> ContactsAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>A read's answer: the value, or a refusal (404 and an <c>access.denied</c> entry with the missing permission), or null for 404.</summary>
public sealed record CommunicationRead<T>(T? Value, string? MissingPermission)
    where T : class;

public interface ICommunicationQueries
{
    Task<CommunicationRead<ThreadsView>?> ThreadsAsync(int requestId, string? audience, CancellationToken cancellationToken);

    Task<CommunicationRead<MessagesView>?> MessagesAsync(int threadId, int? before, int? after, int? pageSize, CancellationToken cancellationToken);

    Task<CommunicationRead<NoteItemsView>?> NoteItemsAsync(int requestId, string? kind, CancellationToken cancellationToken);

    Task<CommunicationRead<IReadOnlyList<NotificationView>>?> NotificationsAsync(int requestId, CancellationToken cancellationToken);

    Task<CommunicationRead<IReadOnlyList<AuditEventView>>?> SystemNotificationsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// The <c>@</c> picker (B5): users who may be mentioned on the thread (or, without one, in a new thread of
    /// <paramref name="sensitivity"/>), names and roles only. Needs PostMessage.
    /// </summary>
    Task<CommunicationRead<IReadOnlyList<PersonView>>?> MentionableUsersAsync(
        int requestId, int? threadId, string? sensitivity, string? search, CancellationToken cancellationToken);

    /// <summary>
    /// The clinic contacts and crew member a Clinic or Crew thread can include, or a message be recorded from (B1).
    /// Needs PostMessage or RecordExternalMessage.
    /// </summary>
    Task<CommunicationRead<IReadOnlyList<PersonView>>?> ContactsAsync(int requestId, CancellationToken cancellationToken);
}

public sealed class CommunicationQueryService(
    CommunicationAccess access,
    ICommunicationReadStore store,
    ICommunicationStore commands,
    IRequestAuditStore audit,
    TimeProvider clock) : ICommunicationQueries
{
    public const int DefaultPageSize = 30;
    public const int MaxPageSize = 100;

    /// <summary>The <c>@</c> picker's answer size, and how many name matches it checks to find them.</summary>
    public const int MentionableLimit = 20;
    public const int MentionableCandidates = 200;

    /// <summary>The longest search the picker accepts; a longer one is cut.</summary>
    public const int MentionSearchMaxLength = 100;

    /// <summary>The journal categories System Notifications are built from (B9).</summary>
    public static readonly IReadOnlySet<RequestEventCategory> SystemCategories = new HashSet<RequestEventCategory>
    {
        RequestEventCategory.Request,
        RequestEventCategory.Approval,
        RequestEventCategory.Scheduling,
        RequestEventCategory.Examination,
        RequestEventCategory.Documents,
    };

    public async Task<CommunicationRead<ThreadsView>?> ThreadsAsync(int requestId, string? audience, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, permission: null, cancellationToken);
        if (missing is not null)
        {
            return new CommunicationRead<ThreadsView>(null, missing);
        }

        if (context is null)
        {
            return null;
        }

        ThreadAudience? filter = null;
        if (!string.IsNullOrEmpty(audience))
        {
            if (!Enum.GetNames<ThreadAudience>().Contains(audience, StringComparer.Ordinal))
            {
                return null;
            }

            filter = Enum.Parse<ThreadAudience>(audience);
        }

        var visible = (await store.ThreadsAsync(requestId, cancellationToken))
            .Where(row => CommunicationRules.CanSee(row.Thread.Sensitivity, context.CanViewClinical))
            .ToList();
        var ids = visible.Select(row => row.Thread.Id).ToList();
        var unreadRows = await store.UnreadRowsAsync(ids, context.UserId, cancellationToken);
        var unread = ids.ToDictionary(
            id => id,
            id => CommunicationRules.Unread(unreadRows.Where(r => r.ThreadId == id).Select(r => (r.MessageId, r.ActorUserId, r.Retracted)), null, context.UserId));
        int Count(ThreadAudience a) => visible.Where(row => row.Thread.Audience == a).Sum(row => unread[row.Thread.Id]);

        var participants = (await store.ParticipantsAsync(ids, cancellationToken)).ToLookup(p => p.ThreadId);
        var creators = visible.Where(r => r.Thread.CreatedBy is not null).Select(r => r.Thread.CreatedBy!.Value).Distinct().ToList();
        var people = await PeopleAsync(creators, cancellationToken);
        var items = visible
            .Where(row => filter is null || row.Thread.Audience == filter)
            .OrderByDescending(row => row.LastActivityAt)
            .ThenByDescending(row => row.Thread.Id)
            .Select(row => new ThreadSummaryView(
                row.Thread.Id,
                row.Thread.Subject,
                row.Thread.Audience.ToString(),
                row.Thread.Sensitivity.ToString(),
                row.Thread.Status.ToString(),
                row.Thread.CreatedAt,
                Person(row.Thread.CreatedBy, people),
                row.LastActivityAt,
                unread[row.Thread.Id],
                participants[row.Thread.Id].Select(Participant).ToList(),
                row.Thread.Version,
                row.Thread.Kind.ToString()))
            .ToList();

        var system = (await store.SystemEventsAsync(requestId, cancellationToken)).Count(e => SystemCategories.Contains(e.Category));
        return new CommunicationRead<ThreadsView>(
            new ThreadsView(
                items,
                new AudienceCountsView(
                    unread.Values.Sum(),
                    Count(ThreadAudience.InternalTeam),
                    Count(ThreadAudience.Clinic),
                    Count(ThreadAudience.Crew),
                    Count(ThreadAudience.Approver)),
                system,
                ClinicalKeywords.All),
            null);
    }

    public async Task<CommunicationRead<MessagesView>?> MessagesAsync(int threadId, int? before, int? after, int? pageSize, CancellationToken cancellationToken)
    {
        CommunicationThread? thread;
        await using (var session = await commands.BeginAsync(cancellationToken))
        {
            thread = await session.ThreadAsync(threadId, cancellationToken);
        }

        if (thread is null)
        {
            return null;
        }

        var (missing, context) = await access.OpenAsync(thread.MedicalRequestId, permission: null, cancellationToken);
        if (missing is not null)
        {
            return new CommunicationRead<MessagesView>(null, missing);
        }

        if (context is null || !CommunicationRules.CanSee(thread.Sensitivity, context.CanViewClinical))
        {
            return null;
        }

        var size = Math.Clamp(pageSize ?? DefaultPageSize, 1, MaxPageSize);
        var (rows, hasOlder) = await store.MessagesAsync(threadId, before, after, size, cancellationToken);
        var userIds = rows.Select(r => r.Message.ActorUserId).Distinct().ToList();
        var people = await PeopleAsync(userIds, cancellationToken);

        // Only eligible mentions were stored (B5); the rest of the @[…] stay plain text.
        var mentionable = rows.SelectMany(r => MessageText.MentionedUserIds(r.Message.Body)).Distinct().ToList();
        var eligible = new HashSet<int>();
        if (mentionable.Count > 0)
        {
            await using var session = await commands.BeginAsync(cancellationToken);
            eligible = CommunicationRules.Eligible(await session.MentionCandidatesAsync(thread.MedicalRequestId, mentionable, cancellationToken), thread.Sensitivity).ToHashSet();
        }

        var now = clock.GetUtcNow();
        var writes = !context.Request.ReadOnly && access.Has(Permissions.MedicalRequestsPostMessage);
        var items = rows
            .Select(row => Message(row, thread.Audience, people, eligible, context.UserId, now, writes, writes || access.MayRetractAsAnswer(thread, row.Message)))
            .ToList();
        return new CommunicationRead<MessagesView>(new MessagesView(items, hasOlder), null);
    }

    public async Task<CommunicationRead<NoteItemsView>?> NoteItemsAsync(int requestId, string? kind, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, permission: null, cancellationToken);
        if (missing is not null)
        {
            return new CommunicationRead<NoteItemsView>(null, missing);
        }

        if (context is null)
        {
            return null;
        }

        NoteItemKind? filter = null;
        if (!string.IsNullOrEmpty(kind))
        {
            if (!Enum.GetNames<NoteItemKind>().Contains(kind, StringComparer.Ordinal))
            {
                return null;
            }

            filter = Enum.Parse<NoteItemKind>(kind);
        }

        var visible = (await store.NoteItemsAsync(requestId, cancellationToken))
            .Where(row => CommunicationRules.CanSee(row.Item.Sensitivity, context.CanViewClinical))
            .ToList();
        var userIds = visible
            .SelectMany(row => new[] { row.Item.CreatedBy, row.Item.AssigneeUserId })
            .Where(id => id is not null)
            .Select(id => id!.Value)
            .Distinct()
            .ToList();
        var people = await PeopleAsync(userIds, cancellationToken);
        var items = visible
            .Where(row => filter is null || row.Item.Kind == filter)
            .OrderByDescending(row => row.Item.CreatedAt)
            .ThenByDescending(row => row.Item.Id)
            .Select(row => new NoteItemView(
                row.Item.Id,
                row.Item.Kind.ToString(),
                MessageText.Parse(row.Item.Text, new HashSet<int>()),
                row.Item.SourceMessageId,
                row.SourceThreadId,
                row.Item.AssigneeUserId is { } assignee ? Person(assignee, people) : null,
                row.Item.DueDate,
                row.Item.IsDone,
                row.Item.DoneAt,
                Person(row.Item.CreatedBy, people),
                row.Item.CreatedAt,
                row.Item.Version))
            .ToList();
        int Count(NoteItemKind k) => visible.Count(row => row.Item.Kind == k);
        return new CommunicationRead<NoteItemsView>(
            new NoteItemsView(items, new NoteItemCountsView(Count(NoteItemKind.KeyNote), Count(NoteItemKind.Action), Count(NoteItemKind.Decision))),
            null);
    }

    public async Task<CommunicationRead<IReadOnlyList<NotificationView>>?> NotificationsAsync(int requestId, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, permission: null, cancellationToken);
        if (missing is not null)
        {
            return new CommunicationRead<IReadOnlyList<NotificationView>>(null, missing);
        }

        if (context is null)
        {
            return null;
        }

        // Notifications point at threads: only those the viewer may still see (a thread may have become Clinical since).
        var threads = (await store.ThreadsAsync(requestId, cancellationToken))
            .Where(row => CommunicationRules.CanSee(row.Thread.Sensitivity, context.CanViewClinical))
            .ToDictionary(row => row.Thread.Id, row => row.Thread);
        var rows = (await store.NotificationsAsync(requestId, context.UserId, cancellationToken))
            .Where(row => row.Notification.ThreadId is not { } threadId || threads.ContainsKey(threadId))
            .ToList();
        var people = await PeopleAsync(rows.Where(r => r.ActorUserId is not null).Select(r => r.ActorUserId!.Value).Distinct().ToList(), cancellationToken);
        IReadOnlyList<NotificationView> items = rows
            .Select(row => new NotificationView(
                row.Notification.Id,
                row.Notification.Kind.ToString(),
                row.Notification.ThreadId,
                row.Notification.MessageId,
                row.Notification.ThreadId is { } id ? threads[id].Subject : null,
                row.ActorUserId is { } actor ? Person(actor, people) : null,
                row.Notification.CreatedAt,
                row.Notification.ReadAt is not null))
            .ToList();
        return new CommunicationRead<IReadOnlyList<NotificationView>>(items, null);
    }

    public async Task<CommunicationRead<IReadOnlyList<AuditEventView>>?> SystemNotificationsAsync(int requestId, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, permission: null, cancellationToken);
        if (missing is not null)
        {
            return new CommunicationRead<IReadOnlyList<AuditEventView>>(null, missing);
        }

        if (context is null)
        {
            return null;
        }

        // B9: the same renderer as the Audit Trail, so Clinical rows get their generic text here too.
        var viewer = RequestAuditTrailService.ViewerOf(context.Viewer);
        var rows = (await store.SystemEventsAsync(requestId, cancellationToken))
            .Where(row => SystemCategories.Contains(row.Category) && RequestEventRenderer.IsVisible(row.Category, row.Sensitivity, viewer))
            .ToList();
        var lookups = await audit.LookupsAsync(rows, cancellationToken);
        var userIds = rows.Where(r => r.ActorUserId is not null).Select(r => r.ActorUserId!.Value).Distinct().ToList();
        var names = await audit.UserNamesAsync(userIds, cancellationToken);
        IReadOnlyList<AuditEventView> items = rows
            .Select(row =>
            {
                var rendered = RequestEventRenderer.Render(row.ActionCode, row.Sensitivity, row.Parameters, viewer, lookups);
                return new AuditEventView(
                    row.Id,
                    row.OccurredAt,
                    row.Category.ToString(),
                    row.ActionCode,
                    rendered.LabelKey,
                    rendered.DetailKey,
                    rendered.Params,
                    row.ActorUserId is { } id
                        ? new PerformerView("User", names.GetValueOrDefault(id), RequestAuditTrailService.SplitRoles(row.ActorRoles))
                        : PerformerView.System,
                    row.Channel.ToString(),
                    OnBehalfOf: null,
                    row.Backfilled);
            })
            .ToList();
        return new CommunicationRead<IReadOnlyList<AuditEventView>>(items, null);
    }

    public async Task<CommunicationRead<IReadOnlyList<PersonView>>?> MentionableUsersAsync(
        int requestId, int? threadId, string? sensitivity, string? search, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, Permissions.MedicalRequestsPostMessage, cancellationToken);
        if (missing is not null)
        {
            return new CommunicationRead<IReadOnlyList<PersonView>>(null, missing);
        }

        if (context is null)
        {
            return null;
        }

        ThreadSensitivity level;
        await using (var session = await commands.BeginAsync(cancellationToken))
        {
            if (threadId is { } id)
            {
                // The thread decides the rule; one the viewer can't see (or of another request) is not found.
                if (await session.ThreadAsync(id, cancellationToken) is not { } thread || thread.MedicalRequestId != requestId
                    || !CommunicationRules.CanSee(thread.Sensitivity, context.CanViewClinical))
                {
                    return null;
                }

                level = thread.Sensitivity;
            }
            else if (string.IsNullOrEmpty(sensitivity) || sensitivity == nameof(ThreadSensitivity.Standard))
            {
                level = ThreadSensitivity.Standard;
            }
            else if (sensitivity == nameof(ThreadSensitivity.Clinical) && context.CanViewClinical)
            {
                level = ThreadSensitivity.Clinical;
            }
            else
            {
                return null;
            }

            var text = search?.Trim();
            if (text?.Length > MentionSearchMaxLength)
            {
                text = text[..MentionSearchMaxLength];
            }

            var candidates = (await store.ActiveUserIdsAsync(text, MentionableCandidates, cancellationToken)).Where(u => u != context.UserId).ToList();
            var eligible = CommunicationRules.Eligible(await session.MentionCandidatesAsync(requestId, candidates, cancellationToken), level);
            var chosen = candidates.Where(eligible.Contains).Take(MentionableLimit).ToList();
            var people = await PeopleAsync(chosen, cancellationToken);
            IReadOnlyList<PersonView> items = chosen.Select(u => people[u]).ToList();
            return new CommunicationRead<IReadOnlyList<PersonView>>(items, null);
        }
    }

    public async Task<CommunicationRead<IReadOnlyList<PersonView>>?> ContactsAsync(int requestId, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, permission: null, cancellationToken);
        if (missing is not null)
        {
            return new CommunicationRead<IReadOnlyList<PersonView>>(null, missing);
        }

        if (context is null)
        {
            return null;
        }

        // Either permission that names a contact: a thread with them (PostMessage) or a message from them (Record).
        if (context.Request.ReadOnly
            || (!access.Has(Permissions.MedicalRequestsPostMessage) && !access.Has(Permissions.MedicalRequestsRecordExternalMessage)))
        {
            return new CommunicationRead<IReadOnlyList<PersonView>>(null, Permissions.MedicalRequestsPostMessage);
        }

        return new CommunicationRead<IReadOnlyList<PersonView>>(await store.ContactsAsync(requestId, cancellationToken), null);
    }

    /// <summary>A message for the viewer: a retracted one keeps its author and times, never its body or files (B4).</summary>
    public static MessageView Message(
        MessageRow row, ThreadAudience audience, IReadOnlyDictionary<int, PersonView> people, IReadOnlySet<int> eligibleMentions, int viewerUserId, DateTimeOffset now,
        bool mayEdit, bool mayRetract)
    {
        var message = row.Message;
        var actor = Person(message.ActorUserId, people);
        var author = message.OnBehalfOfKind is { } kind
            ? new PersonView(kind.ToString(), row.ContactName, row.ContactDetail, ContactId: message.OnBehalfOfId)
            : actor;
        return new MessageView(
            message.Id,
            author,
            message.IsRecorded ? actor : null,
            message.Source.ToString(),
            message.ReceivedAt,
            message.PostedAt,
            message.EditedAt,
            message.IsRetracted,
            message.IsRetracted ? null : MessageText.Parse(message.Body, eligibleMentions),
            message.IsRetracted ? null : row.Attachments,
            message.LooksClinical && !message.IsRetracted,
            row.Delivered is { } delivered ? (audience != ThreadAudience.Crew ? "Notified" : delivered ? "Sent" : "Queued") : null,
            message.ActorUserId == viewerUserId,
            mayEdit && message.CanEdit(viewerUserId, now),
            mayRetract && message.CanRetract(viewerUserId),
            message.Version);
    }

    private async Task<IReadOnlyDictionary<int, PersonView>> PeopleAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<int, PersonView>();
        }

        var names = await audit.UserNamesAsync(userIds, cancellationToken);
        var roles = await audit.UserRolesAsync(userIds, cancellationToken);
        return userIds.ToDictionary(
            id => id,
            id => new PersonView("User", names.GetValueOrDefault(id), roles.GetValueOrDefault(id) is { Count: > 0 } r ? string.Join(", ", r) : null, id));
    }

    private static PersonView Person(int? userId, IReadOnlyDictionary<int, PersonView> people) =>
        userId is { } id ? people.GetValueOrDefault(id) ?? new PersonView("User", null, null, id) : new PersonView("System", null, null);

    private static PersonView Participant(ParticipantRow row) =>
        new(row.Kind.ToString(), row.Name, row.Detail, row.UserId, row.ContactId);
}
