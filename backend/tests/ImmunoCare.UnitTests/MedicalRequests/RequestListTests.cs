using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The My Requests list (medical-request-list.md): the query, the status tabs, the rows and the counts.</summary>
public sealed class RequestListTests
{
    private const int Requester = 7;

    private static readonly WorkingCalendar Calendar = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);

    /// <summary>An instant on the Manila clock (UTC+8).</summary>
    private static DateTimeOffset At(int month, int day, int hour) => new(2026, month, day, hour, 0, 0, TimeSpan.FromHours(8));

    // Monday 7 December 2026, 10:00: approved. Five working days later the SLA is due on Monday 14 December.
    private static readonly DateTimeOffset ApprovedAt = At(12, 7, 10);

    private static RequestListRow Row(
        MedicalRequestStage stage,
        int id = 1950,
        DateTimeOffset? approvedAt = null,
        DateTimeOffset? completedAt = null,
        DateTimeOffset? resultsRecordedAt = null,
        string? clinic = null,
        string? submissionNumber = "IMC-REQ-2026-004728") => new(
        id,
        stage,
        "MR-2026-001950",
        stage == MedicalRequestStage.Draft ? null : submissionNumber,
        MedicalRequestKind.MedicalService,
        null,
        458,
        " Santos ",
        "Jhiron ",
        "CR-10456",
        "PEME (Pre-Employment Medical Examination)",
        5,
        "MV Ocean Star",
        clinic,
        clinic is null ? null : new DateOnly(2026, 12, 9),
        clinic is null ? null : new TimeOnly(10, 15),
        stage == MedicalRequestStage.Draft ? null : At(12, 4, 9),
        approvedAt,
        completedAt,
        resultsRecordedAt,
        new DateOnly(2026, 12, 14),
        At(12, 8, 11),
        MedicalRequestPriority.Urgent,
        "Mark Sumabong",
        "HR – Manning & Deployment");

    // ---- The query ----

    [Fact]
    public void TheQuery_Defaults_ToAllOfMyRequests_UpdatedFirst_20PerPage()
    {
        var errors = new FieldErrors();

        var query = RequestListQuery.Create(null, null, "   ", null, null, null, errors);

        Assert.Equal(new RequestListQuery(RequestListScope.Mine, RequestListStatus.All, null, RequestListSort.Updated, 1, 20), query);
        Assert.True(errors.IsEmpty);
    }

    [Fact]
    public void TheQuery_ReadsItsValues_IgnoringCase_AndTrimsTheSearch()
    {
        var query = RequestListQuery.Create("Mine", "COMPLETED", "  santos ", "target", 2, 50, new FieldErrors());

        Assert.Equal(new RequestListQuery(RequestListScope.Mine, RequestListStatus.Completed, "santos", RequestListSort.Target, 2, 50), query);
    }

    [Fact]
    public void TheQuery_RefusesBadParameters_UnderTheirKeys()
    {
        var errors = new FieldErrors();

        Assert.Null(RequestListQuery.Create("everyone", "open", "x", "name", 0, 51, errors));
        Assert.Equal(
            new[]
            {
                RequestListFields.Scope, RequestListFields.Status, RequestListFields.Sort,
                MedicalRequestFields.Search, MedicalRequestFields.Page, MedicalRequestFields.PageSize,
            }.Order(),
            errors.ToDictionary().Keys.Order());
    }

    [Fact]
    public void TheTeamScope_IsRefused_AsNotAvailableYet()
    {
        var errors = new FieldErrors();

        Assert.Null(RequestListQuery.Create("Team", null, null, null, null, null, errors));
        Assert.Equal(["This list isn't available yet."], errors.ToDictionary()[RequestListFields.Scope]);
    }

    // ---- The Approvals queue's query (A2, A3) ----

    [Fact]
    public void TheApprovalsQuery_Defaults_ToEveryPriority_MostUrgentFirst()
    {
        var errors = new FieldErrors();

        var query = RequestListQuery.Create("approvals", null, null, null, null, null, errors);

        Assert.Equal(new RequestListQuery(RequestListScope.Approvals, RequestListStatus.All, null, RequestListSort.Priority, 1, 20, RequestListPriority.All), query);
        Assert.True(errors.IsEmpty);
    }

    [Fact]
    public void TheApprovalsQuery_ReadsItsPriorityTab_AndItsSorts()
    {
        var query = RequestListQuery.Create("APPROVALS", "all", "santos", "waiting", 2, 10, new FieldErrors(), priority: "Urgent");

        Assert.Equal(new RequestListQuery(RequestListScope.Approvals, RequestListStatus.All, "santos", RequestListSort.Waiting, 2, 10, RequestListPriority.Urgent), query);
        Assert.Equal(RequestListSort.Target, RequestListQuery.Create("approvals", null, null, "target", null, null, new FieldErrors())?.Sort);
    }

    [Fact]
    public void TheApprovalsQuery_RefusesMyRequestsTabsAndSorts()
    {
        var errors = new FieldErrors();

        Assert.Null(RequestListQuery.Create("approvals", "drafts", null, "updated", null, null, errors));
        Assert.Equal(["The approvals list has no status filter; use the priority."], errors.ToDictionary()[RequestListFields.Status]);
        Assert.Equal(["The sort must be priority, waiting or target."], errors.ToDictionary()[RequestListFields.Sort]);
    }

    [Fact]
    public void MyRequests_RefusesTheApprovalsPriorityAndSorts()
    {
        var errors = new FieldErrors();

        Assert.Null(RequestListQuery.Create("mine", null, null, "priority", null, null, errors, priority: "critical"));
        Assert.Equal(["Only the approvals list has a priority filter."], errors.ToDictionary()[RequestListFields.Priority]);
        Assert.Equal(["The sort must be updated, requested or target."], errors.ToDictionary()[RequestListFields.Sort]);
        Assert.True(RequestListQuery.Create(null, null, null, null, null, null, new FieldErrors(), priority: "all") is { Priority: RequestListPriority.All });
    }

    [Fact]
    public void AnUnknownPriority_IsRefused()
    {
        var errors = new FieldErrors();

        Assert.Null(RequestListQuery.Create("approvals", null, null, null, null, null, errors, priority: "high"));
        Assert.True(errors.Has(RequestListFields.Priority));
    }

    [Theory]
    [InlineData(RequestListPriority.All, null)]
    [InlineData(RequestListPriority.Critical, MedicalRequestPriority.Critical)]
    [InlineData(RequestListPriority.Urgent, MedicalRequestPriority.Urgent)]
    [InlineData(RequestListPriority.Standard, MedicalRequestPriority.Standard)]
    public void EachPriorityTab_FiltersOnePriority(RequestListPriority tab, MedicalRequestPriority? priority) =>
        Assert.Equal(priority, RequestListStatuses.PriorityOf(tab));

    [Fact]
    public void ThePriorityCounts_AddUp_AndMissingPrioritiesAreZero() =>
        Assert.Equal(
            new RequestListPriorityCounts(All: 8, Critical: 0, Urgent: 3, Standard: 5),
            RequestListBuilder.PriorityCounts(new Dictionary<MedicalRequestPriority, int>
            {
                [MedicalRequestPriority.Urgent] = 3,
                [MedicalRequestPriority.Standard] = 5,
            }));

    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    public void Numbers_AreNotAccepted_ForNamedValues(string value)
    {
        var errors = new FieldErrors();

        Assert.Null(RequestListQuery.Create(null, value, null, value, null, null, errors));
        Assert.True(errors.Has(RequestListFields.Status));
        Assert.True(errors.Has(RequestListFields.Sort));
    }

    [Fact]
    public void ALongSearch_IsRefused() =>
        Assert.Null(RequestListQuery.Create(null, null, new string('x', 101), null, null, null, new FieldErrors()));

    // ---- The tabs ----

    [Theory]
    [InlineData(MedicalRequestStage.Draft, RequestListStatus.Drafts)]
    [InlineData(MedicalRequestStage.PendingApproval, RequestListStatus.Active)]
    [InlineData(MedicalRequestStage.Approved, RequestListStatus.Active)]
    [InlineData(MedicalRequestStage.Scheduled, RequestListStatus.Active)]
    [InlineData(MedicalRequestStage.InProgress, RequestListStatus.Active)]
    [InlineData(MedicalRequestStage.ForReview, RequestListStatus.Active)]
    [InlineData(MedicalRequestStage.Completed, RequestListStatus.Completed)]
    [InlineData(MedicalRequestStage.Rejected, RequestListStatus.Closed)]
    [InlineData(MedicalRequestStage.Cancelled, RequestListStatus.Closed)]
    public void EveryStage_BelongsToOneTab(MedicalRequestStage stage, RequestListStatus tab)
    {
        Assert.Equal(tab, RequestListStatuses.Of(stage));
        Assert.Contains(stage, RequestListStatuses.Stages(tab)!);
    }

    [Fact]
    public void TheAllTab_HasNoStageFilter_AndTheOtherTabsCoverEveryStageOnce()
    {
        Assert.Null(RequestListStatuses.Stages(RequestListStatus.All));
        var covered = new[] { RequestListStatus.Drafts, RequestListStatus.Active, RequestListStatus.Completed, RequestListStatus.Closed }
            .SelectMany(t => RequestListStatuses.Stages(t)!)
            .ToList();
        Assert.Equal(Enum.GetValues<MedicalRequestStage>().Order(), covered.Order());
    }

    [Fact]
    public void TheCounts_AddUpTheStages_PerTab()
    {
        var counts = RequestListBuilder.Counts(new Dictionary<MedicalRequestStage, int>
        {
            [MedicalRequestStage.Draft] = 3,
            [MedicalRequestStage.PendingApproval] = 2,
            [MedicalRequestStage.ForReview] = 4,
            [MedicalRequestStage.Completed] = 2,
            [MedicalRequestStage.Rejected] = 1,
            [MedicalRequestStage.Cancelled] = 1,
        });

        Assert.Equal(new RequestListCounts(All: 13, Drafts: 3, Active: 6, Completed: 2, Closed: 2), counts);
    }

    [Fact]
    public void TheCounts_AreZero_WithoutRequests() =>
        Assert.Equal(new RequestListCounts(0, 0, 0, 0, 0), RequestListBuilder.Counts(new Dictionary<MedicalRequestStage, int>()));

    // ---- The rows ----

    [Fact]
    public void ASubmittedRequest_ShowsItsSubmissionNumber_TheCrewFamilyNameFirst_AndItsClinic()
    {
        var item = RequestListBuilder.Item(Row(MedicalRequestStage.Scheduled, approvedAt: ApprovedAt, clinic: "WellCare Medical Clinic"), Calendar, At(12, 8, 12));

        Assert.False(item.IsDraft);
        Assert.Equal("IMC-REQ-2026-004728", item.Number);
        Assert.Equal(new RequestListCrewView(458, "Santos, Jhiron", "CR-10456"), item.Crew);
        Assert.Equal(new RequestListClinicView("WellCare Medical Clinic", new DateOnly(2026, 12, 9), new TimeOnly(10, 15)), item.Clinic);
        Assert.Equal(MedicalRequestStage.Scheduled, item.Status);
        Assert.Equal("MV Ocean Star", item.VesselName);
        Assert.Equal(new DateOnly(2026, 12, 14), item.TargetDate);
    }

    [Fact]
    public void ADraft_ShowsItsRequestNumber_AndNoSlaOrClinic()
    {
        var item = RequestListBuilder.Item(Row(MedicalRequestStage.Draft), Calendar, At(12, 8, 12));

        Assert.True(item.IsDraft);
        Assert.Equal("MR-2026-001950", item.Number);
        Assert.Null(item.Sla);
        Assert.Null(item.Clinic);
        Assert.Null(item.RequestedAt);
    }

    [Fact]
    public void ARequestWithoutASubmissionNumber_FallsBackToItsRequestNumber() =>
        Assert.Equal("MR-2026-001950", RequestListBuilder.Item(Row(MedicalRequestStage.PendingApproval, submissionNumber: null), Calendar, At(12, 8, 12)).Number);

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public void NoSla_IsShown_BeforeApproval_OrOnceRejectedOrCancelled(MedicalRequestStage stage) =>
        Assert.Null(RequestListBuilder.Sla(Row(stage, approvedAt: stage == MedicalRequestStage.PendingApproval ? null : ApprovedAt), Calendar, At(12, 8, 12)));

    [Fact]
    public void AnOpenRequest_ShowsTheDaysLeft()
    {
        // Tuesday 8 December, noon: four and a half working days until the end of Monday 14 December.
        var sla = RequestListBuilder.Sla(Row(MedicalRequestStage.Scheduled, approvedAt: ApprovedAt), Calendar, At(12, 8, 12));

        Assert.Equal(new RequestListSlaView(SlaStatus.OnTrack, 4.5m, Overdue: false), sla);
    }

    [Fact]
    public void ALateRequest_ShowsHowFarOverdueItIs()
    {
        var sla = RequestListBuilder.Sla(Row(MedicalRequestStage.InProgress, approvedAt: ApprovedAt), Calendar, At(12, 15, 12));

        Assert.Equal(new RequestListSlaView(SlaStatus.Breached, 0.5m, Overdue: true), sla);
    }

    [Fact]
    public void TheClock_StopsWhenTheResultsAreRecorded_AsOnTheDetailPage()
    {
        var row = Row(MedicalRequestStage.ForReview, approvedAt: ApprovedAt, resultsRecordedAt: At(12, 10, 15));

        var sla = RequestListBuilder.Sla(row, Calendar, At(12, 21, 12));

        Assert.Equal(new RequestListSlaView(SlaStatus.Met, null, Overdue: false), sla);
    }

    [Fact]
    public void ACompletedRequest_ShowsMetOrBreached_WithoutDaysLeft()
    {
        var late = Row(MedicalRequestStage.Completed, approvedAt: ApprovedAt, completedAt: At(12, 16, 9));

        Assert.Equal(new RequestListSlaView(SlaStatus.Breached, null, Overdue: false), RequestListBuilder.Sla(late, Calendar, At(12, 21, 12)));
    }

    [Fact]
    public void APendingRequest_ShowsItsPriority_Requester_AndWorkingDaysWaiting()
    {
        // Submitted Friday 4 December, 09:00; Tuesday 8 December, noon: 0.625 + 1 (Monday) + 0.5 = 2.1 working days.
        var item = RequestListBuilder.Item(Row(MedicalRequestStage.PendingApproval), Calendar, At(12, 8, 12));

        Assert.Equal(MedicalRequestPriority.Urgent, item.Priority);
        Assert.Equal(new RequestListRequesterView("Mark Sumabong", "HR – Manning & Deployment"), item.RequestedBy);
        Assert.Equal(2.1m, item.WaitingWorkingDays);
    }

    [Fact]
    public void TheWait_IsShownOnlyWhilePendingApproval()
    {
        Assert.Null(RequestListBuilder.Waiting(Row(MedicalRequestStage.Approved, approvedAt: ApprovedAt), Calendar, At(12, 8, 12)));
        Assert.Null(RequestListBuilder.Waiting(Row(MedicalRequestStage.Draft), Calendar, At(12, 8, 12)));
        Assert.Equal(0m, RequestListBuilder.Waiting(Row(MedicalRequestStage.PendingApproval), Calendar, At(12, 4, 8)));
    }

    [Fact]
    public void ADraft_HasNoRequesterName_ButKeepsItsUnit() =>
        Assert.Equal(new RequestListRequesterView(null, "HR – Manning & Deployment"), RequestListBuilder.Item(Row(MedicalRequestStage.Draft), Calendar, At(12, 8, 12)).RequestedBy);

    // ---- The service ----

    [Fact]
    public async Task TheService_AsksForTheSignedInUsersRequests_AndBuildsThePage()
    {
        var store = new FakeStore(new RequestListPage(
            [Row(MedicalRequestStage.Draft, id: 1951), Row(MedicalRequestStage.Approved, id: 1950, approvedAt: ApprovedAt)],
            HasMore: true,
            new Dictionary<MedicalRequestStage, int> { [MedicalRequestStage.Draft] = 1, [MedicalRequestStage.Approved] = 1 }));
        var service = new RequestListService(store, new FakeCalendars(), new FakeUser(Requester), new FixedClock(At(12, 8, 12)));
        var query = new RequestListQuery(RequestListScope.Mine, RequestListStatus.All, "santos", RequestListSort.Updated, 2, 2);

        var view = await service.ListAsync(query, CancellationToken.None);

        Assert.NotNull(view);
        Assert.Equal((query, Requester), store.Asked);
        Assert.Equal([1951, 1950], view.Items.Select(i => i.Id));
        Assert.Equal((2, 2, true), (view.Page, view.PageSize, view.HasMore));
        Assert.Equal(new RequestListCounts(2, 1, 1, 0, 0), view.Counts);
        Assert.Equal(SlaStatus.OnTrack, view.Items[1].Sla?.Status);
    }

    [Fact]
    public async Task TheService_CountsTheApprovalsQueue_PerPriority()
    {
        var store = new FakeStore(new RequestListPage(
            [Row(MedicalRequestStage.PendingApproval)],
            HasMore: false,
            new Dictionary<MedicalRequestStage, int>(),
            new Dictionary<MedicalRequestPriority, int> { [MedicalRequestPriority.Urgent] = 1, [MedicalRequestPriority.Critical] = 2 },
            OwnPending: 4));
        var service = new RequestListService(store, new FakeCalendars(), new FakeUser(Requester), new FixedClock(At(12, 8, 12)));
        var query = new RequestListQuery(RequestListScope.Approvals, RequestListStatus.All, null, RequestListSort.Priority, 1, 20);

        var view = await service.ListAsync(query, CancellationToken.None);

        Assert.Equal(new RequestListPriorityCounts(3, 2, 1, 0, OwnPending: 4), view?.Counts);
        Assert.Equal((query, Requester), store.Asked);
    }

    [Fact]
    public async Task TheService_AnswersNothing_WithoutASignedInUser()
    {
        var store = new FakeStore(new RequestListPage([], false, new Dictionary<MedicalRequestStage, int>()));
        var service = new RequestListService(store, new FakeCalendars(), new FakeUser(null), TimeProvider.System);

        Assert.Null(await service.ListAsync(
            new RequestListQuery(RequestListScope.Mine, RequestListStatus.All, null, RequestListSort.Updated, 1, 20), CancellationToken.None));
        Assert.Null(store.Asked);
    }

    private sealed class FakeStore(RequestListPage page) : IRequestListStore
    {
        public (RequestListQuery Query, int UserId)? Asked { get; private set; }

        public Task<RequestListPage> ListAsync(RequestListQuery query, int userId, CancellationToken cancellationToken)
        {
            Asked = (query, userId);
            return Task.FromResult(page);
        }
    }

    private sealed class FakeCalendars : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Calendar);
    }

    private sealed class FakeUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }
}
