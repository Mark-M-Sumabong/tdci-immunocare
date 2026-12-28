using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.Approvals.ApprovalsTestData;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>
/// Bulk decisions (Part 3, decision 4), over the real decision service: its rules on one's own request, the version, the
/// documents and who comes first must hold here too.
/// </summary>
public sealed class BulkDecisionTests
{
    private const string Key = "3f0c8a52-9d1e-4b7a-a2f4-5c6d7e8f9a01";

    private static BulkDecisionInput Input(string action, string? reason, params int[] ids) => new(action, [.. ids.Select(id => new BulkDecisionItem(id, 41))], reason);

    private static Task<BulkDecisionAnswer> Decide(World world, BulkDecisionInput input, int user = ApproverId, string? key = Key, bool canApprove = true) =>
        new BulkDecisionService(
            new RequestDecisionService(
                world, new User(user), new Granted(canApprove ? [Permissions.MedicalRequestsApprove] : []), new Clock(Now)),
            world.For(user, canApprove)).DecideAsync(input, key, CancellationToken.None);

    private static (int, BulkItemOutcome, string?)[] Shown(BulkDecisionAnswer answer) => [.. answer.View!.Results.Select(r => (r.RequestId, r.Outcome, r.Code))];

    [Fact]
    public async Task Approve_SkipsWhatIsntEligible_AndDecidesTheRest()
    {
        var world = new World(1, 2, 3, 4);
        world.NotPassing.Add(2);
        world.States[3] = world.States[3] with { Submitter = ApproverId };
        world.States.Remove(4);

        var answer = await Decide(world, Input("approve", null, 1, 2, 3, 4));

        Assert.Equal(
            [
                (1, BulkItemOutcome.Decided, null),
                (2, BulkItemOutcome.Skipped, BulkCodes.ChecklistNotPassed),
                (3, BulkItemOutcome.Skipped, DecisionCodes.OwnRequest),
                (4, BulkItemOutcome.Failed, BulkCodes.NotFound),
            ],
            Shown(answer));
        Assert.Equal(new BulkCounts(1, 2, 1), answer.View!.Counts);
        Assert.Equal([1], world.Commits.Select(c => c.RequestId));
        Assert.Equal("bulk approve: 1 decided, 2 skipped, 1 failed", answer.Detail);
        Assert.Equal("request 3: approve refused, own-request", answer.View.Results[2].Refusal);
    }

    [Fact]
    public async Task EachItem_IsItsOwnDecision_WithItsOwnKeyAndEvent()
    {
        var world = new World(1, 2);

        await Decide(world, Input("approve", null, 1, 2));

        Assert.Equal(2, world.Commits.Select(c => c.Details.IdempotencyKey).Distinct().Count());
        Assert.All(world.Commits, c => Assert.Equal((ApproverId, MedicalRequestApprovedEvent.Type), (c.Details.DecidedBy, c.Outbox.Type)));
    }

