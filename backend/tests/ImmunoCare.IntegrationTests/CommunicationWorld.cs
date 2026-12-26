using System.Reflection;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The Notes &amp; Communication tab's data in memory, behind the real services (Module 8). It behaves as the stores do
/// where the API's answers depend on it: one client per session, a command's changes kept only when it commits, and a
/// row's version changing whenever a commit changes the row (as PostgreSQL's xmin does). The stores themselves are
/// tested against PostgreSQL (DatabaseTests, CommunicationTests).
/// </summary>
public sealed class CommunicationWorld
{
    public const int Client = 1;
    public const int OtherClient = 2;

    public const int Requester = 7;
    public const int Approver = 8;
    public const int Colleague = 9;
    public const int Doctor = 10;
    public const int NoCommunication = 11;
    public const int Inactive = 12;
    public const int OtherClientUser = 20;

    public const int OpenRequest = 6001;
    public const int ClosedRequest = 6002;
    public const int DraftRequest = 6003;
    public const int OtherClientRequest = 6101;

    public const int CrewId = 458;
    public const int ClinicContactId = 31;
    public const int OtherClinicContactId = 32;

    public const int StandardType = 6;
    public const int ClinicalType = 9;

    /// <summary>A Clinic thread on the closed request, started while it was open (B8's rules apply to it now).</summary>
    public const int ClosedClinicThread = 900;

    public static readonly DateTimeOffset Start = new(2026, 12, 23, 2, 0, 0, TimeSpan.Zero);

    private static readonly MethodInfo Clone = typeof(object).GetMethod("MemberwiseClone", BindingFlags.Instance | BindingFlags.NonPublic)!;

    public readonly object Gate = new();
    public readonly List<object> Rows = [];
    public readonly List<MedicalRequestEvent> Events = [];
    public readonly List<MedicalRequestAttachment> Files = [];
    private int nextId = 1000;
    private uint nextVersion = 100;

    public sealed record Person(int Id, int ClientId, string Name, string Role, bool Active, string[] Permissions);

    public readonly Dictionary<int, Person> People = new[]
    {
        new Person(Requester, Client, "Ana Reyes", "Requester", true, [Perm.View, Perm.Create, Perm.Communication]),
        new Person(Approver, Client, "Ben Cruz", "Medical Officer", true, [Perm.View, Perm.Approve, Perm.Communication]),
        new Person(Colleague, Client, "Carla Diaz", "Coordinator", true, [Perm.View, Perm.Approve, Perm.Communication]),
        new Person(Doctor, Client, "Dr. Lim", "Medical Officer", true, [Perm.View, Perm.Approve, Perm.Communication, Perm.Clinical]),
        new Person(NoCommunication, Client, "Dan Uy", "Approver", true, [Perm.View, Perm.Approve]),
        new Person(Inactive, Client, "Eve Ong", "Coordinator", false, [Perm.View, Perm.Approve, Perm.Communication]),
        new Person(OtherClientUser, OtherClient, "Zed Other", "Administrator", true, [Perm.View, Perm.Approve, Perm.Communication, Perm.Clinical]),
    }.ToDictionary(p => p.Id);

    public sealed record RequestFacts(int Id, int ClientId, MedicalRequestStage Stage, int CreatedBy);

    public readonly Dictionary<int, RequestFacts> Requests = new[]
    {
        new RequestFacts(OpenRequest, Client, MedicalRequestStage.Approved, Requester),
        new RequestFacts(ClosedRequest, Client, MedicalRequestStage.Completed, Requester),
        new RequestFacts(DraftRequest, Client, MedicalRequestStage.Draft, Requester),
        new RequestFacts(OtherClientRequest, OtherClient, MedicalRequestStage.Approved, OtherClientUser),
    }.ToDictionary(r => r.Id);

    public static readonly Dictionary<int, (string Name, DocumentSensitivity Sensitivity)> DocumentTypes = new()
    {
        [StandardType] = ("Clinic confirmation", DocumentSensitivity.Standard),
        [ClinicalType] = ("Laboratory report", DocumentSensitivity.Clinical),
    };

