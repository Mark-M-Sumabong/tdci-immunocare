using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.Approvals.ApprovalsTestData;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>What the clarification screens read (medical-request-actions.md, Part 3, decisions 6, 8 and 10).</summary>
public sealed class ClarificationQueryTests
{
    private const int Officer = 21;
    private const int Coordinator = 22;
    private const int Outsider = 40;

    private static ClarificationFact Fact(
        int id,
        ClarificationStatus status,
        int askedBy = ApproverId,
        DateTimeOffset? due = null,
        DateTimeOffset? answered = null,
        MedicalRequestPriority priority = MedicalRequestPriority.Standard,
        params int[] recipients) => new(
            id, 100 + id, 3, status, 1, "other", "Other", askedBy, "Test Approver", recipients, Requester, priority,
            status == ClarificationStatus.Draft ? null : At(12, 28, 9),
            status == ClarificationStatus.Draft ? null : due ?? At(12, 29, 9),
            answered, null, At(12, 28, 9));

    // ---- The tabs ----

    [Fact]
    public void EachTab_HoldsWhatDecision6Says()
    {
        ClarificationFact[] facts =
        [
            Fact(1, ClarificationStatus.Draft),
            Fact(2, ClarificationStatus.Draft, askedBy: 10),
            Fact(3, ClarificationStatus.Open),
            Fact(4, ClarificationStatus.Open, askedBy: 10, recipients: Officer),
            Fact(5, ClarificationStatus.Answered, answered: At(12, 28, 12)),
        ];
        int[] In(ClarificationsTab tab, int user) => [.. ClarificationTabs.Of(tab, facts, user).Select(f => f.Id).Order()];

        // The approver who asked: their draft and their open one. The requester and a recipient: what they can answer.
        Assert.Equal([1, 3], In(ClarificationsTab.Clarification, ApproverId));
        Assert.Equal([3, 4], In(ClarificationsTab.Clarification, Requester));
        Assert.Equal([4], In(ClarificationsTab.Clarification, Officer));
        Assert.Empty(In(ClarificationsTab.Clarification, Outsider));

        // The scope is the store's; within it, these two are the same for everyone.
        Assert.Equal([3, 4], In(ClarificationsTab.PendingResponse, ApproverId));
        Assert.Equal([3, 4], In(ClarificationsTab.PendingResponse, Outsider));
        Assert.Equal([5], In(ClarificationsTab.Revised, ApproverId));
        Assert.Equal(new ClarificationsCounts(2, 2, 1), ClarificationTabs.Counts(facts, ApproverId));
    }

    [Fact]
    public void OverdueOnesComeFirst_DraftsLast_AndAnsweredOnesByPriority()
    {
        ClarificationFact[] open =
        [
            Fact(1, ClarificationStatus.Draft), Fact(2, ClarificationStatus.Open, due: At(12, 30, 9)),
            Fact(3, ClarificationStatus.Open, due: At(12, 28, 17)), Fact(4, ClarificationStatus.Open, due: At(12, 29, 12)),
        ];
        Assert.Equal([3, 4, 2, 1], ClarificationTabs.Of(ClarificationsTab.Clarification, open, ApproverId).Select(f => f.Id));

        ClarificationFact[] answered =
        [
            Fact(1, ClarificationStatus.Answered, answered: At(12, 28, 10)), Fact(2, ClarificationStatus.Answered, answered: At(12, 28, 9)),
            Fact(3, ClarificationStatus.Answered, answered: At(12, 28, 12), priority: MedicalRequestPriority.Critical),
        ];
        Assert.Equal([3, 2, 1], ClarificationTabs.Of(ClarificationsTab.Revised, answered, ApproverId).Select(f => f.Id));
    }

    [Theory]
    [InlineData(null, ClarificationsTab.Clarification)]
    [InlineData("pending-response", ClarificationsTab.PendingResponse)]
    [InlineData("Revised", ClarificationsTab.Revised)]
    public void TheTabs_AreReadByName(string? text, ClarificationsTab tab) =>
        Assert.Equal(tab, ClarificationsListQuery.Create(new ApprovalsListInput { Tab = text }, new FieldErrors())!.Tab);