    [Fact]
    public async Task Reject_NeedsNoPassingChecklist_AndGivesEveryItemTheReason()
    {
        var world = new World(1, 2);
        world.NotPassing.Add(1);

        var answer = await Decide(world, Input("reject", "  Wrong purpose. ", 1, 2));

        Assert.All(answer.View!.Results, r => Assert.Equal(BulkItemOutcome.Decided, r.Outcome));
        Assert.All(world.Commits, c => Assert.Equal((RequestDecision.Reject, "Wrong purpose."), (c.Details.Decision, c.Details.Text)));
        Assert.DoesNotContain("purpose", answer.Detail);
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task NobodyDecidesTheirOwn_InBulkEither(string action)
    {
        var world = new World(1);

        var answer = await Decide(world, Input(action, "No.", 1), user: Requester);

        Assert.Equal([(1, BulkItemOutcome.Skipped, DecisionCodes.OwnRequest)], Shown(answer));
        Assert.Empty(world.Commits);
    }

    [Fact]
    public async Task TheFirstDecisionWins_AndTheSecondIsToldWhose()
    {
        var world = new World(1);
        await Decide(world, Input("approve", null, 1), user: 11);

        var second = await Decide(world, Input("reject", "No.", 1), key: Guid.NewGuid().ToString("D"));

        var result = Assert.Single(second.View!.Results);
        Assert.Equal((BulkItemOutcome.Failed, BulkCodes.AlreadyDecided, "User 11"), (result.Outcome, result.Code, result.DecidedBy));
        Assert.Single(world.Commits);
    }

    [Fact]
    public async Task ARequestCancelledMeanwhile_IsntCalledDecided()
    {
        var world = new World(1);
        world.States[1] = world.States[1] with { Stage = MedicalRequestStage.Cancelled };

        Assert.Equal([(1, BulkItemOutcome.Failed, ClosedRequests.Code)], Shown(await Decide(world, Input("approve", null, 1))));
    }

    [Fact]
    public async Task SendingItAgain_FindsTheDecisions_AndMakesNoNewOnes()
    {
        var world = new World(1, 2);
        await Decide(world, Input("approve", null, 1, 2));

        var again = await Decide(world, Input("approve", null, 1, 2));

        Assert.All(again.View!.Results, r => Assert.Equal(BulkItemOutcome.Decided, r.Outcome));
        Assert.Equal(2, world.Commits.Count);
    }

    [Fact]
    public async Task AStaleVersion_IsNotApproved_OnAChecklistOfAnotherVersion()
    {
        var world = new World(1);
        world.States[1] = world.States[1] with { Version = 42 };

        Assert.Equal([(1, BulkItemOutcome.Failed, DecisionCodes.StaleVersion)], Shown(await Decide(world, Input("approve", null, 1))));
        Assert.Equal([(1, BulkItemOutcome.Failed, DecisionCodes.StaleVersion)], Shown(await Decide(world, Input("reject", "No.", 1))));
        Assert.Empty(world.Commits);
    }

    [Fact]
    public async Task ADocumentThatStoppedBeingVerified_StillStopsTheApproval()
    {
        var world = new World(1) { Unverified = [new UnverifiedRequirement("Valid ID", UnverifiedStates.Missing)] };

        Assert.Equal([(1, BulkItemOutcome.Failed, DecisionCodes.DocumentsNotVerified)], Shown(await Decide(world, Input("approve", null, 1))));
    }

    [Fact]
    public async Task AnItemThatBreaks_DoesntHideTheOthers()
    {
        var answer = await Decide(new World(1, 2, 3) { Broken = 2 }, Input("approve", null, 1, 2, 3));

        Assert.Equal([(1, BulkItemOutcome.Decided, null), (2, BulkItemOutcome.Failed, BulkCodes.Unexpected), (3, BulkItemOutcome.Decided, null)], Shown(answer));
        Assert.NotNull(answer.View!.Results[1].Error);
    }

    [Fact]
    public async Task WithoutTheApprovePermission_NothingIsDecided()
    {
        var world = new World(1);

        Assert.Equal([(1, BulkItemOutcome.Skipped, BulkCodes.NotApprover)], Shown(await Decide(world, Input("approve", null, 1), canApprove: false)));
        Assert.Empty(world.Commits);
    }

    [Fact]
    public async Task ABadAction_DecidesNothing()
    {
        var world = new World([.. Enumerable.Range(1, 26)]);
        async Task Refused(string field, BulkDecisionInput input, string? code = null, string? key = Key)
        {
            var answer = await Decide(world, input, key: key);
            Assert.Null(answer.View);
            Assert.Equal([field], answer.Errors!.Keys);
            Assert.Equal(code, answer.Code);
        }

        await Refused("action", Input("clarify", null, 1));
        await Refused("items", Input("approve", null));
        await Refused("items", Input("approve", null, [.. Enumerable.Range(1, 26)]), BulkCodes.TooManyItems);
        await Refused("items", Input("approve", null, 1, 1));
        await Refused("items", new BulkDecisionInput("approve", [new BulkDecisionItem(1, null)], null));
        await Refused("reason", Input("reject", " ", 1));
        await Refused("reason", Input("reject", new string('x', 501), 1));
        await Refused("idempotencyKey", Input("approve", null, 1), DecisionCodes.IdempotencyKey, key: "x");
        Assert.Empty(world.Commits);
        Assert.Equal(25, (await Decide(world, Input("approve", null, [.. Enumerable.Range(1, 25)]))).View!.Counts.Decided);
    }

    [Fact]
    public void AnItemsKey_DependsOnTheActionAndTheRequest_AndIsAlwaysTheSame()
    {
        var key = Guid.Parse(Key);

        Assert.Equal(BulkDecisionService.ItemKey(key, "approve", 1), BulkDecisionService.ItemKey(key, "approve", 1));
        Assert.Equal(
            4,
            new[]
            {
                BulkDecisionService.ItemKey(key, "approve", 1), BulkDecisionService.ItemKey(key, "approve", 2),
                BulkDecisionService.ItemKey(key, "reject", 1), BulkDecisionService.ItemKey(Guid.NewGuid(), "approve", 1),
            }.Distinct().Count());
    }

    [Theory]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task ARequestWithAnOpenClarification_IsSkipped(string action)
    {
        var world = new World(1, 2);
        world.ClarificationWaits.Add(1);

        var answer = await Decide(world, Input(action, action == "reject" ? "Not needed" : null, 1, 2));

        Assert.Equal(
            [(1, BulkItemOutcome.Skipped, "clarification-open"), (2, BulkItemOutcome.Decided, null)],
            Shown(answer));
    }

    /// <summary>The requests, as the decision store and the summaries see them.</summary>
    private sealed class World : IRequestDecisionStore
    {
        public World(params int[] ids) =>
            States = ids.ToDictionary(id => id, id => new DecisionState(id, MedicalRequestStage.PendingApproval, 41, Requester, ClientId: 1, CrewMemberId: 400 + id));

        public Dictionary<int, DecisionState> States { get; }

        public int? Broken { get; init; }

        public HashSet<int> NotPassing { get; } = [];

        public HashSet<int> ClarificationWaits { get; } = [];

        public IReadOnlyList<UnverifiedRequirement> Unverified { get; init; } = [];

        public List<(int RequestId, DecisionDetails Details, OutboxEvent Outbox)> Commits { get; } = [];

        public IApprovalSummaries For(int user, bool canApprove) => new Summaries(this, MayApprove with { UserId = user, CanApprove = canApprove });

        public Task<IRequestDecisionSession?> BeginAsync(int requestId, int viewerUserId, CancellationToken cancellationToken) =>
            Task.FromResult<IRequestDecisionSession?>(States.TryGetValue(requestId, out var state) ? new Session(this, state) : null);

        private RequestDecisionFact? Decision(int requestId) =>
            Commits.Where(c => c.RequestId == requestId)
                .Select(c => new RequestDecisionFact(c.Details.Decision == RequestDecision.Approve, c.Details.DecidedAt, c.Details.DecidedBy, $"User {c.Details.DecidedBy}"))
                .FirstOrDefault();

        private sealed class Summaries(World world, Application.Tracking.RequestScopeViewer viewer) : IApprovalSummaries
        {
            public Task<ApprovalInfoAnswer?> InfoAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

            public Task<ApprovalSummaryAnswer> GetAsync(int requestId, CancellationToken cancellationToken)
            {
                if (requestId == world.Broken)
                {
                    throw new InvalidOperationException("Broken.");
                }

                if (!world.States.TryGetValue(requestId, out var state))
                {
                    return Task.FromResult(new ApprovalSummaryAnswer(ApprovalSummaryOutcome.NotFound));
                }

                if (!ApprovalWorklist.CanDecide(state.Stage, state.Submitter, viewer))
                {
                    return Task.FromResult(new ApprovalSummaryAnswer(ApprovalSummaryOutcome.NotForViewer));
                }

                List<ApprovalCheckView> checks = world.NotPassing.Contains(requestId)
                    ? [new(ApprovalCheckKeys.Coverage, ApprovalCheckState.Warning, ApprovalCheckReasons.CoverageNotSet)]
                    : [];
                return Task.FromResult(new ApprovalSummaryAnswer(
                    ApprovalSummaryOutcome.Found, new ApprovalSummaryView(requestId, state.Version, checks, ApprovalSummaryRules.Suggest(checks))));
            }
        }

        private sealed class Session(World world, DecisionState state) : IRequestDecisionSession
        {
            public DecisionState State => state;

            public Task<MedicalRequestStage?> StatusDecidedByAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
                Task.FromResult(world.Commits.Where(c => c.RequestId == state.Id && c.Details.IdempotencyKey == idempotencyKey)
                    .Select(c => (MedicalRequestStage?)Stage(c.Details)).FirstOrDefault());

            public Task<IReadOnlyList<UnverifiedRequirement>> UnverifiedDocumentsAsync(CancellationToken cancellationToken) => Task.FromResult(world.Unverified);

            public Task<bool> ClarificationOpenAsync(CancellationToken cancellationToken) => Task.FromResult(world.ClarificationWaits.Contains(state.Id));

            public Task<uint> CommitAsync(DecisionDetails details, OutboxEvent outbox, CancellationToken cancellationToken)
            {
                world.Commits.Add((state.Id, details, outbox));
                world.States[state.Id] = state with { Stage = Stage(details), Version = state.Version + 1 };
                return Task.FromResult(state.Version + 1);
            }

            public Task<RequestDecisionFact?> EarlierDecisionAsync(CancellationToken cancellationToken) => Task.FromResult(world.Decision(state.Id));

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;

            private static MedicalRequestStage Stage(DecisionDetails details) =>
                details.Decision == RequestDecision.Approve ? MedicalRequestStage.Approved : MedicalRequestStage.Rejected;
        }
    }
}