    public CommunicationWorld()
    {
        Rows.Add(new CommunicationThread
        {
            Id = ClosedClinicThread, ClientId = Client, MedicalRequestId = ClosedRequest, Subject = "Clinic follow-up", Audience = ThreadAudience.Clinic,
            Sensitivity = ThreadSensitivity.Standard, Status = ThreadStatus.Open, CreatedAt = Start.AddDays(-3), CreatedBy = Requester, Version = 1,
        });
        Rows.Add(CommunicationParticipant.ForUser(Client, ClosedClinicThread, Requester));
        Rows.Add(new CommunicationMessage
        {
            Id = 901, ClientId = Client, ThreadId = ClosedClinicThread, Body = "Please confirm the appointment.", ActorUserId = Requester,
            Source = MessageSource.Portal, PostedAt = Start.AddDays(-3), CreatedAt = Start.AddDays(-3), CreatedBy = Requester, Version = 1,
        });

        // The request's own history, for System Notifications (B9).
        Events.Add(Event(OpenRequest, RequestEventCodes.RequestSubmitted, Requester, Start.AddDays(-5), RequestEventDraft.Of(OpenRequest, RequestEventCodes.RequestSubmitted, (EventParams.Number, "IMC-REQ-2026-006001"))));
        Events.Add(Event(OpenRequest, RequestEventCodes.ApprovalApproved, Approver, Start.AddDays(-4), RequestEventDraft.Of(OpenRequest, RequestEventCodes.ApprovalApproved)));
    }

    public IEnumerable<T> All<T>(int? clientId)
        where T : class
    {
        lock (Gate)
        {
            return Rows.OfType<T>().Where(r => r is IClientOwned owned && owned.ClientId == clientId).ToList();
        }
    }

    public IReadOnlyList<OutboxMessage> Outbox => OutboxOf(Client);

    /// <summary>The outbox has no client filter (it isn't <see cref="IClientOwned"/>): rows are matched on ClientId.</summary>
    public IReadOnlyList<OutboxMessage> OutboxOf(int? clientId)
    {
        lock (Gate)
        {
            return Rows.OfType<OutboxMessage>().Where(o => o.ClientId == clientId).ToList();
        }
    }

    public string Name(int userId) => People.TryGetValue(userId, out var person) ? person.Name : $"User {userId}";

    /// <summary>A journal row as the real journal writes it: the catalog's category, the draft's parameters, no text.</summary>
    public MedicalRequestEvent Event(int requestId, string code, int? actor, DateTimeOffset at, RequestEventDraft draft)
    {
        var definition = RequestEventCatalog.Get(code);
        var sensitivity = draft.Sensitivity ?? definition.Sensitivity;
        var parameters = draft.ParametersJson();
        lock (Gate)
        {
            return new MedicalRequestEvent
            {
                Id = Events.Count + 1, ClientId = Requests[requestId].ClientId, MedicalRequestId = requestId, ChainSeq = Events.Count + 1, OccurredAt = at,
                ActionCode = code, Category = definition.Category, Sensitivity = sensitivity, Parameters = parameters,
                SearchText = RequestEventRenderer.SearchText(code, sensitivity, parameters, EventLookups.Empty),
                ActorUserId = actor, ActorRoles = actor is { } id && People.TryGetValue(id, out var p) ? p.Role : null, Channel = EventChannel.WebPortal,
                OnBehalfOfKind = draft.OnBehalfOfKind, OnBehalfOfId = draft.OnBehalfOfId, Source = draft.Source,
                PrevHash = new byte[32], Hash = new byte[32],
            };
        }
    }

    public int NextId()
    {
        lock (Gate)
        {
            return ++nextId;
        }
    }

    public uint NextVersion()
    {
        lock (Gate)
        {
            return ++nextVersion;
        }
    }

    internal static object Copy(object row) => Clone.Invoke(row, null)!;

    internal static IEnumerable<PropertyInfo> Settable(Type type) =>
        type.GetProperties(BindingFlags.Instance | BindingFlags.Public).Where(p => p.CanRead && p.SetMethod is { IsPublic: true } && p.GetIndexParameters().Length == 0);

