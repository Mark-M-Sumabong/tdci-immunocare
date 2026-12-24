using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Approvals;

public sealed class ChangeRequestServiceTests
{
    private const int RequestId = 100;
    private const int Requester = 10;
    private const int HrManager = 20;
    private const int ManningManager = 30;
    private const int ClinicCoordinator = 40;
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(8));

    private static JsonElement Payload(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static string Key() => Guid.NewGuid().ToString("D");

    private static CreateChangeRequestInput Create(bool submit = true, string kind = "Cancellation", string payload = "{\"ok\":true}") =>
        new(kind, Payload(payload), "deployment-changed", "Vessel schedule moved", submit, World.DefaultTarget.Version);

    // Create, submit and the approval running.

    [Fact]
    public async Task Submitting_StartsTheResolvedPolicy_NotifiesLevelOne_AndJournalsWithoutText()
    {
        var world = new World();

        var result = await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);

        Assert.Equal(ChangeRequestOutcome.Done, result.Outcome);
        var changeRequest = world.Session.ChangeRequests.Single();
        var instance = world.Session.Instances.Single();
        Assert.Equal((ChangeRequestStatus.PendingApproval, Requester, instance.Id), (changeRequest.Status, changeRequest.SubmittedBy, changeRequest.ApprovalInstanceId));
        Assert.Equal((World.CancellationPolicyId, 1, 3), (instance.PolicyId, instance.CurrentLevel, instance.Steps.Count));
        Assert.Equal([HrManager], world.Session.Notifications.Where(n => n.Kind == NotificationKind.ApprovalRequested).Select(n => n.UserId));
        var row = Assert.Single(world.Journal.Rows);
        Assert.Equal(RequestEventCodes.ChangeRequestSubmitted, row.ActionCode);
        Assert.Equal("deployment-changed", row.Parameters[EventParams.ReasonCode]);
        Assert.DoesNotContain(row.Parameters.Values, v => v is string s && s.Contains("Vessel", StringComparison.Ordinal));
        Assert.True(world.Session.Committed);
    }

    [Fact]
    public async Task ThreeLevels_ApproveApproveAcknowledge_ApplyTheChange_AndTellTheRequester()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var instance = world.Session.Instances.Single();

        Assert.Equal(ChangeRequestOutcome.Done, (await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version), Key(), default)).Outcome);
        Assert.Equal([ManningManager], world.Session.Notifications.Where(n => n.Kind == NotificationKind.ApprovalRequested).Select(n => n.UserId).Skip(1));
        Assert.Equal(ChangeRequestOutcome.Done, (await world.As(ManningManager).DecideAsync(instance.Id, 2, ApprovalDecisionKind.Approved, new(instance.Version), Key(), default)).Outcome);
        Assert.Equal(0, world.Handler.Applied);

        var last = await world.As(ClinicCoordinator).DecideAsync(instance.Id, 3, ApprovalDecisionKind.Acknowledged, new(instance.Version, Source: "Phone", ContactId: 4), Key(), default);

        Assert.Equal(ChangeRequestOutcome.Done, last.Outcome);
        var changeRequest = world.Session.ChangeRequests.Single();
        Assert.Equal((ChangeRequestStatus.Applied, ClinicCoordinator, "{\"before\":true}"), (changeRequest.Status, changeRequest.FinishedBy, changeRequest.Before));
        Assert.Equal(ApprovalInstanceStatus.Approved, instance.Status);
        Assert.Equal(1, world.Handler.Applied);
        var acknowledgement = world.Session.Decisions.Last();
        Assert.Equal((AcknowledgementSource.Phone, 4), (acknowledgement.Source, acknowledgement.ContactId));
        Assert.Single(world.Session.Notifications, n => n.Kind == NotificationKind.ApprovalDecided && n.UserId == Requester);
        Assert.Equal(
            [RequestEventCodes.ChangeRequestSubmitted, RequestEventCodes.ChangeRequestStepApproved, RequestEventCodes.ChangeRequestStepApproved,
             RequestEventCodes.ChangeRequestStepAcknowledged, RequestEventCodes.ChangeRequestApplied],
            world.Journal.Rows.Select(r => r.ActionCode));
    }

    [Fact]
    public async Task ARejection_AtLevelTwo_LeavesTheRequestUntouched()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var instance = world.Session.Instances.Single();
        await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version), Key(), default);

        var result = await world.As(ManningManager).DecideAsync(instance.Id, 2, ApprovalDecisionKind.Rejected, new(instance.Version, "insufficient-justification", "Talk to the vessel first"), Key(), default);

        Assert.Equal(ChangeRequestOutcome.Done, result.Outcome);
        Assert.Equal(ChangeRequestStatus.Rejected, world.Session.ChangeRequests.Single().Status);
        Assert.Equal(ApprovalInstanceStatus.Rejected, instance.Status);
        Assert.Equal(0, world.Handler.Applied);
        Assert.Equal("insufficient-justification", world.Journal.Rows.Last().Parameters[EventParams.ReasonCode]);
        Assert.Equal(ChangeRequestOutcome.Conflict, (await world.As(ClinicCoordinator).DecideAsync(instance.Id, 3, ApprovalDecisionKind.Acknowledged, new(instance.Version), Key(), default)).Outcome);
    }

    [Fact]
    public async Task ARejection_NeedsAReason_AndANoteForOther()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var instance = world.Session.Instances.Single();

        var noReason = await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Rejected, new(instance.Version), Key(), default);
        var otherWithoutNote = await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Rejected, new(instance.Version, "other"), Key(), default);

        Assert.Equal(ChangeRequestOutcome.Invalid, noReason.Outcome);
        Assert.Contains(ChangeRequestFields.ReasonCode, noReason.Errors!.Keys);
        Assert.Contains(ChangeRequestFields.Note, otherWithoutNote.Errors!.Keys);
        Assert.True(instance.IsPending);
    }

    [Fact]
    public async Task SelfApproval_IsRefused_EvenWithTheRole()
    {
        var world = new World();
        world.Roles[Requester] = ["HR-MANAGER"];
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var instance = world.Session.Instances.Single();

        var result = await world.As(Requester).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version), Key(), default);

        Assert.Equal((ChangeRequestOutcome.Forbidden, ChangeRequestCodes.OwnChangeRequest), (result.Outcome, result.Code));
        Assert.DoesNotContain(world.Session.Notifications, n => n.UserId == Requester && n.Kind == NotificationKind.ApprovalRequested);
    }

    [Fact]
    public async Task TheWrongApprover_TheWrongLevel_AndAStaleVersion_AreRefused()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var instance = world.Session.Instances.Single();

        var wrongPerson = await world.As(ManningManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version), Key(), default);
        var wrongLevel = await world.As(ManningManager).DecideAsync(instance.Id, 2, ApprovalDecisionKind.Approved, new(instance.Version), Key(), default);
        var stale = await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version + 1), Key(), default);

        Assert.Equal((ChangeRequestOutcome.Forbidden, ChangeRequestCodes.NotApprover), (wrongPerson.Outcome, wrongPerson.Code));
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.StepNotActive), (wrongLevel.Outcome, wrongLevel.Code));
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.StaleVersion), (stale.Outcome, stale.Code));
        Assert.Equal(1, instance.CurrentLevel);
    }

    [Fact]
    public async Task AFinalApproval_ThatCantBeApplied_IsRefused_AndNothingIsSaved()
    {
        var world = new World { Handler = { Conflict = "slot-taken" } };
        world.Policies.RemoveAll(p => p.ActionType == ApprovalActionType.Cancellation);
        world.Policies.Add(World.OneLevel(ApprovalActionType.Cancellation));
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var instance = world.Session.Instances.Single();
        world.Session.Committed = false;

        var result = await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version), Key(), default);

        Assert.Equal((ChangeRequestOutcome.Conflict, "slot-taken"), (result.Outcome, result.Code));
        Assert.False(world.Session.Committed);
    }

    [Fact]
    public async Task ADecision_IsReplayedForTheSameKey()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var instance = world.Session.Instances.Single();
        var key = Key();
        await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version), key, default);

        var again = await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version), key, default);
        var reused = await world.As(HrManager).DecideAsync(instance.Id, 2, ApprovalDecisionKind.Approved, new(instance.Version), key, default);

        Assert.Equal(ChangeRequestOutcome.Replayed, again.Outcome);
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.KeyReused), (reused.Outcome, reused.Code));
        Assert.Single(world.Session.Decisions);
    }

    // Policy resolution through the service.

    [Fact]
    public async Task AChangeThatNeedsNoApproval_IsAppliedOnSubmitting_WithoutAPolicy_AnApprovalOrNotices()
    {
        var world = new World();
        world.Policies.Clear();
        world.Handler.NeedsApproval = false;

        var result = await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);

        Assert.Equal((ChangeRequestOutcome.Done, ChangeRequestStatus.Applied, null), (result.Outcome, result.Value!.Status, result.Value.ApprovalInstanceId));
        var changeRequest = world.Session.ChangeRequests.Single();
        Assert.Equal((Requester, Requester, "{\"before\":true}"), (changeRequest.SubmittedBy, changeRequest.FinishedBy, changeRequest.Before));
        Assert.Equal(1, world.Handler.Applied);
        Assert.Empty(world.Session.Instances);
        Assert.Empty(world.Session.Notifications);
        Assert.Empty(world.Journal.Rows);
    }

    [Fact]
    public async Task SubmittingWithoutTheRequestsVersion_IsRefused()
    {
        var world = new World();

        var result = await world.As(Requester).CreateAsync(RequestId, Create() with { RequestVersion = null }, Key(), default);

        Assert.Equal(ChangeRequestOutcome.Invalid, result.Outcome);
        Assert.Equal([ChangeRequestFields.RequestVersion], result.Errors!.Keys);
        Assert.False(world.Session.Committed);
    }

    [Fact]
    public async Task WithoutAMatchingPolicy_SubmittingIsRefused()
    {
        var world = new World();
        world.Policies.Clear();

        var result = await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);

        Assert.Equal((ChangeRequestOutcome.Conflict, ApprovalEngine.NoPolicy), (result.Outcome, result.Code));
        Assert.False(world.Session.Committed);
    }

    [Fact]
    public async Task ThePolicysCondition_IsEvaluatedAgainstTheRequest()
    {
        var world = new World();
        world.Target = world.Target with { Stage = MedicalRequestStage.PendingApproval };

        // The seeded Cancellation policy needs an approved request ("request-approved").
        var result = await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);

        Assert.Equal((ChangeRequestOutcome.Conflict, ApprovalEngine.NoPolicy), (result.Outcome, result.Code));
    }

    // Drafts, conflicts and withdrawal.

    [Fact]
    public async Task ADraft_IsSaved_Revised_AndSubmittedLater()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(submit: false), Key(), default);
        var draft = world.Session.ChangeRequests.Single();
        Assert.Equal(ChangeRequestStatus.Draft, draft.Status);
        Assert.Empty(world.Journal.Rows);

        var revised = await world.As(Requester).UpdateDraftAsync(draft.Id, new(draft.Version, Payload("{\"ok\":true,\"v\":2}"), "other", "Changed plans"), default);
        var submitted = await world.As(Requester).SubmitAsync(draft.Id, new(draft.Version, World.DefaultTarget.Version), Key(), default);

        Assert.Equal(ChangeRequestOutcome.Done, revised.Outcome);
        Assert.Equal(("other", "Changed plans"), (draft.ReasonCode, draft.ReasonText));
        Assert.Equal(ChangeRequestOutcome.Done, submitted.Outcome);
        Assert.Equal(ChangeRequestStatus.PendingApproval, draft.Status);
    }

    [Fact]
    public async Task OnlyTheRequester_TouchesTheirDraft_AndOneDraftPerKind()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(submit: false), Key(), default);
        var draft = world.Session.ChangeRequests.Single();

        var second = await world.As(Requester).CreateAsync(RequestId, Create(submit: false), Key(), default);
        var someoneElse = await world.As(HrManager).SubmitAsync(draft.Id, new(draft.Version, null), Key(), default);
        var withdrawnByOther = await world.As(HrManager).WithdrawAsync(draft.Id, new(draft.Version), default);

        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.DraftExists), (second.Outcome, second.Code));
        Assert.Equal((ChangeRequestOutcome.Forbidden, ChangeRequestCodes.NotYours), (someoneElse.Outcome, someoneElse.Code));
        Assert.Equal((ChangeRequestOutcome.Forbidden, ChangeRequestCodes.NotYours), (withdrawnByOther.Outcome, withdrawnByOther.Code));
    }

    [Fact]
    public async Task AConflictingChange_CantBeSubmitted_ButAnEscalationStillCould()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);

        var second = await world.As(Requester).CreateAsync(RequestId, Create(kind: "Reschedule"), Key(), default);

        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestConflicts.ChangePending), (second.Outcome, second.Code));
        Assert.Null(ChangeRequestConflicts.Check(ChangeRequestKind.Escalation, world.Session.ChangeRequests.Select(c => (c.Kind, c.Status))));
    }

    [Fact]
    public async Task Withdrawing_EndsTheApproval_AndOthersNeedThePermission()
    {
        var world = new World();
        await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var changeRequest = world.Session.ChangeRequests.Single();
        var instance = world.Session.Instances.Single();

        var byOther = await world.As(HrManager).WithdrawAsync(changeRequest.Id, new(changeRequest.Version), default);
        var own = await world.As(Requester).WithdrawAsync(changeRequest.Id, new(changeRequest.Version), default);

        Assert.Equal(ChangeRequestOutcome.Forbidden, byOther.Outcome);
        Assert.Equal(ChangeRequestOutcome.Done, own.Outcome);
        Assert.Equal((ChangeRequestStatus.Withdrawn, ApprovalInstanceStatus.Withdrawn), (changeRequest.Status, instance.Status));
        Assert.Equal(RequestEventCodes.ChangeRequestWithdrawn, world.Journal.Rows.Last().ActionCode);
        Assert.Equal(ChangeRequestOutcome.Conflict, (await world.As(HrManager).DecideAsync(instance.Id, 1, ApprovalDecisionKind.Approved, new(instance.Version), Key(), default)).Outcome);

        var world2 = new World();
        world2.Granted.Add(Permissions.MedicalRequestsWithdrawChangeRequest);
        await world2.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        var other = world2.Session.ChangeRequests.Single();
        Assert.Equal(ChangeRequestOutcome.Done, (await world2.As(HrManager).WithdrawAsync(other.Id, new(other.Version), default)).Outcome);
    }

    // Refusals before anything is read or saved.

    [Fact]
    public async Task WithoutThePermission_ClosedRequests_UnknownKinds_AndMissingKeys_AreRefused()
    {
        var world = new World();
        world.Granted.Clear();
        Assert.Equal(ChangeRequestOutcome.Refused, (await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default)).Outcome);

        world = new World { Target = World.DefaultTarget with { Stage = MedicalRequestStage.Cancelled } };
        var closed = await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default);
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.RequestClosed), (closed.Outcome, closed.Code));

        var unknown = await world.As(Requester).CreateAsync(RequestId, Create(kind: "Escalation"), Key(), default);
        Assert.Contains(ChangeRequestFields.Kind, unknown.Errors!.Keys);

        var noKey = await world.As(Requester).CreateAsync(RequestId, Create(), null, default);
        Assert.Contains(ChangeRequestFields.IdempotencyKey, noKey.Errors!.Keys);

        var tooLong = await world.As(Requester).CreateAsync(RequestId, Create() with { ReasonText = new string('x', 501) }, Key(), default);
        Assert.Contains(ChangeRequestFields.ReasonText, tooLong.Errors!.Keys);
    }

    [Fact]
    public async Task ARequestTheUserCantOpen_IsNotFound_AndAStaleRequestVersionConflicts()
    {
        var world = new World { Visible = false };
        Assert.Equal(ChangeRequestOutcome.NotFound, (await world.As(Requester).CreateAsync(RequestId, Create(), Key(), default)).Outcome);

        world = new World();
        var stale = await world.As(Requester).CreateAsync(RequestId, Create() with { RequestVersion = 999 }, Key(), default);
        Assert.Equal((ChangeRequestOutcome.Conflict, ChangeRequestCodes.StaleVersion), (stale.Outcome, stale.Code));
    }

    [Fact]
    public async Task CreatingTwiceWithOneKey_ReplaysTheFirst()
    {
        var world = new World();
        var key = Key();
        await world.As(Requester).CreateAsync(RequestId, Create(), key, default);

        var again = await world.As(Requester).CreateAsync(RequestId, Create(), key, default);

        Assert.Equal(ChangeRequestOutcome.Replayed, again.Outcome);
        Assert.Single(world.Session.ChangeRequests);
    }

    // The test world: one request, the seeded policies, people with roles, and one test kind.

    private sealed class World
    {
        public const int CancellationPolicyId = 3;

        public static readonly ChangeRequestTarget DefaultTarget = new(RequestId, 1, MedicalRequestStage.Scheduled, 77, Requester);

        public World()
        {
            Session = new FakeSession(this);
            Policies =
            [
                new ApprovalPolicy
                {
                    Id = CancellationPolicyId, ClientId = 1, ActionType = ApprovalActionType.Cancellation, Name = "Cancellation",
                    ConditionCode = ApprovalConditions.RequestApproved,
                    Steps =
                    [
                        new() { Level = 1, ApproverKind = ApproverKind.Role, ApproverRoleCode = "HR-MANAGER", DueWorkingHours = 8 },
                        new() { Level = 2, ApproverKind = ApproverKind.Role, ApproverRoleCode = "MANNING-MANAGER", DueWorkingHours = 8 },
                        new() { Level = 3, ApproverKind = ApproverKind.Role, ApproverRoleCode = "CLINIC-COORDINATOR", Kind = ApprovalStepKind.Acknowledge, DueWorkingHours = 8 },
                    ],
                },
                OneLevel(ApprovalActionType.Reschedule),
            ];
        }

        public FakeSession Session { get; }

        public FakeJournal Journal { get; } = new();

        public TestHandler Handler { get; } = new(ChangeRequestKind.Cancellation, ApprovalActionType.Cancellation);

        public TestHandler RescheduleHandler { get; } = new(ChangeRequestKind.Reschedule, ApprovalActionType.Reschedule);

        public List<ApprovalPolicy> Policies { get; }

        public ChangeRequestTarget Target { get; set; } = DefaultTarget;

        public bool Visible { get; set; } = true;

        public HashSet<string> Granted { get; } = [Permissions.MedicalRequestsCancel, Permissions.MedicalRequestsRequestReschedule];

        public Dictionary<int, HashSet<string>> Roles { get; } = new()
        {
            [Requester] = [],
            [HrManager] = ["HR-MANAGER"],
            [ManningManager] = ["MANNING-MANAGER"],
            [ClinicCoordinator] = ["CLINIC-COORDINATOR"],
        };

        public static ApprovalPolicy OneLevel(ApprovalActionType action) => new()
        {
            Id = 10 + (int)action, ClientId = 1, ActionType = action, Name = action.ToString(), ConditionCode = ApprovalConditions.Always,
            Steps = [new() { Level = 1, ApproverKind = ApproverKind.Role, ApproverRoleCode = "HR-MANAGER", DueWorkingHours = 8 }],
        };

        /// <summary>The service as this user; rows added are stamped with them, as the DbContext does.</summary>
        public ChangeRequestService As(int userId)
        {
            Session.CurrentUser = userId;
            return new([Handler, RescheduleHandler], new FakeStore(Session), Journal, new FakeCalendars(), new FakeClient(), new FakeUser(userId), new FakePermissions(Granted), new FixedClock(Now));
        }
    }

    private sealed class TestHandler(ChangeRequestKind kind, ApprovalActionType action) : IChangeRequestKindHandler
    {
        public ChangeRequestKind Kind => kind;

        public ApprovalActionType? ActionType => action;

        public ChangeRequestAccess AccessFor(ChangeRequestTarget target) =>
            new(kind == ChangeRequestKind.Cancellation ? Permissions.MedicalRequestsCancel : Permissions.MedicalRequestsRequestReschedule);

        public int PayloadVersion => 1;

        public bool AllowsStage(MedicalRequestStage stage) => !MedicalRequest.IsClosed(stage);

        public string? Conflict { get; set; }

        public bool NeedsApproval { get; set; } = true;

        public int Applied { get; private set; }

        public Task<CheckedPayload?> CheckAsync(ChangeRequestDraft draft, FieldErrors errors, CancellationToken cancellationToken)
        {
            if (draft.Payload is not { ValueKind: JsonValueKind.Object } value)
            {
                errors.Add(ChangeRequestFields.Payload, "Send the change.");
                return Task.FromResult<CheckedPayload?>(null);
            }

            return Task.FromResult<CheckedPayload?>(new CheckedPayload(value.GetRawText(), new ApprovalFacts(), NeedsApproval));
        }

        public Task<ApplyResult> ApplyAsync(IChangeRequestSession session, ChangeRequest changeRequest, ChangeRequestTarget target, int by, DateTimeOffset at, CancellationToken cancellationToken)
        {
            if (Conflict is { } code)
            {
                return Task.FromResult(ApplyResult.Refused(code));
            }

            Applied++;
            return Task.FromResult(ApplyResult.Applied("{\"before\":true}"));
        }
    }

    private sealed class FakeSession(World world) : IChangeRequestSession
    {
        private int _nextId = 1;

        public List<ChangeRequest> ChangeRequests { get; } = [];

        public List<ApprovalInstance> Instances { get; } = [];

        public List<ApprovalStepDecision> Decisions { get; } = [];

        public List<InAppNotification> Notifications { get; } = [];

        public bool Committed { get; set; }

        public Task<ChangeRequestTarget?> RequestAsync(int requestId, int userId, CancellationToken cancellationToken) =>
            Task.FromResult(world.Visible && requestId == RequestId ? world.Target : null);

        public Task<ChangeRequest?> ChangeRequestAsync(int changeRequestId, CancellationToken cancellationToken) =>
            Task.FromResult(ChangeRequests.FirstOrDefault(c => c.Id == changeRequestId));

        public Task<ChangeRequest?> ChangeRequestByKeyAsync(Guid key, CancellationToken cancellationToken) =>
            Task.FromResult(ChangeRequests.FirstOrDefault(c => c.IdempotencyKey == key || c.SubmitIdempotencyKey == key));

        public Task<IReadOnlyList<(ChangeRequestKind Kind, ChangeRequestStatus Status)>> UnfinishedAsync(int requestId, int exceptId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<(ChangeRequestKind, ChangeRequestStatus)>>(
                [.. ChangeRequests.Where(c => c.MedicalRequestId == requestId && c.Id != exceptId && !c.IsFinished).Select(c => (c.Kind, c.Status))]);

        public Task<bool> HasDraftAsync(int requestId, ChangeRequestKind kind, int userId, int exceptId, CancellationToken cancellationToken) =>
            Task.FromResult(ChangeRequests.Any(c => c.MedicalRequestId == requestId && c.Kind == kind && c.CreatedBy == userId && c.Id != exceptId && c.Status == ChangeRequestStatus.Draft));

        public Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(ApprovalActionType action, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApprovalPolicy>>([.. world.Policies.Where(p => p.ActionType == action)]);

        public Task<ApprovalInstance?> InstanceAsync(int instanceId, CancellationToken cancellationToken) =>
            Task.FromResult(Instances.FirstOrDefault(i => i.Id == instanceId));

        public Task<ApprovalStepDecision?> DecisionByKeyAsync(Guid key, CancellationToken cancellationToken) =>
            Task.FromResult(Decisions.FirstOrDefault(d => d.IdempotencyKey == key));

        public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(world.Roles.TryGetValue(userId, out var roles) ? roles : []);

        public Task<IReadOnlyList<int>> ApproverUserIdsAsync(ApprovalStepSpec step, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<int>>([.. world.Roles.Where(r => ApprovalEngine.Fits(step, new Approver(r.Key, r.Value))).Select(r => r.Key)]);

        public Task<IReadOnlyList<EscalationLevel>> EscalationLevelsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<EscalationEvent>> EscalationEventsAsync(int changeRequestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<EscalationEvent?> EscalationEventByKeyAsync(Guid key, CancellationToken cancellationToken) => throw new NotSupportedException();

        public int? CurrentUser { get; set; }

        public void Add(object entity)
        {
            switch (entity)
            {
                case ChangeRequest changeRequest:
                    changeRequest.Id = _nextId++;
                    changeRequest.CreatedBy ??= world.Session.CurrentUser;
                    ChangeRequests.Add(changeRequest);
                    break;
                case ApprovalInstance instance:
                    instance.Id = _nextId++;
                    Instances.Add(instance);
                    break;
                case ApprovalStepDecision decision:
                    Decisions.Add(decision);
                    break;
                case InAppNotification notification:
                    Notifications.Add(notification);
                    break;
            }
        }

        public Task SaveAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task CommitAsync(CancellationToken cancellationToken)
        {
            Committed = true;
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeStore(FakeSession session) : IChangeRequestStore
    {
        public Task<IChangeRequestSession> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<IChangeRequestSession>(session);
    }

    private sealed class FakeJournal : IRequestJournal
    {
        public List<RequestEventDraft> Rows { get; } = [];

        public void Append(RequestEventDraft draft) => Rows.Add(draft);
    }

    private sealed class FakeCalendars : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }

    private sealed class FakeClient : ICurrentClient
    {
        public int? ClientId => 1;
    }

    private sealed class FakeUser(int userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FakePermissions(HashSet<string> granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
