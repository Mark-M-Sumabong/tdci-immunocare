using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Cancel (medical-request-actions.md): the checks, their order, and what is saved.</summary>
public sealed class RequestActionServiceTests
{
    private const int RequestId = 2051;
    private const int Creator = 7;
    private const int Approver = 9;
    private const int Other = 12;
    private const string KeyText = "6b1d2e3f-4a5b-4c6d-8e7f-90a1b2c3d4e5";
    private static readonly Guid Key = Guid.Parse(KeyText);
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 2, 15, 0, TimeSpan.Zero);

    private static ActionState State(MedicalRequestStage stage = MedicalRequestStage.PendingApproval, uint version = 41) =>
        new(RequestId, stage, version, Creator, ClientId: 3, CrewMemberId: 458);

    private static (RequestActionService Service, FakeStore Store) Service(
        ActionState? state,
        int userId = Creator,
        bool canCreate = true,
        bool canApprove = false,
        IReadOnlyDictionary<Guid, KeyUse>? keys = null)
    {
        var store = new FakeStore(state, keys ?? new Dictionary<Guid, KeyUse>());
        var granted = new List<string>();
        if (canCreate)
        {
            granted.Add(Permissions.MedicalRequestsCreate);
        }

        if (canApprove)
        {
            granted.Add(Permissions.MedicalRequestsApprove);
        }

        var service = new RequestActionService(
            store, new FakeUser(userId), new FakePermissions([.. granted]), new ClinicScheduleTestData.FixedClock(Now));
        return (service, store);
    }

    private static CancelInput Cancel(uint? version = 41, string? code = "no-longer-required", string? note = null) => new(version, code, note);

    // Cancel

    [Fact]
    public async Task Cancel_CommitsTheCancellation_WithAnOutboxEventOfIdsAndCodes()
    {
        var (service, store) = Service(State());

        var result = await service.CancelAsync(RequestId, Cancel(code: "other", note: "  Crew change, see the roster. "), KeyText, CancellationToken.None);

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Cancelled, 42), result.Result);
        Assert.Equal(new RequestCancellation(Creator, Now, "other", "Crew change, see the roster.", Key), store.Cancelled!.Value.Cancellation);
        var outbox = store.Cancelled.Value.Outbox;
        Assert.Equal((MedicalRequestCancelledEvent.Type, 1), (outbox.Type, outbox.PayloadVersion));
        Assert.Equal(
            new MedicalRequestCancelledEvent(RequestId, 3, 458, "PendingApproval", "other", Creator, Now),
            JsonSerializer.Deserialize<MedicalRequestCancelledEvent>(outbox.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.DoesNotContain("roster", outbox.Payload);
    }

    [Fact]
    public async Task AnApprover_CancelsSomeoneElsesRequest()
    {
        var (service, store) = Service(State(), userId: Approver, canCreate: false, canApprove: true);

        var result = await service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None);

        Assert.Equal(ActionOutcome.Done, result.Outcome);
        Assert.Equal(Approver, store.Cancelled!.Value.Cancellation.CancelledBy);
        Assert.True(store.BeganAsApprover);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task AMissingOrMalformedKey_IsRefused_BeforeAnythingIsRead(string? key)
    {
        var (service, store) = Service(State());

        var cancel = await service.CancelAsync(RequestId, Cancel(), key, CancellationToken.None);

        Assert.Equal((ActionOutcome.Invalid, ActionCodes.IdempotencyKey), (cancel.Outcome, cancel.Code));
        Assert.False(store.Began);
    }

    [Fact]
    public async Task TheCancelFields_AreChecked_BeforeTheRowIsLocked()
    {
        var (service, store) = Service(State());

        var noCode = await service.CancelAsync(RequestId, Cancel(code: "  "), KeyText, CancellationToken.None);
        var otherWithoutNote = await service.CancelAsync(RequestId, Cancel(code: "other", note: "   "), KeyText, CancellationToken.None);
        var longNote = await service.CancelAsync(RequestId, Cancel(note: new string('x', 501)), KeyText, CancellationToken.None);
        var noVersion = await service.CancelAsync(RequestId, Cancel(version: null), KeyText, CancellationToken.None);

        Assert.Equal([RequestActionService.ChooseReason], noCode.Errors![ActionFields.ReasonCode]);
        Assert.Equal([RequestActionService.NoteRequired], otherWithoutNote.Errors![ActionFields.Note]);
        Assert.Equal([RequestActionService.NoteTooLong], longNote.Errors![ActionFields.Note]);
        Assert.Contains(ActionFields.Version, noVersion.Errors!.Keys);
        Assert.All(new[] { noCode, otherWithoutNote, longNote, noVersion }, r => Assert.Equal(ActionOutcome.Invalid, r.Outcome));
        Assert.False(store.Began);
    }

    [Fact]
    public async Task ARequestTheStoreDoesNotOpen_IsNotFound()
    {
        var (service, _) = Service(null);

        Assert.Equal(ActionOutcome.NotFound, (await service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task SomeoneWhoIsNeitherTheCreatorNorAnApprover_MayNotCancel()
    {
        var (service, store) = Service(State(), userId: Other);

        var result = await service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None);

        Assert.Equal(ActionOutcome.Forbidden, result.Outcome);
        Assert.Equal("request 2051: cancel refused, not allowed", result.Refusal);
        Assert.Null(store.Cancelled);
    }

    [Fact]
    public async Task TheCreator_WithoutTheCreatePermission_MayNotCancel()
    {
        var (service, store) = Service(State(), canCreate: false);

        Assert.Equal(ActionOutcome.Forbidden, (await service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None)).Outcome);
        Assert.Null(store.Cancelled);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Draft)]
    [InlineData(MedicalRequestStage.Approved)]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.InProgress)]
    [InlineData(MedicalRequestStage.ForReview)]
    public async Task ARequestPastItsApproval_IsWrongStatus(MedicalRequestStage stage)
    {
        var (service, store) = Service(State(stage));

        var result = await service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None);

        Assert.Equal((ActionOutcome.WrongStatus, ActionCodes.WrongStatus, stage), (result.Outcome, result.Code, result.Status!.Value));
        Assert.Null(store.Cancelled);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task AClosedRequest_IsRequestClosed(MedicalRequestStage stage)
    {
        var (service, _) = Service(State(stage));

        var cancel = await service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None);

        Assert.Equal((ActionOutcome.WrongStatus, ClosedRequests.Code, stage), (cancel.Outcome, cancel.Code, cancel.Status!.Value));
    }

    [Fact]
    public async Task AStaleVersion_IsAConflict_AfterTheStatus()
    {
        var stale = await Service(State(version: 44)).Service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None);
        var closedAndStale = await Service(State(MedicalRequestStage.Completed, version: 44)).Service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None);

        Assert.Equal((ActionOutcome.StaleVersion, ActionCodes.StaleVersion), (stale.Outcome, stale.Code));
        Assert.Equal(ActionOutcome.WrongStatus, closedAndStale.Outcome);
    }

    [Fact]
    public async Task AnInactiveOrUnknownReason_IsRefused_OnlyAfterTheVersion()
    {
        var (service, store) = Service(State());

        var unknown = await service.CancelAsync(RequestId, Cancel(code: "bored"), KeyText, CancellationToken.None);
        var staleAndUnknown = await Service(State(version: 44)).Service.CancelAsync(RequestId, Cancel(code: "bored"), KeyText, CancellationToken.None);

        Assert.Equal([RequestActionService.ReasonUnavailable], unknown.Errors![ActionFields.ReasonCode]);
        Assert.Equal(ActionOutcome.StaleVersion, staleAndUnknown.Outcome);
        Assert.Null(store.Cancelled);
    }

    [Fact]
    public async Task ACancelReplay_AnswersTheSame_EvenAfterTheRequestClosed()
    {
        var (service, store) = Service(State(MedicalRequestStage.Cancelled, version: 42), keys: new Dictionary<Guid, KeyUse> { [Key] = KeyUse.Cancel });

        var result = await service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None);

        Assert.Equal(ActionOutcome.Replayed, result.Outcome);
        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Cancelled, 42), result.Result);
        Assert.Null(store.Cancelled);
    }

    [Theory]
    [InlineData(KeyUse.EditDetails)]
    [InlineData(KeyUse.Other)]
    [InlineData(KeyUse.ConfirmSchedule)]
    public async Task AKeyUsedForSomethingElse_IsAConflict(KeyUse use)
    {
        var (service, _) = Service(State(), keys: new Dictionary<Guid, KeyUse> { [Key] = use });

        var result = await service.CancelAsync(RequestId, Cancel(), KeyText, CancellationToken.None);

        Assert.Equal((ActionOutcome.KeyReused, ActionCodes.IdempotencyKeyReused), (result.Outcome, result.Code));
    }

    // Reasons

    [Fact]
    public async Task TheReasons_AreOfferedOnlyToSomeoneWhoCanOpenTheRequest()
    {
        var (service, _) = Service(State());
        var (hidden, _) = Service(null);

        Assert.Equal(FakeStore.Reasons, await service.CancelReasonsAsync(RequestId, CancellationToken.None));
        Assert.Null(await hidden.CancelReasonsAsync(RequestId, CancellationToken.None));
    }

    private sealed class FakeStore(
        ActionState? state,
        IReadOnlyDictionary<Guid, KeyUse> keys) : IRequestActionStore, IRequestActionSession
    {
        public static readonly IReadOnlyList<CancelReasonView> Reasons = [new("duplicate-request", "Duplicate request", false), new("other", "Other", true)];

        public bool Began { get; private set; }

        public bool BeganAsApprover { get; private set; }

        public (RequestCancellation Cancellation, OutboxEvent Outbox)? Cancelled { get; private set; }

        public ActionState State => state!;

        public Task<IRequestActionSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            BeganAsApprover = viewerCanApprove;
            return Task.FromResult<IRequestActionSession?>(state?.Id == requestId ? this : null);
        }

        public Task<bool> CanOpenAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(state?.Id == requestId);

        public Task<IReadOnlyList<CancelReasonView>> CancelReasonsAsync(CancellationToken cancellationToken) => Task.FromResult(Reasons);

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<bool> CancelReasonActiveAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(code is "no-longer-required" or "other");

        public Task<uint> CommitCancelAsync(RequestCancellation cancellation, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Cancelled = (cancellation, outbox);
            return Task.FromResult(state!.Version + 1);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FakePermissions(params string[] granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }
}