    public static class Perm
    {
        public const string View = Application.Authorization.Permissions.MedicalRequestsView;
        public const string Create = Application.Authorization.Permissions.MedicalRequestsCreate;
        public const string Approve = Application.Authorization.Permissions.MedicalRequestsApprove;
        public const string Communication = Application.Authorization.Permissions.MedicalRequestsViewCommunication;
        public const string Clinical = Application.Authorization.Permissions.MedicalRequestsViewClinicalDocuments;
    }
}

/// <summary>The requests, opened as decision 8 says: the creator, or anyone who can approve once it is submitted.</summary>
internal sealed class WorldRequests(CommunicationWorld world, ICurrentClient currentClient) : IRequestDetailStore
{
    public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        Task.FromResult(
            world.Requests.TryGetValue(requestId, out var request) && request.ClientId == currentClient.ClientId
            && (request.CreatedBy == viewer.UserId || (viewer.CanApprove && request.Stage != MedicalRequestStage.Draft))
                ? Data(request)
                : null);

    public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RequestDocumentData>>([]);

    public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
        Task.FromResult<IncludedDocumentFile?>(null);

    public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ScheduledProcedureView>>([]);

    public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, string>>(userIds.ToDictionary(id => id, world.Name));

    public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ApproverRole>>([]);

    public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);

    public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult(new RequestDetailsExtras("Demo Maritime Services", null, null, null, []));

    private static RequestDetailData Data(CommunicationWorld.RequestFacts request)
    {
        var draft = request.Stage == MedicalRequestStage.Draft;
        var submitted = CommunicationWorld.Start.AddDays(-5);
        return new RequestDetailData(
            request.Id, request.Stage, $"MR-2026-{request.Id:D6}", draft ? null : $"IMC-REQ-2026-{request.Id:D6}",
            request.CreatedBy, draft ? null : request.CreatedBy,
            new CrewSummaryData(CommunicationWorld.CrewId, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
            new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), 5, [new NamedReference(1, "PEME")],
            null, "HR – Manning & Deployment", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Standard, CoverageType.CompanyCovered, null,
            draft ? null : submitted, new DateOnly(2027, 2, 26), null, "HealthFirst Medical Center", 5,
            request.Stage == MedicalRequestStage.Completed ? CommunicationWorld.Start.AddDays(-1) : null, null,
            draft ? [] : [new StatusChangeView(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, submitted, request.CreatedBy, null)]);
    }
}

internal sealed class WorldCommunicationStore(CommunicationWorld world, ICurrentClient currentClient, ICurrentUser currentUser, TimeProvider clock) : ICommunicationStore
{
    public Task<ICommunicationSession> BeginAsync(CancellationToken cancellationToken) =>
        Task.FromResult<ICommunicationSession>(new WorldSession(world, currentClient.ClientId, currentUser.UserId, clock));
}

/// <summary>One unit of work: rows it loads are copies, written back (with a new version) only when it commits.</summary>
internal sealed class WorldSession(CommunicationWorld world, int? clientId, int? userId, TimeProvider clock) : ICommunicationSession
{
    private readonly List<(object Original, object Copy)> loaded = [];
    private readonly List<object> added = [];
    private bool committed;

    public Task<CommunicationThread?> ThreadAsync(int threadId, CancellationToken cancellationToken) => Load<CommunicationThread>(t => t.Id == threadId);

    public Task<CommunicationThread?> ThreadForAsync(int requestId, ThreadAudience audience, bool canViewClinical, CancellationToken cancellationToken) =>
        Load<CommunicationThread>(t => t.MedicalRequestId == requestId && t.Audience == audience && t.Status == ThreadStatus.Open
                                       && CommunicationRules.CanSee(t.Sensitivity, canViewClinical));

    public Task<CommunicationMessage?> MessageAsync(int messageId, CancellationToken cancellationToken) => Load<CommunicationMessage>(m => m.Id == messageId);

    public Task<CommunicationNoteItem?> NoteItemAsync(int itemId, CancellationToken cancellationToken) => Load<CommunicationNoteItem>(i => i.Id == itemId);

    public Task<CommunicationRead?> ReadAsync(int threadId, int userId, CancellationToken cancellationToken) =>
        Load<CommunicationRead>(r => r.ThreadId == threadId && r.UserId == userId);

