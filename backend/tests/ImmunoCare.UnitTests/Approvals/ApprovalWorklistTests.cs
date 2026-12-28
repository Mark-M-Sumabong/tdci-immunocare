using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.Domain.Medical.MedicalRequestPriority;
using static ImmunoCare.UnitTests.Approvals.ApprovalsTestData;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>What the Approvals queue lists, for whom and in which order (Part 3, decisions 1 and 2).</summary>
public sealed class ApprovalWorklistTests
{
    private static readonly Dictionary<int, MedicalRequestPriority> NoChanges = [];

    private static IReadOnlyList<WorklistEntry> Pending(
        RequestScopeViewer viewer, IEnumerable<PendingRequestFact> requests, ApprovalsSort sort = ApprovalsSort.Priority) =>
        ApprovalWorklist.Pending(viewer, requests, [], NoChanges, sort, Calendar, Now);

    // Who may decide.

    [Fact]
    public void Pending_HoldsOnlyWhatTheUserCanDecide()
    {
        PendingRequestFact[] requests = [Request(1), Request(2, submitter: ApproverId), Request(3, stage: MedicalRequestStage.Approved), Request(4, submitter: null)];

        Assert.Equal([1, 4], Pending(MayApprove, requests).Select(p => p.RequestId));
        Assert.Empty(Pending(MayNot, requests));
    }

    // The order.

    [Fact]
    public void ByPriority_CriticalThenUrgentThenStandard_ThenTheEarliestDue()
    {
        PendingRequestFact[] requests =
        [
            Request(1, Standard, At(12, 22, 9)),
            Request(2, Urgent, At(12, 28, 9)),
            Request(3, Critical, At(12, 29, 9)),
            Request(4, Urgent, At(12, 24, 9)),
            Request(6, Urgent, At(12, 24, 9)),
        ];

        Assert.Equal([3, 4, 6, 2, 1], Pending(MayApprove, requests).Select(p => p.RequestId));
        Assert.Equal([1, 4, 6, 2, 3], Pending(MayApprove, requests, ApprovalsSort.Due).Select(p => p.RequestId));
        Assert.Equal([3, 2, 4, 6, 1], Pending(MayApprove, requests, ApprovalsSort.Submitted).Select(p => p.RequestId));
    }

    [Fact]
    public void ARequestWaitingForAnAnswer_ComesAfterThoseThatNeedTheApprover()
    {
        PendingRequestFact[] requests = [Request(1, Urgent, At(12, 24, 9), paused: new PausedInterval(At(12, 24, 10), null)), Request(2, Urgent), Request(3)];

        Assert.Equal([2, 1, 3], Pending(MayApprove, requests).Select(p => p.RequestId));
    }

    // Rows.

    [Fact]
    public void TheStatus_FollowsTheDecision_WhateverHappenedLater()
    {
        var approved = new RequestDecisionFact(true, At(12, 28, 16), ApproverId, "Test Medical Officer");

        Assert.Equal(ApprovalItemStatus.Pending, ApprovalWorklist.StatusOf(Row(1)));
        Assert.Equal(ApprovalItemStatus.ClarificationRequested, ApprovalWorklist.StatusOf(Row(1) with { Clarification = ClarificationState.Open }));
        Assert.Equal(ApprovalItemStatus.Revised, ApprovalWorklist.StatusOf(Row(1) with { Clarification = ClarificationState.Answered }));
        Assert.Equal(ApprovalItemStatus.Approved, ApprovalWorklist.StatusOf(Row(1, MedicalRequestStage.Cancelled) with { Decision = approved }));
        Assert.Equal(ApprovalItemStatus.Rejected, ApprovalWorklist.StatusOf(Row(1, MedicalRequestStage.Rejected) with { Decision = approved with { Approved = false } }));
        Assert.Equal(ApprovalItemStatus.Cancelled, ApprovalWorklist.StatusOf(Row(1, MedicalRequestStage.Cancelled)));

        // Older requests have no recorded decision.
        Assert.Equal(ApprovalItemStatus.Rejected, ApprovalWorklist.StatusOf(Row(1, MedicalRequestStage.Rejected)));
        Assert.Equal(ApprovalItemStatus.Approved, ApprovalWorklist.StatusOf(Row(1, MedicalRequestStage.Scheduled)));
    }

    [Fact]
    public void TheActions_AreTheViewersOwn()
    {
        IReadOnlyList<string> Actions(ApprovalRequestRow row, RequestScopeViewer? viewer = null, bool canEscalate = true) =>
            ApprovalWorklist.Request(row, viewer ?? MayApprove, canEscalate, Calendar, Now).AllowedActions;

        Assert.Equal(["approve", "reject", "escalate"], Actions(Row(1)));
        Assert.Equal(["approve", "reject"], Actions(Row(1), canEscalate: false));
        Assert.Equal(["approve", "reject"], Actions(Row(1) with { EscalationOpen = true }));
        Assert.Equal(["escalate"], Actions(Row(1, submitter: ApproverId)));
        Assert.Equal(["escalate"], Actions(Row(1), MayNot));
        Assert.Equal(["escalate"], Actions(Row(1) with { Clarification = ClarificationState.Open }));

        // Someone who only reads the request, through their team, can do nothing with it.
        Assert.Empty(Actions(Row(1) with { Access = RequestAccess.Read }, MayNot));
        Assert.Empty(Actions(Row(1, MedicalRequestStage.Completed)));
    }