    [Fact]
    public void ABadParameter_IsRefused()
    {
        var errors = new FieldErrors();

        Assert.Null(ClarificationsListQuery.Create(new ApprovalsListInput { Tab = "approved", Priority = "high", PageSize = 0 }, errors));
        Assert.Equal(["pageSize", "priority", "tab"], errors.ToDictionary().Keys.Order());
    }

    [Fact]
    public void TheActions_FollowWhoIsLooking()
    {
        IReadOnlyList<string> For(ClarificationFact fact, RequestScopeViewer viewer, bool canRespond = true) => ClarificationTabs.Item(
            fact, ApprovalWorklist.Request(Row(fact.RequestId), viewer, false, Calendar, Now), viewer, canRespond, Calendar, Now).AllowedActions;
        var open = Fact(3, ClarificationStatus.Open, recipients: Officer);

        Assert.Equal(["withdraw"], For(open, MayApprove));
        Assert.Equal(["respond"], For(open, MayNot with { UserId = Officer }));
        Assert.Equal(["respond"], For(open, MayApprove with { UserId = Requester }));
        Assert.Empty(For(open, MayNot with { UserId = Officer }, canRespond: false));
        Assert.Empty(For(open, MayNot with { UserId = Outsider }));
        Assert.Equal(["edit-draft"], For(Fact(1, ClarificationStatus.Draft), MayApprove));
        Assert.Empty(For(Fact(5, ClarificationStatus.Answered, answered: Now), MayApprove));
    }

    [Fact]
    public void AnAnsweredRequest_CanBeApprovedAndRejected_AndAnOpenOneCannot()
    {
        IReadOnlyList<string> Actions(ClarificationState? state) =>
            ApprovalWorklist.Request(Row(1) with { Clarification = state }, MayApprove, false, Calendar, Now).AllowedActions;

        Assert.Equal(["approve", "reject"], Actions(ClarificationState.Answered));
        Assert.Equal(Actions(null), Actions(ClarificationState.Answered));
        Assert.Empty(Actions(ClarificationState.Open));
    }

    [Fact]
    public async Task TheList_CountsEveryTab_AndReadsOnePageOfRequests()
    {
        var store = new Store
        {
            Facts = [Fact(1, ClarificationStatus.Open), Fact(2, ClarificationStatus.Open), Fact(3, ClarificationStatus.Open), Fact(4, ClarificationStatus.Answered, answered: Now)],
        };

        var answer = await Service(store, MayApprove.UserId).ListAsync(new ApprovalsListInput { Tab = "pending-response", PageSize = 2, Q = "Aquino" }, default);

        Assert.Equal([1, 2], answer.View!.Items.Select(i => i.ClarificationId));
        Assert.Equal((3, new ClarificationsCounts(3, 3, 1)), (answer.View.Total, answer.View.Counts));
        Assert.Equal([101, 102], store.RowsRead);
        Assert.Equal([501, 502], answer.CrewMemberIds!);
        Assert.Equal("clarifications, pending response, page 1, searched: 2 items", answer.Detail);
        Assert.True(answer.View.Items[0].Time!.Overdue);
        Assert.Null((await Service(store, null).ListAsync(new ApprovalsListInput(), default)).View);
    }

    // ---- The figures ----

    [Fact]
    public void TheFigures_CountAnswersInOfficeHours_AndMissedOnesAsLate()
    {
        var view = ClarificationsDashboardBuilder.Build(
            [
                new(At(12, 28, 9), At(12, 29, 9), At(12, 28, 11), At(12, 28, 12)), // in time, 2 h
                new(At(12, 28, 9), At(12, 28, 12), At(12, 28, 13), null), // late, 4 h
                new(At(12, 28, 9), At(12, 28, 17), null, null), // open and overdue: late
                new(At(12, 29, 9), At(12, 30, 9), null, null), // open, not due: doesn't count
                new(At(12, 28, 9), At(12, 29, 9), null, At(12, 28, 10)), // withdrawn before it was due: doesn't count
                new(At(12, 28, 9), At(12, 28, 10), null, At(12, 28, 11)), // withdrawn after it was due: late
                new(new DateTimeOffset(2026, 11, 2, 9, 0, 0, TimeSpan.FromHours(8)), new DateTimeOffset(2026, 11, 3, 9, 0, 0, TimeSpan.FromHours(8)),
                    new DateTimeOffset(2026, 11, 2, 10, 0, 0, TimeSpan.FromHours(8)), null), // before the window
            ],
            Calendar,
            Now);

        Assert.Equal((2, (int?)180, 2), (view.Open, view.AverageMinutes, view.Answered));
        Assert.Equal((4, (int?)25), (view.Counted, view.CompliancePercent));
        Assert.Equal(540, view.MinutesPerDay);
    }