    public Task<CommunicationThread?> ThreadByKeyAsync(Guid key, CancellationToken cancellationToken) => Load<CommunicationThread>(t => t.IdempotencyKey == key);

    public Task<CommunicationMessage?> MessageByKeyAsync(Guid key, CancellationToken cancellationToken) => Load<CommunicationMessage>(m => m.IdempotencyKey == key);

    public Task<CommunicationNoteItem?> NoteItemByKeyAsync(Guid key, CancellationToken cancellationToken) => Load<CommunicationNoteItem>(i => i.IdempotencyKey == key);

    public Task<InAppNotification?> NotificationAsync(int notificationId, int userId, CancellationToken cancellationToken) =>
        Load<InAppNotification>(n => n.Id == notificationId && n.UserId == userId);

    public Task<IReadOnlyList<MentionCandidate>> MentionCandidatesAsync(int requestId, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        var request = world.Requests[requestId];
        return Task.FromResult<IReadOnlyList<MentionCandidate>>(userIds
            .Where(id => world.People.TryGetValue(id, out var p) && p.ClientId == clientId)
            .Select(id =>
            {
                var p = world.People[id];
                var has = p.Permissions.ToHashSet();
                var opens = has.Contains(CommunicationWorld.Perm.View)
                            && (request.CreatedBy == id || (has.Contains(CommunicationWorld.Perm.Approve) && request.Stage != MedicalRequestStage.Draft));
                return new MentionCandidate(id, p.Active, opens, has.Contains(CommunicationWorld.Perm.Communication), has.Contains(CommunicationWorld.Perm.Clinical));
            })
            .ToList());
    }

    public Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<int>>(world.People.Values
            .Where(p => p.ClientId == clientId && p.Active && p.Permissions.Contains(CommunicationWorld.Perm.Approve) && p.Permissions.Contains(CommunicationWorld.Perm.View))
            .Select(p => p.Id)
            .Order()
            .ToList());