    [Fact]
    public void ADecidedRequest_ShowsWhoAndWhen_AndNoTimeLeft()
    {
        var row = Row(1, MedicalRequestStage.Approved) with { Decision = new RequestDecisionFact(true, At(12, 28, 16), ApproverId, "Test Medical Officer") };

        var item = ApprovalWorklist.Request(row, MayApprove, false, Calendar, Now);

        Assert.Equal(("Test Medical Officer", At(12, 28, 16), null), (item.DecidedByName, item.DecidedAt, item.Time));
        Assert.Equal("request-1", item.ItemKey);
    }

    // The parameters.

    [Fact]
    public void TheParameters_HaveDefaults()
    {
        var query = ApprovalsListQuery.Create(new ApprovalsListInput(), new FieldErrors())!;

        Assert.Equal((ApprovalsTab.Pending, ApprovalsSort.Priority, 1, 10), (query.Tab, query.Sort, query.Page, query.PageSize));
        Assert.Equal(ApprovalsSort.Decided, ApprovalsListQuery.Create(new ApprovalsListInput { Tab = "approved" }, new FieldErrors())!.Sort);
    }

    [Fact]
    public void ThePriorityFilter_TakesOneOrTheUrgentTilesGroup()
    {
        IReadOnlyList<MedicalRequestPriority>? Of(string value) =>
            ApprovalsListQuery.Create(new ApprovalsListInput { Priority = value }, new FieldErrors())!.Filter.Priorities;

        Assert.Equal([Critical], Of("critical"));
        Assert.Equal([Urgent, Critical], Of("urgent-or-critical"));
    }

    [Theory]
    [InlineData("tab", "mine")]
    [InlineData("tab", "1")]
    [InlineData("priority", "high")]
    [InlineData("sort", "decided")] // not in Pending
    [InlineData("sort", "name")]
    [InlineData("q", "a")]
    public void AWrongParameter_IsAFieldError(string field, string value)
    {
        var errors = new FieldErrors();
        var input = field switch
        {
            "tab" => new ApprovalsListInput { Tab = value },
            "priority" => new ApprovalsListInput { Priority = value },
            "sort" => new ApprovalsListInput { Sort = value },
            _ => new ApprovalsListInput { Q = value },
        };

        Assert.Null(ApprovalsListQuery.Create(input, errors));
        Assert.True(errors.Has(field));
    }

    [Fact]
    public void ReversedDates_AndSizesOutOfRange_AreFieldErrors()
    {
        var errors = new FieldErrors();

        Assert.Null(ApprovalsListQuery.Create(
            new ApprovalsListInput { From = new DateOnly(2026, 12, 2), To = new DateOnly(2026, 12, 1), Page = 0, PageSize = 51 }, errors));
        Assert.Equal(["from", "page", "pageSize"], errors.ToDictionary().Keys.Order());
    }

    // The service: new requests and change steps in one list.

    private static ApprovalWorklistService Service(FakeStore store, ApprovalQueueFact[] changes, int user = ApproverId, params string[] granted) =>
        new(store, new FakeChanges(changes), new Calendars(), new Client(), new User(user), new Granted(granted), new Clock(Now));

    [Fact]
    public async Task TheQueue_JoinsNewRequestsAndTheUsersChangeSteps_AndNamesEach()
    {
        var store = new FakeStore([Request(1), Request(2, Urgent)], [Row(1), Row(2), Row(3)]);
        var service = Service(
            store,
            [Change(50, 3, At(12, 29, 9)), Change(51, 3, At(12, 29, 9), submitter: ApproverId), Change(52, 3, At(12, 29, 9), role: SystemRoles.ManningManager)],
            granted: Permissions.MedicalRequestsApprove);

        var answer = await service.ListAsync(new ApprovalsListInput(), CancellationToken.None);

        // The Standard change is due Tuesday 17:00, after request 1 (15:00). Its own steps and other roles' aren't there.
        Assert.Equal(["request-2", "request-1", "instance-50"], answer.View!.Items.Select(i => i.ItemKey));
        Assert.Equal((3, 3), (answer.View.Total, answer.View.Counts.Pending));
        var change = answer.View.Items[2];
        Assert.Equal((ApprovalItemKind.Reschedule, 1050, 1), (change.Kind, change.ChangeRequestId!.Value, change.Level!.Value));
        Assert.Equal(["open-change"], change.AllowedActions);
        Assert.Equal(7 * 60, change.Time!.Minutes);
        Assert.Equal([401, 402, 403], answer.CrewMemberIds!);
        Assert.Equal("approvals queue, pending, page 1: 3 items", answer.Detail);
    }

