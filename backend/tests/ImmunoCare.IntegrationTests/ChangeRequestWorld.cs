using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// An in-memory client pair for the request-action endpoints (Module A2): requests, people with roles, the seeded
/// Cancellation and Reschedule policies, and the rows the commands write. The stores apply the real rules that matter
/// here: the current client's rows only, and who may open a request (decision 8 plus X-7).
/// </summary>
public sealed class ChangeRequestWorld
{
    public const int Client = 1;
    public const int OtherClient = 2;

    public const int Requester = 10;
    public const int HrManager = 20;
    public const int ManningManager = 30;
    public const int ClinicCoordinator = 40;
    public const int Bystander = 50;
    public const int TeamLead = 60;
    public const int OperationsHead = 70;
    public const int OtherClientUser = 90;

    /// <summary>A Scheduled request of client 1, created by <see cref="Requester"/>.</summary>
    public const int RequestId = 100;

    /// <summary>Client 2's request.</summary>
    public const int OtherRequestId = 200;

    public static readonly DateTimeOffset Start = new(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(8));

    private int nextId = 1000;

    /// <summary>One command at a time, as the request row lock does.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public List<(int Id, int ClientId, MedicalRequestStage Stage, int CreatedBy, uint Version)> Requests { get; } =
    [
        (RequestId, Client, MedicalRequestStage.Scheduled, Requester, 7),
        (OtherRequestId, OtherClient, MedicalRequestStage.Scheduled, OtherClientUser, 3),
    ];

    public Dictionary<int, (int ClientId, string Name, HashSet<string> Roles)> Users { get; } = new()
    {
        [Requester] = (Client, "Rita Requester", []),
        [HrManager] = (Client, "Hana Hr", [SystemRoles.HrManager]),
        [ManningManager] = (Client, "Manny Manning", [SystemRoles.ManningManager]),
        [ClinicCoordinator] = (Client, "Cora Coordinator", [SystemRoles.ClinicCoordinator]),
        [Bystander] = (Client, "Bea Bystander", []),
        [TeamLead] = (Client, "Tala Lead", [SystemRoles.TeamLead]),
        [OperationsHead] = (Client, "Omar Head", [SystemRoles.OperationsHead]),
        [OtherClientUser] = (OtherClient, "Olga Other", [SystemRoles.HrManager]),
    };

    public List<ApprovalPolicy> Policies { get; } = [];

    public List<ChangeRequest> ChangeRequests { get; } = [];

    public List<ApprovalInstance> Instances { get; } = [];

    public List<ApprovalStepDecision> Decisions { get; } = [];

    public List<InAppNotification> Notifications { get; } = [];

    public List<EscalationLevel> Levels { get; } = [];

    public List<EscalationEvent> EscalationEvents { get; } = [];

    public List<OutboxMessage> Outbox { get; } = [];

    public List<(int RequestId, string Code, IReadOnlyDictionary<string, object?> Parameters)> Journal { get; } = [];

    /// <summary>Request 100's editable values; its stage, version and creator are those in <see cref="Requests"/>.</summary>
    public EditableRequest Editable { get; set; } = new(
        RequestId, MedicalRequestStage.Scheduled, 0, MedicalRequestPriority.Standard, 4, 11, "Night shift only", CoverageType.CompanyCovered, null,
        new NamedReference(458, "Dela Cruz, Juan"), MedicalRequestKind.MedicalService, new NamedReference(1, "PEME"), new NamedReference(3, "Seafarer PEME"),
        new NamedReference(5, "HealthFirst"), new DateOnly(2027, 1, 12), new TimeOnly(9, 0), new DateOnly(2027, 1, 20), Start.AddDays(-4), Start.AddDays(-3), 5,
        new CoverageDefault(CoverageType.CompanyCovered, null, CoveragePolicySource.Client));

    public List<RequestEdit> AppliedEdits { get; } = [];

    /// <summary>Request 100's appointment, its count, and the other requests' bookings (Reschedule).</summary>
    public AppointmentSlot Held { get; set; } = new(5, new DateOnly(2027, 1, 12), new TimeOnly(9, 0));

    public int RescheduleCount { get; set; }

    public Dictionary<AppointmentSlot, int> Bookings { get; } = [];

    public List<(ScheduleChangeDetails Change, OutboxEvent Outbox)> Moves { get; } = [];

    /// <summary>What an approved cancellation of request 100 wrote.</summary>
    public List<(RequestCancellation Cancellation, OutboxEvent Outbox)> Cancellations { get; } = [];