    public Task<IReadOnlyList<int>> ParticipantUserIdsAsync(int threadId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<int>>(world.All<CommunicationParticipant>(clientId).Where(p => p.ThreadId == threadId && p.UserId is not null).Select(p => p.UserId!.Value).ToList());

    public Task<bool> ContactAllowedAsync(int requestId, ExternalContactKind kind, int contactId, CancellationToken cancellationToken) =>
        Task.FromResult(world.Requests[requestId].ClientId == CommunicationWorld.Client
                        && (kind, contactId) is (ExternalContactKind.ClinicContact, CommunicationWorld.ClinicContactId) or (ExternalContactKind.CrewMember, CommunicationWorld.CrewId));

    public Task<IReadOnlyList<int>> UsableAttachmentIdsAsync(
        int requestId, int uploadedBy, bool allowClinical, IReadOnlyCollection<int> attachmentIds, CancellationToken cancellationToken)
    {
        lock (world.Gate)
        {
            var linked = world.All<CommunicationMessageAttachment>(clientId).Select(l => l.AttachmentId).ToHashSet();
            return Task.FromResult<IReadOnlyList<int>>(world.Files
                .Where(f => attachmentIds.Contains(f.Id) && f.ClientId == clientId && f.MedicalRequestId == requestId && f.Stage == DocumentStage.Communication
                            && f.DeletedAt == null && f.CreatedBy == uploadedBy && !linked.Contains(f.Id)
                            && (allowClinical || CommunicationWorld.DocumentTypes[f.DocumentTypeId].Sensitivity == DocumentSensitivity.Standard))
                .Select(f => f.Id)
                .ToList());
        }
    }

    public Task<bool> ReadJournalledSinceAsync(int requestId, int threadId, int userId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        lock (world.Gate)
        {
            return Task.FromResult(world.Events.Any(e => e.ClientId == clientId && e.MedicalRequestId == requestId && e.ActorUserId == userId
                                                         && e.ActionCode == RequestEventCodes.ThreadRead && e.OccurredAt >= since
                                                         && e.Parameters.Contains($"\"threadId\":{threadId}", StringComparison.Ordinal)));
        }
    }

    public void Add(object entity)
    {
        lock (world.Gate)
        {
            added.Add(entity);
            world.Rows.Add(entity);
        }
    }

    public Task SaveAsync(CancellationToken cancellationToken)
    {
        foreach (var entity in added.OfType<AuditableEntity>().Where(e => e.Id == 0))
        {
            entity.Id = world.NextId();
            entity.CreatedAt = clock.GetUtcNow();
            entity.CreatedBy ??= userId;
        }

        return Task.CompletedTask;
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await SaveAsync(cancellationToken);
        lock (world.Gate)
        {
            foreach (var (original, copy) in loaded)
            {
                var properties = CommunicationWorld.Settable(original.GetType()).Where(p => p.Name != "Version").ToList();
                if (properties.All(p => Equals(p.GetValue(original), p.GetValue(copy))))
                {
                    continue;
                }

                foreach (var property in properties)
                {
                    property.SetValue(original, property.GetValue(copy));
                }

                SetVersion(original, copy);
            }

            foreach (var entity in added)
            {
                SetVersion(entity);
            }
        }

        committed = true;
    }

    public ValueTask DisposeAsync()
    {
        if (!committed)
        {
            lock (world.Gate)
            {
                foreach (var entity in added)
                {
                    world.Rows.Remove(entity);
                }
            }
        }

        return ValueTask.CompletedTask;
    }

    private void SetVersion(params object[] rows)
    {
        var version = world.NextVersion();
        foreach (var row in rows)
        {
            row.GetType().GetProperty("Version")?.SetValue(row, version);
        }
    }

    private Task<T?> Load<T>(Func<T, bool> match)
        where T : class
    {
        lock (world.Gate)
        {
            var row = world.Rows.OfType<T>().Where(r => r is IClientOwned owned && owned.ClientId == clientId).LastOrDefault(match);
            if (row is null || added.Contains(row))
            {
                return Task.FromResult(row);
            }

            foreach (var (original, copy) in loaded)
            {
                if (ReferenceEquals(original, row))
                {
                    return Task.FromResult((T?)copy);
                }
            }

            var fresh = (T)CommunicationWorld.Copy(row);
            loaded.Add((row, fresh));
            return Task.FromResult<T?>(fresh);
        }
    }
}

internal sealed class WorldCommunicationReadStore(CommunicationWorld world, ICurrentClient currentClient) : ICommunicationReadStore
{
    private int? ClientId => currentClient.ClientId;

    public Task<IReadOnlyList<ThreadRow>> ThreadsAsync(int requestId, CancellationToken cancellationToken)
    {
        var messages = world.All<CommunicationMessage>(ClientId).ToList();
        return Task.FromResult<IReadOnlyList<ThreadRow>>(world.All<CommunicationThread>(ClientId)
            .Where(t => t.MedicalRequestId == requestId)
            .Select(t => new ThreadRow(t, messages.Where(m => m.ThreadId == t.Id).Select(m => m.PostedAt).DefaultIfEmpty(t.CreatedAt).Max()))
            .ToList());
    }