    [Fact]
    public void AFigureWithoutData_IsNull_NotZero()
    {
        var view = ClarificationsDashboardBuilder.Build([], Calendar, Now);

        Assert.Equal((0, (int?)null, (int?)null), (view.Open, view.AverageMinutes, view.CompliancePercent));
    }

    // ---- One request ----

    [Fact]
    public void ARound_ShowsWhatChanged_OnlyOnceItIsAnswered()
    {
        var first = ClarificationRulesTests.Answered(At(12, 28, 9), At(12, 28, 12), id: 1);
        first.Close(ApproverId, At(12, 28, 13), ClarificationEnd.NewRound);
        var second = ClarificationRulesTests.Sent(At(12, 28, 13), round: 2, id: 2);
        var data = new RequestClarificationsData(
            new ClarifiableRequest(11, 1, MedicalRequestStage.PendingApproval, 5, Requester, 411, "IMC-REQ-11"),
            [first, second],
            null,
            new Dictionary<int, string> { [ApproverId] = "Test Approver", [Requester] = "Test Requester" },
            new Dictionary<string, string>(),
            [new("priority", At(12, 28, 10), "Standard", "Urgent"), new("priority", At(12, 28, 14), "Urgent", "Critical")],
            [new("Chest X-Ray", DocumentSensitivity.Clinical, At(12, 28, 10), false)],
            false);
        RequestClarificationsView View(RequestScopeViewer viewer) => ClarificationViews.Rounds(data, viewer, true, s => s == DocumentSensitivity.Standard, new(), Calendar, Now);

        var view = View(MayApprove);

        Assert.Equal([new RevisedFieldView("priority", "Standard", "Urgent")], view.Rounds[0].Changes!.Fields);
        Assert.Empty(view.Rounds[0].Changes!.Documents);
        Assert.Null(view.Rounds[1].Changes);
        Assert.Equal(["withdraw"], view.Rounds[1].AllowedActions);
        Assert.Empty(view.Rounds[0].AllowedActions);
        Assert.Equal("coverage-unclear", view.Rounds[0].ReasonName);
        Assert.Equal((1, false, "clarification-open", false), (view.RoundsLeft, view.CanAsk, view.CannotAskCode, view.SuggestEscalation));
        var requester = View(MayNot with { UserId = Requester });
        Assert.Equal(["respond"], requester.Rounds[1].AllowedActions);
        Assert.Null(requester.CannotAskCode);
    }

    [Fact]
    public void TheDialogsPeople_AreGrouped_AndTheRequesterIsPreselected()
    {
        var people = Options().People;
        var data = Options() with { Responsible = Officer };

        var view = ClarificationViews.Options(data, ApproverId, true, new(), Calendar, Now);

        Assert.Equal(
            [
                (Requester, ClarificationRecipientGroup.Requester, true), (Officer, ClarificationRecipientGroup.DeploymentOfficer, true),
                (Officer + 100, ClarificationRecipientGroup.DeploymentOfficer, false), (Coordinator, ClarificationRecipientGroup.ClinicCoordinator, false),
                (50, ClarificationRecipientGroup.Other, false),
            ],
            view.Recipients.Select(r => (r.UserId, r.Group, r.Preselected)));
        Assert.Equal(7, people.Count);
        Assert.Equal((WorkingHours.Add(Calendar, Now, 9), 1, 3, null), (view.DueAt, view.Round, view.RoundsLeft, view.CannotAskCode));

        // From Tuesday 10:00 to the end of Tuesday 5 January, without the holidays and the weekend: the rest of today and three days.
        Assert.Equal(3, view.TargetWorkingDays);
        Assert.Equal(0, ClarificationViews.Options(data with { TargetCompletion = new DateOnly(2026, 12, 1) }, ApproverId, true, new(), Calendar, Now).TargetWorkingDays);
    }

