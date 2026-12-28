using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;


namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Approve and reject (medical-request-detail.md, section 9.3): the checks, their order, and what is saved.</summary>
public sealed class RequestDecisionServiceTests
{
    private const int RequestId = 1924;
    private const int Submitter = 7;
    private const int Approver = 9;
    private const string KeyText = "3f0c8a52-9d1e-4b7a-a2f4-5c6d7e8f9a01";
    private static readonly Guid Key = Guid.Parse(KeyText);
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 2, 15, 0, TimeSpan.Zero);

    private static DecisionState Pending(uint version = 41) =>
        new(RequestId, MedicalRequestStage.PendingApproval, version, Submitter, ClientId: 3, CrewMemberId: 458);

    private static (RequestDecisionService Service, FakeStore Store) Service(
        DecisionState? state, int userId = Approver, bool canApprove = true, IReadOnlyDictionary<Guid, MedicalRequestStage>? keys = null)
    {
        var store = new FakeStore(state, keys ?? new Dictionary<Guid, MedicalRequestStage>());
        var clock = new ClinicScheduleTestData.FixedClock(Now);
        var permissions = new FakePermissions(canApprove ? [Permissions.MedicalRequestsApprove] : []);
        return (new RequestDecisionService(store, new FakeUser(userId), permissions, clock), store);
    }

    [Fact]
    public async Task Approve_CommitsTheDecision_WithItsOutboxEvent()
    {
        var (service, store) = Service(Pending());

        var result = await service.ApproveAsync(RequestId, new ApproveInput(41, "  Fit to proceed. "), KeyText, CancellationToken.None);

        Assert.Equal(DecideOutcome.Decided, result.Outcome);
        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Approved, 42), result.Result);
        Assert.Equal(new DecisionDetails(RequestDecision.Approve, Approver, Now, "Fit to proceed.", Key), store.Committed!.Value.Details);
        var outbox = store.Committed.Value.Outbox;
        Assert.Equal((MedicalRequestApprovedEvent.Type, 1), (outbox.Type, outbox.PayloadVersion));
        Assert.Equal(
            new MedicalRequestApprovedEvent(RequestId, 3, 458, Approver, Now),
            JsonSerializer.Deserialize<MedicalRequestApprovedEvent>(outbox.Payload, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.DoesNotContain("Fit to proceed", outbox.Payload);
    }

    [Fact]
    public async Task Reject_CommitsTheReason_AndARejectedEvent()
    {
        var (service, store) = Service(Pending());

        var result = await service.RejectAsync(RequestId, new RejectInput(41, "Wrong purpose."), KeyText, CancellationToken.None);

        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Rejected, 42), result.Result);
        Assert.Equal("Wrong purpose.", store.Committed!.Value.Details.Text);
        Assert.Equal(MedicalRequestRejectedEvent.Type, store.Committed.Value.Outbox.Type);
        Assert.DoesNotContain("Wrong purpose", store.Committed.Value.Outbox.Payload);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task AMissingOrMalformedKey_IsRefused_BeforeAnythingIsRead(string? key)
    {
        var (service, store) = Service(Pending());

        var result = await service.ApproveAsync(RequestId, new ApproveInput(41, null), key, CancellationToken.None);

        Assert.Equal((DecideOutcome.Invalid, DecisionCodes.IdempotencyKey), (result.Outcome, result.Code));
        Assert.Contains(DecisionFields.IdempotencyKey, result.Errors!.Keys);
        Assert.False(store.Began);
    }

    [Fact]
    public async Task TheFields_AreChecked_BeforeTheRowIsLocked()
    {
        var (service, store) = Service(Pending());

        var noReason = await service.RejectAsync(RequestId, new RejectInput(41, "   "), KeyText, CancellationToken.None);
        var longReason = await service.RejectAsync(RequestId, new RejectInput(41, new string('x', 501)), KeyText, CancellationToken.None);
        var longNote = await service.ApproveAsync(RequestId, new ApproveInput(41, new string('x', 501)), KeyText, CancellationToken.None);
        var noVersion = await service.ApproveAsync(RequestId, new ApproveInput(null, null), KeyText, CancellationToken.None);

        Assert.Equal([RequestDecisionService.ReasonRequired], noReason.Errors![DecisionFields.Reason]);
        Assert.Equal([RequestDecisionService.TextTooLong], longReason.Errors![DecisionFields.Reason]);
        Assert.Equal([RequestDecisionService.TextTooLong], longNote.Errors![DecisionFields.Note]);
        Assert.Contains(DecisionFields.Version, noVersion.Errors!.Keys);
        Assert.All(new[] { noReason, longReason, longNote, noVersion }, r => Assert.Equal(DecideOutcome.Invalid, r.Outcome));
        Assert.False(store.Began);
    }

    [Fact]
    public async Task ARequestTheStoreDoesNotFind_IsNotFound()
    {
        var (service, _) = Service(null);

        Assert.Equal(DecideOutcome.NotFound, (await service.ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task WithoutTheApprovePermission_NothingIsRead()
    {
        var (service, store) = Service(Pending(), canApprove: false);

        Assert.Equal(DecideOutcome.Forbidden, (await service.ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None)).Outcome);
        Assert.False(store.Began);
    }

    [Fact]
    public async Task TheSubmitter_IsRefused_WithAnAuditDetail()
    {
        var (service, store) = Service(Pending(), userId: Submitter);

        var result = await service.ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal((DecideOutcome.OwnRequest, DecisionCodes.OwnRequest), (result.Outcome, result.Code));
        Assert.Equal("request 1924: approve refused, own-request", result.Refusal);
        Assert.Null(store.Committed);
    }

    [Fact]
    public async Task ARequestNoLongerPending_IsAConflict_WithItsStatus()
    {
        var (service, store) = Service(Pending() with { Stage = MedicalRequestStage.Approved });

        var result = await service.RejectAsync(RequestId, new RejectInput(41, "Late."), KeyText, CancellationToken.None);

        Assert.Equal((DecideOutcome.NotPendingApproval, DecisionCodes.NotPendingApproval, MedicalRequestStage.Approved),
            (result.Outcome, result.Code, result.Status!.Value));
        Assert.Null(store.Committed);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task AClosedRequest_IsRequestClosed_WithItsStatus(MedicalRequestStage stage)
    {
        var (service, store) = Service(Pending() with { Stage = stage });

        var approved = await service.ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None);
        var rejected = await service.RejectAsync(RequestId, new RejectInput(41, "Late."), KeyText, CancellationToken.None);

        Assert.Equal((DecideOutcome.NotPendingApproval, ClosedRequests.Code, stage), (approved.Outcome, approved.Code, approved.Status!.Value));
        Assert.Equal((DecideOutcome.NotPendingApproval, ClosedRequests.Code, stage), (rejected.Outcome, rejected.Code, rejected.Status!.Value));
        Assert.Null(store.Committed);
    }

    [Fact]
    public async Task AStaleVersion_IsAConflict()
    {
        var (service, store) = Service(Pending(version: 44));

        var result = await service.ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal((DecideOutcome.StaleVersion, DecisionCodes.StaleVersion), (result.Outcome, result.Code));
        Assert.Null(store.Committed);
    }

    [Fact]
    public async Task TheStatus_IsCheckedBeforeTheSubmitter_AndTheSubmitterBeforeTheVersion()
    {
        var notPending = await Service(Pending(version: 44) with { Stage = MedicalRequestStage.Approved }, userId: Submitter).Service
            .ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None);
        var ownAndStale = await Service(Pending(version: 44), userId: Submitter).Service
            .ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal(DecideOutcome.NotPendingApproval, notPending.Outcome);
        Assert.Equal(DecideOutcome.OwnRequest, ownAndStale.Outcome);
    }

    [Fact]
    public async Task AReplay_AnswersTheSameDecision_EvenAfterTheRequestMovedOn()
    {
        var approved = Pending(version: 42) with { Stage = MedicalRequestStage.Approved };
        var (service, store) = Service(approved, keys: new Dictionary<Guid, MedicalRequestStage> { [Key] = MedicalRequestStage.Approved });

        var result = await service.ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal(DecideOutcome.Replayed, result.Outcome);
        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Approved, 42), result.Result);
        Assert.Null(store.Committed);
    }

    [Fact]
    public async Task AKeyUsedForTheOtherDecision_IsAConflict()
    {
        var approved = Pending(version: 42) with { Stage = MedicalRequestStage.Approved };
        var (service, _) = Service(approved, keys: new Dictionary<Guid, MedicalRequestStage> { [Key] = MedicalRequestStage.Approved });

        var result = await service.RejectAsync(RequestId, new RejectInput(41, "Changed my mind."), KeyText, CancellationToken.None);

        Assert.Equal((DecideOutcome.KeyReused, DecisionCodes.IdempotencyKeyReused), (result.Outcome, result.Code));
    }

    [Fact]
    public async Task Approve_WithAnUnverifiedNeededDocument_IsRefused_WithWhatIsMissing()
    {
        var (service, store) = Service(Pending());
        store.Unverified = [new UnverifiedRequirement("Valid ID", UnverifiedStates.Rejected), new UnverifiedRequirement("Request Form (PEME)", UnverifiedStates.Missing)];

        var result = await service.ApproveAsync(RequestId, new ApproveInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal((DecideOutcome.DocumentsNotVerified, DecisionCodes.DocumentsNotVerified), (result.Outcome, result.Code));
        Assert.Equal(store.Unverified, result.Missing);
        Assert.Null(store.Committed);
    }

    [Fact]
    public async Task Reject_IsNotBlocked_ByUnverifiedDocuments()
    {
        var (service, store) = Service(Pending());
        store.Unverified = [new UnverifiedRequirement("Valid ID", UnverifiedStates.PendingReview)];

        var result = await service.RejectAsync(RequestId, new RejectInput(41, "Wrong purpose."), KeyText, CancellationToken.None);

        Assert.Equal(DecideOutcome.Decided, result.Outcome);
    }

    [Fact]
    public async Task TheVersion_IsCheckedBefore_TheDocuments()
    {
        var (service, store) = Service(Pending());
        store.Unverified = [new UnverifiedRequirement("Valid ID", UnverifiedStates.PendingReview)];

        var result = await service.ApproveAsync(RequestId, new ApproveInput(40, null), KeyText, CancellationToken.None);

        Assert.Equal(DecideOutcome.StaleVersion, result.Outcome);
    }

    [Fact]
    public async Task WhileAClarificationWaits_NeitherDecisionIsPossible_WhateverTheVersion()
    {
        var (service, store) = Service(Pending());
        store.ClarificationWaits = true;

        var approved = await service.ApproveAsync(RequestId, new ApproveInput(40, null), KeyText, CancellationToken.None);
        var rejected = await service.RejectAsync(RequestId, new RejectInput(41, "Not needed"), KeyText, CancellationToken.None);

        Assert.Equal((DecideOutcome.ClarificationOpen, "clarification-open"), (approved.Outcome, approved.Code));
        Assert.Equal((DecideOutcome.ClarificationOpen, "clarification-open"), (rejected.Outcome, rejected.Code));
        Assert.Null(store.Committed);
    }

    private sealed class FakeStore(DecisionState? state, IReadOnlyDictionary<Guid, MedicalRequestStage> keys) : IRequestDecisionStore, IRequestDecisionSession
    {
        public bool Began { get; private set; }

        public (DecisionDetails Details, OutboxEvent Outbox)? Committed { get; private set; }

        public DecisionState State => state!;

        public Task<IRequestDecisionSession?> BeginAsync(int requestId, int viewerUserId, CancellationToken cancellationToken)
        {
            Began = true;
            return Task.FromResult<IRequestDecisionSession?>(state?.Id == requestId ? this : null);
        }

        public Task<MedicalRequestStage?> StatusDecidedByAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(keys.TryGetValue(idempotencyKey, out var status) ? status : (MedicalRequestStage?)null);

        public IReadOnlyList<UnverifiedRequirement> Unverified { get; set; } = [];

        public Task<IReadOnlyList<UnverifiedRequirement>> UnverifiedDocumentsAsync(CancellationToken cancellationToken) => Task.FromResult(Unverified);

        public bool ClarificationWaits { get; set; }

        public Task<bool> ClarificationOpenAsync(CancellationToken cancellationToken) => Task.FromResult(ClarificationWaits);

        public Task<uint> CommitAsync(DecisionDetails details, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Committed = (details, outbox);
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