    public Task<IReadOnlyList<ParticipantRow>> ParticipantsAsync(IReadOnlyCollection<int> threadIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ParticipantRow>>(world.All<CommunicationParticipant>(ClientId)
            .Where(p => threadIds.Contains(p.ThreadId))
            .Select(p => p.Kind switch
            {
                ParticipantKind.User => new ParticipantRow(p.ThreadId, p.Kind, p.UserId, null, world.Name(p.UserId!.Value), null),
                ParticipantKind.ClinicContact => new ParticipantRow(p.ThreadId, p.Kind, null, p.ContactId, "Maria Santos", "Clinic Coordinator"),
                _ => new ParticipantRow(p.ThreadId, p.Kind, null, p.ContactId, "Jhiron Santos", "Able Seaman"),
            })
            .ToList());

    public Task<IReadOnlyList<UnreadRow>> UnreadRowsAsync(IReadOnlyCollection<int> threadIds, int userId, CancellationToken cancellationToken)
    {
        var reads = world.All<CommunicationRead>(ClientId).Where(r => r.UserId == userId).ToDictionary(r => r.ThreadId, r => r.LastReadMessageId);
        return Task.FromResult<IReadOnlyList<UnreadRow>>(world.All<CommunicationMessage>(ClientId)
            .Where(m => threadIds.Contains(m.ThreadId) && m.Id > reads.GetValueOrDefault(m.ThreadId))
            .Select(m => new UnreadRow(m.ThreadId, m.Id, m.ActorUserId, m.IsRetracted))
            .ToList());
    }

    public Task<(IReadOnlyList<MessageRow> Rows, bool HasOlder)> MessagesAsync(int threadId, int? before, int? after, int pageSize, CancellationToken cancellationToken)
    {
        var all = world.All<CommunicationMessage>(ClientId).Where(m => m.ThreadId == threadId).OrderBy(m => m.Id).ToList();
        var page = after is { } a
            ? all.Where(m => m.Id > a).Take(pageSize).ToList()
            : all.Where(m => before is not { } b || m.Id < b).TakeLast(pageSize).ToList();
        var hasOlder = page.Count > 0 ? all.Any(m => m.Id < page[0].Id) : before is { } older && all.Any(m => m.Id < older);
        var links = world.All<CommunicationMessageAttachment>(ClientId).ToList();
        var outbox = world.OutboxOf(ClientId).ToDictionary(o => o.Id);
        List<MedicalRequestAttachment> files;
        lock (world.Gate)
        {
            files = [.. world.Files];
        }

        var rows = page.Select(m => new MessageRow(
                m,
                m.OnBehalfOfKind switch
                {
                    ExternalContactKind.ClinicContact => "Maria Santos",
                    ExternalContactKind.CrewMember => "Jhiron Santos",
                    _ => null,
                },
                m.OnBehalfOfKind == ExternalContactKind.ClinicContact ? "Clinic Coordinator" : m.OnBehalfOfKind is null ? null : "Able Seaman",
                links.Where(l => l.MessageId == m.Id)
                    .Select(l => files.Single(f => f.Id == l.AttachmentId))
                    .Select(f => new MessageAttachmentView(f.Id, f.OriginalFileName, f.ContentType, f.SizeBytes, CommunicationWorld.DocumentTypes[f.DocumentTypeId].Name))
                    .ToList(),
                m.OutboxMessageId is { } id ? outbox[id].ProcessedAt is not null : null))
            .ToList();
        return Task.FromResult<(IReadOnlyList<MessageRow>, bool)>((rows, hasOlder));
    }

    public Task<IReadOnlyList<(CommunicationNoteItem Item, int? SourceThreadId)>> NoteItemsAsync(int requestId, CancellationToken cancellationToken)
    {
        var messages = world.All<CommunicationMessage>(ClientId).ToDictionary(m => m.Id, m => m.ThreadId);
        return Task.FromResult<IReadOnlyList<(CommunicationNoteItem, int?)>>(world.All<CommunicationNoteItem>(ClientId)
            .Where(i => i.MedicalRequestId == requestId)
            .Select(i => (i, i.SourceMessageId is { } id ? messages.GetValueOrDefault(id) : (int?)null))
            .ToList());
    }

    public Task<IReadOnlyList<NotificationRow>> NotificationsAsync(int requestId, int userId, CancellationToken cancellationToken)
    {
        var messages = world.All<CommunicationMessage>(ClientId).ToDictionary(m => m.Id, m => m.ActorUserId);
        return Task.FromResult<IReadOnlyList<NotificationRow>>(world.All<InAppNotification>(ClientId)
            .Where(n => n.MedicalRequestId == requestId && n.UserId == userId)
            .OrderByDescending(n => n.Id)
            .Select(n => new NotificationRow(n, n.MessageId is { } id ? messages.GetValueOrDefault(id) : null))
            .ToList());
    }

    public Task<IReadOnlyList<MedicalRequestEvent>> SystemEventsAsync(int requestId, CancellationToken cancellationToken)
    {
        lock (world.Gate)
        {
            return Task.FromResult<IReadOnlyList<MedicalRequestEvent>>(world.Events
                .Where(e => e.ClientId == ClientId && e.MedicalRequestId == requestId && CommunicationQueryService.SystemCategories.Contains(e.Category))
                .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
                .ToList());
        }
    }

    public Task<IReadOnlyList<int>> ActiveUserIdsAsync(string? search, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<int>>(world.People.Values
            .Where(p => p.ClientId == ClientId && p.Active && (string.IsNullOrWhiteSpace(search) || p.Name.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase)))
            .OrderBy(p => p.Name, StringComparer.Ordinal)
            .Select(p => p.Id)
            .Take(limit)
            .ToList());

    public Task<IReadOnlyList<PersonView>> ContactsAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<PersonView>>(
            world.Requests.TryGetValue(requestId, out var request) && request.ClientId == ClientId
                ?
                [
                    new PersonView("ClinicContact", "Maria Santos", "Clinic Coordinator", null, CommunicationWorld.ClinicContactId),
                    new PersonView("CrewMember", "Jhiron Santos", "Able Seaman", null, CommunicationWorld.CrewId),
                ]
                : []);
}

/// <summary>Journal rows as the real journal writes them, from the drafts the commands append.</summary>
internal sealed class WorldJournal(CommunicationWorld world, ICurrentUser currentUser, TimeProvider clock) : IRequestJournal
{
    public void Append(RequestEventDraft draft)
    {
        var row = world.Event(draft.RequestId, draft.ActionCode, currentUser.UserId, clock.GetUtcNow(), draft);
        lock (world.Gate)
        {
            world.Events.Add(row);
        }
    }
}

/// <summary>The Audit Trail's reads over the world's journal, with the real store's filters.</summary>
internal sealed class WorldAudit(CommunicationWorld world, ICurrentClient currentClient) : IRequestAuditStore
{
    public Task<(IReadOnlyList<MedicalRequestEvent> Rows, int Total)> ListAsync(int requestId, AuditListQuery query, CancellationToken cancellationToken)
    {
        List<MedicalRequestEvent> rows;
        lock (world.Gate)
        {
            rows = world.Events
                .Where(e => e.ClientId == currentClient.ClientId && e.MedicalRequestId == requestId)
                .Where(e => query.IncludeFinancial || e.Sensitivity != EventSensitivity.Financial)
                .Where(e => query.IncludeAccess || e.Category != RequestEventCategory.Access)
                .Where(e => query.Category is not { } category || e.Category == category)
                .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
                .ToList();
        }

        return Task.FromResult<(IReadOnlyList<MedicalRequestEvent>, int)>(([.. rows.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)], rows.Count));
    }