    /// <summary>When request 100 was cancelled, and the copies made of it: whose, and as of which day.</summary>
    public DateTimeOffset? CancelledAt { get; set; }

    public List<(int RequesterId, DateOnly Today)> Reopened { get; } = [];

    public void SetStage(MedicalRequestStage stage)
    {
        var index = Requests.FindIndex(r => r.Id == RequestId);
        Requests[index] = Requests[index] with { Stage = stage };
    }

    public ChangeRequestWorld()
    {
        foreach (var clientId in new[] { Client, OtherClient })
        {
            foreach (var standard in StandardApprovals.Policies)
            {
                var policy = StandardApprovals.ToPolicy(standard, clientId);
                policy.Id = NextId();
                Policies.Add(policy);
            }

            Levels.AddRange(StandardApprovals.EscalationLevels.Select(l => StandardApprovals.ToLevel(l, clientId)));
        }
    }

    public int NextId() => Interlocked.Increment(ref nextId);

    /// <summary>Decision 8 plus X-7: the creator; once submitted, an approver; or someone named on one of its approvals or escalations.</summary>
    public bool CanOpen(int requestId, int clientId, int userId, bool canApprove)
    {
        var request = Requests.SingleOrDefault(r => r.Id == requestId && r.ClientId == clientId);
        if (request.Id == 0)
        {
            return false;
        }

        var roles = Users.TryGetValue(userId, out var user) && user.ClientId == clientId ? user.Roles : [];
        return request.CreatedBy == userId
            || (request.Stage != MedicalRequestStage.Draft
                && (canApprove || Instances.Any(i => i.MedicalRequestId == requestId && i.ClientId == clientId
                    && (i.ApproverUserIds.Contains(userId) || i.ApproverRoleCodes.Any(roles.Contains)))
                    || EscalationEvents.Any(e => e.MedicalRequestId == requestId && e.ClientId == clientId
                        && (e.RecipientUserId == userId || (e.RecipientRoleCode is { } role && roles.Contains(role)) || e.CcRoleCodes?.Any(roles.Contains) == true))));
    }

    public ChangeRequestTarget? Target(int requestId, int clientId) =>
        Requests.Where(r => r.Id == requestId && r.ClientId == clientId)
            .Select(r => new ChangeRequestTarget(r.Id, r.ClientId, r.Stage, r.Version, r.CreatedBy))
            .Cast<ChangeRequestTarget?>()
            .SingleOrDefault();

    public IReadOnlySet<string> RolesOf(int userId, int clientId) =>
        Users.TryGetValue(userId, out var user) && user.ClientId == clientId ? user.Roles : new HashSet<string>();
}