    [Fact]
    public async Task TheDialog_NeedsWhatAskingNeeds()
    {
        var store = new Store { Options = Options() };

        Assert.Equal(Permissions.MedicalRequestsApprove, (await Service(store, 9, Permissions.MedicalRequestsViewCommunication).OptionsAsync(11, default)).MissingPermission);
        Assert.Equal(Permissions.MedicalRequestsViewCommunication, (await Service(store, 9, Permissions.MedicalRequestsApprove).TemplateAsync(11, "other", default)).MissingPermission);
        Assert.NotNull((await Service(store, 9).OptionsAsync(11, default)).Value);
        Assert.Contains("IMC-REQ-11", (await Service(store, 9).TemplateAsync(11, "other", default)).Value!.Text, StringComparison.Ordinal);
        Assert.Contains("reason", (await Service(store, 9).TemplateAsync(11, "made-up", default)).Errors!.Keys);
        var unknown = await Service(new Store(), 9).OptionsAsync(11, default);
        Assert.Equal((null, null), (unknown.Value, unknown.MissingPermission));
    }

    private static ClarificationOptionsData Options() => new(
        new ClarifiableRequest(11, 1, MedicalRequestStage.PendingApproval, 5, Requester, 411, "IMC-REQ-11"),
        [],
        null,
        [new("other", "Other")],
        [
            new(50, "Zed Other", true, true, true, false, []),
            new(Coordinator, "Test Coordinator", true, false, true, true, [SystemRoles.ClinicCoordinator]),
            new(Officer + 100, "Zoe Officer", true, false, true, true, [SystemRoles.CrewingOfficer]),
            new(Officer, "Test Officer", true, false, true, true, [SystemRoles.CrewingOfficer]),
            new(Requester, "Test Requester", true, true, true, true, [SystemRoles.CrewingOfficer]),
            new(ApproverId, "Test Approver", true, true, true, true, []),
            new(Outsider, "Test Outsider", true, false, true, true, []),
        ],
        null, null, null, null, new DateOnly(2027, 1, 5), [], [], []);

    private static ClarificationQueryService Service(Store store, int? userId, params string[] granted) => new(
        store, store, store, new Calendars(), new Client(), new User(userId),
        new Granted(granted.Length > 0 ? granted : [Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication]), new(), new Clock(Now));

    private sealed class Store : IClarificationReadStore, IApprovalWorklistStore, ITrackingCountCache
    {
        public IReadOnlyList<ClarificationFact> Facts { get; init; } = [];

        public ClarificationOptionsData? Options { get; init; }

        public IReadOnlyCollection<int> RowsRead { get; private set; } = [];

        public Task<IReadOnlyList<ClarificationFact>> ActiveAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => Task.FromResult(Facts);

        public Task<IReadOnlyList<ClarificationResponseFact>> ResponsesAsync(RequestScopeViewer viewer, DateTimeOffset from, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<RequestClarificationsData?> OfRequestAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ClarificationOptionsData?> OptionsAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) => Task.FromResult(Options);

        public Task<IReadOnlyList<ApprovalRequestRow>> RowsAsync(IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken)
        {
            RowsRead = requestIds;
            return Task.FromResult<IReadOnlyList<ApprovalRequestRow>>([.. requestIds.Select(id => Row(id))]);
        }

        public Task<IReadOnlyList<PendingRequestFact>> PendingAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<int, MedicalRequestPriority>> PrioritiesAsync(IReadOnlyCollection<int> requestIds, ApprovalsFilter filter, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<(IReadOnlyList<int> Ids, int Total)> PageAsync(ApprovalsListQuery query, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApprovalsCounts> CountsAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ApprovalsFilterOptionsView> FilterOptionsAsync(RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<T> GetAsync<T>(object key, Func<Task<T>> count, bool fresh = false) where T : class => count();
    }
}