    public Task<IReadOnlyList<MedicalRequestVersion>> VersionsAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<MedicalRequestVersion>>([]);

    public Task<IReadOnlyList<AccessLogRow>> ActorRowsAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<AccessLogRow>>([]);

    public Task<DateTimeOffset?> JournalStartedAsync(CancellationToken cancellationToken) => Task.FromResult<DateTimeOffset?>(CommunicationWorld.Start.AddDays(-30));

    public Task<EventLookups> LookupsAsync(IReadOnlyCollection<MedicalRequestEvent> rows, CancellationToken cancellationToken) => Task.FromResult(EventLookups.Empty);

    public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, string>>(userIds.Where(world.People.ContainsKey).ToDictionary(id => id, world.Name));

    public Task<IReadOnlyDictionary<string, string?>> VersionRolesAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, string?>>(new Dictionary<string, string?>());

    public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRolesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, IReadOnlyList<string>>>(
            userIds.Where(world.People.ContainsKey).ToDictionary(id => id, id => (IReadOnlyList<string>)[world.People[id].Role]));

    public Task<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>> ContactNamesAsync(
        IReadOnlyCollection<(ExternalContactKind Kind, int Id)> contacts, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>>(contacts
            .Where(c => currentClient.ClientId == CommunicationWorld.Client)
            .ToDictionary(c => c, c => c.Kind == ExternalContactKind.ClinicContact ? "Maria Santos" : "Jhiron Santos"));

    public Task<bool> ViewLoggedSinceAsync(int requestId, int userId, string actionCode, DateTimeOffset since, CancellationToken cancellationToken) => Task.FromResult(true);
}

/// <summary>Message files in memory: the attachments the real store would hold at the <c>communication</c> stage.</summary>
internal sealed class WorldFiles(CommunicationWorld world, ICurrentClient currentClient, ICurrentUser currentUser, TimeProvider clock) : ICommunicationFileStore
{
    public Task<IReadOnlyList<DocumentTypeFacts>> DocumentTypesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DocumentTypeFacts>>(CommunicationWorld.DocumentTypes
            .Select(t => new DocumentTypeFacts(t.Key, $"type-{t.Key}", t.Value.Name, true, t.Value.Sensitivity))
            .ToList());