    [Fact]
    public async Task WithoutTheApprovePermission_OnlyTheChangeStepsAreThere()
    {
        var service = Service(new FakeStore([Request(1)], [Row(1), Row(3)]), [Change(50, 3, At(12, 29, 9))]);

        var answer = await service.ListAsync(new ApprovalsListInput(), CancellationToken.None);

        Assert.Equal(["instance-50"], answer.View!.Items.Select(i => i.ItemKey));
    }

    [Fact]
    public async Task Pages_AreCutAfterTheTwoSourcesAreJoined()
    {
        var store = new FakeStore([.. Enumerable.Range(1, 12).Select(i => Request(i))], [.. Enumerable.Range(1, 12).Select(i => Row(i))]);
        var service = Service(store, [], granted: Permissions.MedicalRequestsApprove);

        var answer = await service.ListAsync(new ApprovalsListInput { Page = 2 }, CancellationToken.None);

        Assert.Equal([11, 12], answer.View!.Items.Select(i => i.RequestId));
        Assert.Equal(12, answer.View.Total);
        Assert.Equal([11, 12], store.RowsAsked);
    }

    [Fact]
    public async Task AScopedTab_ShowsTheStoresPage_WithTheSamePendingCount()
    {
        var store = new FakeStore([Request(1)], [Row(8, MedicalRequestStage.Approved), Row(9, MedicalRequestStage.Approved)]) { Page = ([9, 8], 31) };
        var service = Service(store, [], granted: Permissions.MedicalRequestsApprove);

        var answer = await service.ListAsync(new ApprovalsListInput { Tab = "approved", Q = "aquino" }, CancellationToken.None);

        Assert.Equal([9, 8], answer.View!.Items.Select(i => i.RequestId));
        Assert.Equal((31, 1, 4), (answer.View.Total, answer.View.Counts.Pending, answer.View.Counts.Approved));

        // What was searched for is never in the log's detail.
        Assert.Equal("approvals queue, approved, page 1, searched: 2 items", answer.Detail);
    }

    [Fact]
    public async Task ARowTheStoreRefuses_IsLeftOut()
    {
        var service = Service(new FakeStore([Request(1), Request(2)], [Row(2)]), [], granted: Permissions.MedicalRequestsApprove);

        Assert.Equal([2], (await service.ListAsync(new ApprovalsListInput(), CancellationToken.None)).View!.Items.Select(i => i.RequestId));
    }

    [Fact]
    public async Task TheDateRange_IsOnTheChangesOwnSubmission()
    {
        var service = Service(new FakeStore([], [Row(3), Row(4)]), [Change(50, 3, At(12, 28, 9)), Change(51, 4, At(12, 29, 9))]);

        var answer = await service.ListAsync(new ApprovalsListInput { From = new DateOnly(2026, 12, 29) }, CancellationToken.None);

        Assert.Equal(["instance-51"], answer.View!.Items.Select(i => i.ItemKey));
    }

    private sealed class FakeStore(PendingRequestFact[] pending, ApprovalRequestRow[] rows) : IApprovalWorklistStore
    {
        public Task<ApprovalsFilterOptionsView> FilterOptionsAsync(RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public (IReadOnlyList<int> Ids, int Total) Page { get; init; } = ([], 0);

        public IReadOnlyCollection<int> RowsAsked { get; private set; } = [];

        public Task<IReadOnlyList<PendingRequestFact>> PendingAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PendingRequestFact>>(pending);

        public Task<IReadOnlyDictionary<int, MedicalRequestPriority>> PrioritiesAsync(
            IReadOnlyCollection<int> requestIds, ApprovalsFilter filter, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, MedicalRequestPriority>>(requestIds.ToDictionary(id => id, _ => Standard));

        public Task<(IReadOnlyList<int> Ids, int Total)> PageAsync(ApprovalsListQuery query, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult(Page);

        public Task<ApprovalsCounts> CountsAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult(new ApprovalsCounts(-1, 4, 0, 0, 5));

        public Task<IReadOnlyList<ApprovalRequestRow>> RowsAsync(IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken)
        {
            RowsAsked = requestIds;
            return Task.FromResult<IReadOnlyList<ApprovalRequestRow>>([.. rows.Where(r => requestIds.Contains(r.RequestId))]);
        }
    }

    private sealed class FakeChanges(ApprovalQueueFact[] facts) : IApprovalQueueStore
    {
        public Task<IReadOnlyList<ApprovalQueueFact>> PendingAsync(Approver approver, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApprovalQueueFact>>(facts);

        public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlySet<string>>(new HashSet<string> { SystemRoles.HrManager });

        public Task<IReadOnlyList<EscalationQueueFact>> EscalationsAsync(Approver approver, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ApprovalDecidedItem>> DecidedByAsync(int userId, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<WorkingCalendar> CalendarAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