/// <summary>The Edit form's lists; nothing else is asked for.</summary>
internal sealed class WorldLookups : IMedicalRequestLookups
{
    public Task<CrewPage> SearchCrewAsync(CrewSearch search, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<LookupOption>> ListPurposesAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<LookupOption>> ListRequestingUnitsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<LookupOption>>([new(4, "CREW", "Crewing"), new(6, "OPS", "Operations")]);

    /// <summary>None for anyone but request 100's crew member.</summary>
    public Task<IReadOnlyList<DeploymentOption>> ListDeploymentsAsync(int crewMemberId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DeploymentOption>>(crewMemberId == 458
            ? [new(11, "MV Aurora", "Able Seaman", new DateOnly(2027, 2, 1), DeploymentStatus.Planned, "MV Aurora")]
            : []);
}

/// <summary>Units 4 (active) and 9 (inactive); vessels 11, 12 and 13 (13 joins before the appointment).</summary>
internal sealed class WorldEditStore(ChangeRequestWorld world, ICurrentClient currentClient) : IRequestEditStore
{
    public Task<EditableRequest?> FindAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult(world.Target(requestId, currentClient.ClientId!.Value) is { } target
            ? world.Editable with { Id = requestId, Stage = target.Stage, Version = target.Version }
            : null);

    public Task<EditReferences> ReferencesAsync(int requestId, int? requestingUnitId, int? deploymentId, CancellationToken cancellationToken) =>
        Task.FromResult(new EditReferences(
            requestingUnitId switch { 4 => "Crewing", 6 => "Operations", 9 => "Closed unit", _ => null },
            requestingUnitId is 4 or 6,
            deploymentId switch { 11 => "MV Aurora", 12 => "MV Borealis", 13 => "MV Early", _ => null },
            deploymentId == 13 ? new DateOnly(2027, 1, 5) : new DateOnly(2027, 2, 1),
            deploymentId is 11 or 12 or 13));

    public Task<MedicalRequestCostEstimate?> EstimateAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult<MedicalRequestCostEstimate?>(new MedicalRequestCostEstimate
        {
            ClientId = 1, MedicalRequestId = requestId, Total = 1500m, CompanyTotal = 1500m, CoverageType = CoverageType.CompanyCovered,
            Items = [new() { Position = 1, ItemCode = "LAB", ItemName = "Laboratory", Price = 1500m, CompanyAmount = 1500m }],
        });

    public Task ApplyAsync(int requestId, int changeRequestId, RequestEdit edit, CancellationToken cancellationToken)
    {
        world.AppliedEdits.Add(edit);
        world.Editable = world.Editable with
        {
            Priority = edit.Priority, RequestingUnitId = edit.RequestingUnitId, DeploymentId = edit.DeploymentId, Remarks = edit.Remarks,
            CoverageType = edit.CoverageType, CompanySharePercent = edit.CompanySharePercent,
        };
        return Task.CompletedTask;
    }
}

internal sealed class WorldChangeRequestStore(ChangeRequestWorld world, ICurrentClient currentClient, ICurrentUser currentUser, ICurrentPermissions permissions) : IChangeRequestStore
{
    public async Task<IChangeRequestSession> BeginAsync(CancellationToken cancellationToken)
    {
        await world.Gate.WaitAsync(cancellationToken);
        return new WorldChangeRequestSession(
            world, currentClient.ClientId!.Value, currentUser.UserId, permissions.Has(Permissions.MedicalRequestsApprove));
    }
}

/// <summary>One command: holds the world's gate (so commands run one at a time) and stamps new rows as the DbContext does.</summary>
internal sealed class WorldChangeRequestSession(ChangeRequestWorld world, int clientId, int? userId, bool canApprove) : IChangeRequestSession
{
    private readonly List<object> added = [];

    public Task<ChangeRequestTarget?> RequestAsync(int requestId, int user, CancellationToken cancellationToken) =>
        Task.FromResult(world.CanOpen(requestId, clientId, user, canApprove) ? world.Target(requestId, clientId) : null);

    public Task<ChangeRequest?> ChangeRequestAsync(int changeRequestId, CancellationToken cancellationToken) =>
        Task.FromResult(world.ChangeRequests.SingleOrDefault(c => c.Id == changeRequestId && c.ClientId == clientId));

    public Task<ChangeRequest?> ChangeRequestByKeyAsync(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(world.ChangeRequests.SingleOrDefault(c => c.ClientId == clientId && (c.IdempotencyKey == key || c.SubmitIdempotencyKey == key)));

    public Task<IReadOnlyList<(ChangeRequestKind Kind, ChangeRequestStatus Status)>> UnfinishedAsync(int requestId, int exceptId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<(ChangeRequestKind, ChangeRequestStatus)>>(
            [.. world.ChangeRequests.Where(c => c.ClientId == clientId && c.MedicalRequestId == requestId && c.Id != exceptId && !c.IsFinished).Select(c => (c.Kind, c.Status))]);

    public Task<bool> HasDraftAsync(int requestId, ChangeRequestKind kind, int user, int exceptId, CancellationToken cancellationToken) =>
        Task.FromResult(world.ChangeRequests.Any(c => c.ClientId == clientId && c.MedicalRequestId == requestId && c.Kind == kind
            && c.CreatedBy == user && c.Id != exceptId && c.Status == ChangeRequestStatus.Draft));

    public Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(ApprovalActionType action, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApprovalPolicy>>([.. world.Policies.Where(p => p.ClientId == clientId && p.ActionType == action)]);

    public Task<ApprovalInstance?> InstanceAsync(int instanceId, CancellationToken cancellationToken) =>
        Task.FromResult(world.Instances.SingleOrDefault(i => i.Id == instanceId && i.ClientId == clientId));

    public Task<ApprovalStepDecision?> DecisionByKeyAsync(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(world.Decisions.SingleOrDefault(d => d.ClientId == clientId && d.IdempotencyKey == key));

    public Task<IReadOnlySet<string>> RoleCodesAsync(int user, CancellationToken cancellationToken) => Task.FromResult(world.RolesOf(user, clientId));

    public Task<IReadOnlyList<int>> ApproverUserIdsAsync(ApprovalStepSpec step, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<int>>([.. world.Users
            .Where(u => u.Value.ClientId == clientId && ApprovalEngine.Fits(step, new Approver(u.Key, u.Value.Roles)))
            .Select(u => u.Key)]);

    public Task<IReadOnlyList<EscalationLevel>> EscalationLevelsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EscalationLevel>>([.. world.Levels.Where(l => l.ClientId == clientId && l.IsActive)]);

    public Task<IReadOnlyList<EscalationEvent>> EscalationEventsAsync(int changeRequestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EscalationEvent>>([.. world.EscalationEvents.Where(e => e.ClientId == clientId && e.ChangeRequestId == changeRequestId)]);

    public Task<EscalationEvent?> EscalationEventByKeyAsync(Guid key, CancellationToken cancellationToken) =>
        Task.FromResult(world.EscalationEvents.SingleOrDefault(e => e.ClientId == clientId && e.IdempotencyKey == key));

    public void Add(object entity)
    {
        switch (entity)
        {
            case ChangeRequest c:
                c.Id = world.NextId();
                c.CreatedBy = userId;
                c.CreatedAt = ChangeRequestWorld.Start;
                world.ChangeRequests.Add(c);
                break;
            case ApprovalInstance i:
                i.Id = world.NextId();
                world.Instances.Add(i);
                break;
            case ApprovalStepDecision d:
                d.Id = world.NextId();
                world.Decisions.Add(d);
                break;
            case EscalationEvent e:
                e.Id = world.NextId();
                world.EscalationEvents.Add(e);
                break;
            case OutboxMessage o:
                world.Outbox.Add(o);
                break;
            case InAppNotification n:
                n.Id = world.NextId();
                world.Notifications.Add(n);
                break;
            default:
                throw new InvalidOperationException($"Unexpected {entity.GetType().Name}.");
        }

        added.Add(entity);
    }

    public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task CommitAsync(CancellationToken cancellationToken)
    {
        // A version moves on each committed change, as xmin does.
        foreach (var c in world.ChangeRequests.Where(c => c.ClientId == clientId))
        {
            c.Version++;
        }

        foreach (var i in world.Instances.Where(i => i.ClientId == clientId))
        {
            i.Version++;
        }

        added.Clear();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        world.Gate.Release();
        return ValueTask.CompletedTask;
    }
}

internal sealed class WorldChangeRequestReads(ChangeRequestWorld world, ICurrentClient currentClient, ICurrentPermissions permissions) : IChangeRequestReadStore
{
    private int ClientId => currentClient.ClientId!.Value;

    public Task<ChangeRequestTarget?> RequestAsync(int requestId, int userId, CancellationToken cancellationToken) =>
        Task.FromResult(world.CanOpen(requestId, ClientId, userId, permissions.Has(Permissions.MedicalRequestsApprove)) ? world.Target(requestId, ClientId) : null);

    public Task<IReadOnlyList<ChangeRequest>> ForRequestAsync(int requestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChangeRequest>>([.. world.ChangeRequests.Where(c => c.ClientId == ClientId && c.MedicalRequestId == requestId)]);

    public Task<ChangeRequest?> ChangeRequestAsync(int changeRequestId, CancellationToken cancellationToken) =>
        Task.FromResult(world.ChangeRequests.SingleOrDefault(c => c.Id == changeRequestId && c.ClientId == ClientId));

    public Task<IReadOnlyList<ApprovalInstance>> InstancesAsync(IReadOnlyCollection<int> instanceIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApprovalInstance>>([.. world.Instances.Where(i => i.ClientId == ClientId && instanceIds.Contains(i.Id))]);

    public Task<IReadOnlyList<ApprovalStepDecision>> DecisionsAsync(int instanceId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApprovalStepDecision>>([.. world.Decisions.Where(d => d.ClientId == ClientId && d.InstanceId == instanceId)]);

    public Task<IReadOnlyList<ChangeRequestFileView>> AttachmentsAsync(int changeRequestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChangeRequestFileView>>([]);

    public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) => Task.FromResult(world.RolesOf(userId, ClientId));

    public Task<IReadOnlyDictionary<string, string>> RoleNamesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<string, string>>(SystemRoles.All.ToDictionary(r => r.Code, r => r.Name));

    public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, string>>(world.Users
            .Where(u => u.Value.ClientId == ClientId && userIds.Contains(u.Key))
            .ToDictionary(u => u.Key, u => u.Value.Name));

    public Task<IReadOnlyList<int>> ApproverUserIdsAsync(ApprovalStepSpec step, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<int>>([.. world.Users
            .Where(u => u.Value.ClientId == ClientId && ApprovalEngine.Fits(step, new Approver(u.Key, u.Value.Roles)))
            .Select(u => u.Key)]);

    public Task<IReadOnlyList<EscalationLevel>> EscalationLevelsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EscalationLevel>>([.. world.Levels.Where(l => l.ClientId == ClientId && l.IsActive)]);

    public Task<IReadOnlyList<EscalationEvent>> EscalationEventsAsync(int changeRequestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EscalationEvent>>([.. world.EscalationEvents.Where(e => e.ClientId == ClientId && e.ChangeRequestId == changeRequestId)]);

    public Task<IReadOnlyDictionary<int, DateTimeOffset>> EscalationNoticesAsync(int changeRequestId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyDictionary<int, DateTimeOffset>>(world.Notifications
            .Where(n => n.ChangeRequestId == changeRequestId && n.Kind == NotificationKind.EscalationRaised)
            .GroupBy(n => n.UserId)
            .ToDictionary(g => g.Key, g => g.Max(n => n.CreatedAt)));

    public Task<IReadOnlyList<ChangeReason>> ReasonsAsync(ChangeReasonSet set, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ChangeReason>>([.. StandardApprovals.Reasons
            .Where(r => r.Set == set)
            .Select(r => new ChangeReason { ClientId = ClientId, Set = r.Set, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder })]);

    public Task<IReadOnlyList<RescheduleReasonView>> RescheduleReasonsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<RescheduleReasonView>>([new("crew-unavailable", "Crew unavailable"), new("other", "Other")]);

    public Task<IReadOnlyList<CancelReasonView>> CancelReasonsAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CancelReasonView>>([.. StandardLookups.CancelReasons.Select(r => new CancelReasonView(r.Code, r.Name, CancelReason.NeedsNote(r.Code)))]);
}

/// <summary>Request 100 at HealthFirst, on its appointment; applying records it and moves the stage.</summary>
internal sealed class WorldCancellationStore(ChangeRequestWorld world, ICurrentClient currentClient) : IRequestCancellationStore
{
    public Task<CancellableRequest?> FindAsync(int requestId, CancellationToken cancellationToken)
    {
        var request = world.Requests.SingleOrDefault(r => r.Id == requestId && r.ClientId == currentClient.ClientId);
        return Task.FromResult(request.Id == 0 ? null : new CancellableRequest(
            request.Id, request.ClientId, 458, request.Stage, request.Version, "HealthFirst", world.Held.Date, world.Held.StartTime));
    }

    public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        Task.FromResult(StandardLookups.CancelReasons.Any(r => r.Code == reasonCode));

    public Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApprovalPolicy>>([.. world.Policies.Where(p => p.ClientId == currentClient.ClientId && p.ActionType == ApprovalActionType.Cancellation)]);

    public Task ApplyAsync(int requestId, RequestCancellation cancellation, OutboxEvent outbox, CancellationToken cancellationToken)
    {
        world.Cancellations.Add((cancellation, outbox));
        world.CancelledAt = cancellation.CancelledAt;
        world.SetStage(MedicalRequestStage.Cancelled);
        return Task.CompletedTask;
    }
}

internal sealed class WorldReopenStore(ChangeRequestWorld world, ICurrentClient currentClient) : IRequestReopenStore
{
    private static readonly ReopenedRequest Copy = new(300, "MR-2026-000300");

    public Task<ReopenableRequest?> FindAsync(int requestId, CancellationToken cancellationToken)
    {
        var request = world.Requests.SingleOrDefault(r => r.Id == requestId && r.ClientId == currentClient.ClientId);
        return Task.FromResult(request.Id == 0 ? null : new ReopenableRequest(request.Id, request.Stage, world.CancelledAt, world.Reopened.Count > 0 ? Copy : null));
    }

    public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        Task.FromResult(StandardApprovals.Reasons.Any(r => r.Set == ChangeReasonSet.Reopen && r.Code == reasonCode));

    public Task<ReopenedRequest> ReopenAsync(int requestId, int requesterId, DateOnly clientToday, CancellationToken cancellationToken)
    {
        world.Reopened.Add((requesterId, clientToday));
        return Task.FromResult(Copy);
    }
}

internal sealed class WorldInbox(ChangeRequestWorld world, ICurrentClient currentClient) : INotificationInboxStore
{
    private IEnumerable<InAppNotification> Visible(InboxViewer viewer) => world.Notifications.Where(n =>
        n.ClientId == currentClient.ClientId && n.UserId == viewer.UserId
        && world.CanOpen(n.MedicalRequestId ?? 0, n.ClientId, viewer.UserId, viewer.CanApprove)
        && (n.ThreadId is null || viewer.CanViewCommunication));

    public Task<IReadOnlyList<InboxFact>> ReadAsync(InboxViewer viewer, int? before, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<InboxFact>>([.. Visible(viewer)
            .Where(n => before is null || n.Id < before)
            .OrderByDescending(n => n.Id)
            .Take(limit)
            .Select(n =>
            {
                var change = world.ChangeRequests.SingleOrDefault(c => c.Id == n.ChangeRequestId);
                return new InboxFact(n, $"IMC-REQ-{n.MedicalRequestId}", change, world.Instances.SingleOrDefault(i => i.Id == change?.ApprovalInstanceId), "Somebody");
            })]);

    public Task<int> UnreadAsync(InboxViewer viewer, CancellationToken cancellationToken) => Task.FromResult(Visible(viewer).Count(n => n.ReadAt is null));

    public Task MarkReadAsync(int userId, IReadOnlyCollection<int>? ids, int? upTo, DateTimeOffset now, CancellationToken cancellationToken)
    {
        foreach (var n in world.Notifications.Where(n => n.UserId == userId && n.ReadAt is null && (ids?.Contains(n.Id) ?? n.Id <= upTo)))
        {
            n.ReadAt = now;
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) =>
        Task.FromResult(world.RolesOf(userId, currentClient.ClientId!.Value));
}

internal sealed class WorldApprovalQueue(ChangeRequestWorld world, ICurrentClient currentClient) : IApprovalQueueStore
{
    private int ClientId => currentClient.ClientId!.Value;

    public Task<IReadOnlyList<ApprovalQueueFact>> PendingAsync(Approver approver, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApprovalQueueFact>>([.. world.Instances
            .Where(i => i.ClientId == ClientId && i.IsPending)
            .Select(i => new ApprovalQueueFact(i, world.ChangeRequests.Single(c => c.Id == i.ChangeRequestId), Subject(i.MedicalRequestId!.Value)))]);

    public Task<IReadOnlyList<EscalationQueueFact>> EscalationsAsync(Approver approver, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<EscalationQueueFact>>([.. world.ChangeRequests
            .Where(c => c.ClientId == ClientId && c is { IsEscalation: true, IsOpen: true })
            .Select(c => new EscalationQueueFact(c, EscalationAssignment.Current(world.EscalationEvents.Where(e => e.ChangeRequestId == c.Id))!, Subject(c.MedicalRequestId)))]);

    private static ApprovalQueueSubject Subject(int requestId) => new($"IMC-REQ-{requestId}", CrewId, "Juan Dela Cruz", null, "A reason");

    public const int CrewId = 77;

    public Task<IReadOnlyList<ApprovalDecidedItem>> DecidedByAsync(int userId, int limit, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ApprovalDecidedItem>>([.. world.Decisions
            .Where(d => d.ClientId == ClientId && d.DecidedBy == userId)
            .OrderByDescending(d => d.Id)
            .Take(limit)
            .Select(d =>
            {
                var instance = world.Instances.Single(i => i.Id == d.InstanceId);
                var changeRequest = world.ChangeRequests.Single(c => c.Id == instance.ChangeRequestId);
                return new ApprovalDecidedItem(instance.Id, d.Level, d.Decision, changeRequest.Id, changeRequest.Kind, instance.MedicalRequestId!.Value, $"IMC-REQ-{instance.MedicalRequestId}", CrewId, "Juan Dela Cruz", d.DecidedAt);
            })]);

    public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) => Task.FromResult(world.RolesOf(userId, ClientId));

    public Task<WorkingCalendar> CalendarAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
}

internal sealed class WorldActionJournal(ChangeRequestWorld world) : IRequestJournal
{
    public void Append(RequestEventDraft draft) => world.Journal.Add((draft.RequestId, draft.ActionCode, draft.Parameters));
}

internal sealed class WorldManilaCalendar : IWorkingCalendars
{
    public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
}