    public Task<DocumentTypeFacts?> DocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
        Task.FromResult(CommunicationWorld.DocumentTypes.TryGetValue(documentTypeId, out var type)
            ? new DocumentTypeFacts(documentTypeId, $"type-{documentTypeId}", type.Name, true, type.Sensitivity)
            : null);

    public Task<(MessageFileStoreOutcome Outcome, MessageFileUploaded? File)> AddAsync(int requestId, NewAttachment attachment, int maxFiles, CancellationToken cancellationToken)
    {
        lock (world.Gate)
        {
            if (!world.Requests.TryGetValue(requestId, out var request) || request.ClientId != currentClient.ClientId || request.Stage == MedicalRequestStage.Draft)
            {
                return Task.FromResult<(MessageFileStoreOutcome, MessageFileUploaded?)>((MessageFileStoreOutcome.NotFound, null));
            }

            var active = world.Files.Where(f => f.MedicalRequestId == requestId && f.DeletedAt == null).ToList();
            if (active.Count(f => f.Stage == DocumentStage.Communication) >= maxFiles)
            {
                return Task.FromResult<(MessageFileStoreOutcome, MessageFileUploaded?)>((MessageFileStoreOutcome.TooMany, null));
            }

            if (active.Any(f => f.Sha256 == attachment.Sha256))
            {
                return Task.FromResult<(MessageFileStoreOutcome, MessageFileUploaded?)>((MessageFileStoreOutcome.Duplicate, null));
            }

            var row = new MedicalRequestAttachment
            {
                Id = world.NextId(), ClientId = request.ClientId, MedicalRequestId = requestId, DocumentTypeId = attachment.DocumentTypeId,
                OriginalFileName = attachment.FileName, ContentType = attachment.ContentType, SizeBytes = attachment.SizeBytes, Sha256 = attachment.Sha256,
                StorageKey = attachment.StorageKey, IncludeInRequest = false, Stage = DocumentStage.Communication,
                CreatedAt = clock.GetUtcNow(), CreatedBy = currentUser.UserId,
            };
            world.Files.Add(row);
            return Task.FromResult<(MessageFileStoreOutcome, MessageFileUploaded?)>((MessageFileStoreOutcome.Done, new MessageFileUploaded(
                row.Id, row.OriginalFileName, CommunicationWorld.DocumentTypes[row.DocumentTypeId].Name, row.ContentType, row.SizeBytes, row.CreatedAt)));
        }
    }

    public Task<MessageFileData?> FileAsync(int messageId, int attachmentId, CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId;
        var link = world.All<CommunicationMessageAttachment>(clientId).FirstOrDefault(l => l.MessageId == messageId && l.AttachmentId == attachmentId);
        var message = world.All<CommunicationMessage>(clientId).FirstOrDefault(m => m.Id == messageId);
        var thread = message is null ? null : world.All<CommunicationThread>(clientId).FirstOrDefault(t => t.Id == message.ThreadId);
        MedicalRequestAttachment? file;
        lock (world.Gate)
        {
            file = world.Files.FirstOrDefault(f => f.Id == attachmentId && f.ClientId == clientId && f.DeletedAt == null && f.Stage == DocumentStage.Communication);
        }

        return Task.FromResult(link is null || message is null || thread is null || file is null
            ? null
            : new MessageFileData(
                file.Id, message.Id, thread.MedicalRequestId, thread.Sensitivity, message.IsRetracted, file.OriginalFileName, file.ContentType, file.SizeBytes,
                file.StorageKey, CommunicationWorld.DocumentTypes[file.DocumentTypeId].Sensitivity));
    }
}

/// <summary>A clock tests can move (the 15-minute edit window).</summary>
public sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = CommunicationWorld.Start;

    public override DateTimeOffset GetUtcNow() => Now;
}
