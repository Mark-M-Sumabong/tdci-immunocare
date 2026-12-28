using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.UnitTests.MedicalRequests;

namespace ImmunoCare.UnitTests.Tracking;

/// <summary>Whose requests a user sees and what they may do with one (medical-request-tracking.md, decision 1).</summary>
public sealed class RequestScopeTests
{
    private const int Me = 7;
    private const int Other = 9;
    private const int Crewing = 1;
    private const int Medical = 2;

    private static readonly RequestScopeViewer Plain = new(Me, false, false, false, []);
    private static readonly RequestScopeViewer TeamLead = Plain with { CanViewTeam = true, UnitIds = [Crewing] };

    // One request per way of being connected to it.
    private const int Created = 1;
    private const int Submitted = 2;
    private const int Assigned = 3;
    private const int WasAssigned = 4;
    private const int Named = 5;
    private const int TeamOnly = 6;
    private const int Unrelated = 7;
    private const int MyDraft = 8;
    private const int TeamDraft = 9;

    private static MedicalRequest Request(int id, int by = Other, int? submittedBy = Other, int unit = Medical, MedicalRequestStage stage = MedicalRequestStage.Approved) =>
        new() { Id = id, CreatedBy = by, SubmittedBy = submittedBy, RequestingUnitId = unit, Stage = stage };

    private static readonly MedicalRequest[] Requests =
    [
        Request(Created, by: Me, submittedBy: Me),
        Request(Submitted, submittedBy: Me),
        Request(Assigned),
        Request(WasAssigned),
        Request(Named),
        Request(TeamOnly, unit: Crewing),
        Request(Unrelated),
        Request(MyDraft, by: Me, submittedBy: null, unit: Crewing, stage: MedicalRequestStage.Draft),
        Request(TeamDraft, submittedBy: null, unit: Crewing, stage: MedicalRequestStage.Draft),
    ];

    private static readonly MedicalRequestAssignment[] Assignments =
    [
        new() { MedicalRequestId = Assigned, AssigneeUserId = Me },
        new() { MedicalRequestId = WasAssigned, AssigneeUserId = Me, EndedAt = OverviewBaseline.Now },
        new() { MedicalRequestId = WasAssigned, AssigneeUserId = Other },
    ];

    private static int[] Ids(RequestScope scope, RequestScopeViewer viewer) =>
        [.. RequestScopeFilter.Apply(Requests.AsQueryable(), scope, viewer, new(Assignments.AsQueryable(), new[] { Named }.AsQueryable())).Select(r => r.Id)];

    [Fact]
    public void My_IsCreatedSubmittedOrAssignedNow_NeverDrafts() =>
        Assert.Equal([Created, Submitted, Assigned], Ids(RequestScope.My, Plain));

    [Fact]
    public void Team_IsTheRequestsOfMyUnits() => Assert.Equal([TeamOnly], Ids(RequestScope.Team, TeamLead));

    [Fact]
    public void Team_WithoutAUnit_IsEmpty() => Assert.Empty(Ids(RequestScope.Team, TeamLead with { UnitIds = [] }));

    [Fact]
    public void Team_FollowsAMoveToAnotherUnit()
    {
        var moved = TeamLead with { UnitIds = [Medical] };

        Assert.DoesNotContain(TeamOnly, Ids(RequestScope.Team, moved));
        Assert.Contains(Unrelated, Ids(RequestScope.Team, moved));
        Assert.Contains(TeamOnly, Ids(RequestScope.Team, TeamLead with { UnitIds = [Medical, Crewing] }));
    }

    [Fact]
    public void All_IsEverySubmittedRequest() =>
        Assert.Equal([Created, Submitted, Assigned, WasAssigned, Named, TeamOnly, Unrelated], Ids(RequestScope.All, Plain with { CanViewAll = true }));

    [Fact]
    public void AScopeWithoutItsPermission_IsNamed_AndEmptyEvenIfTheCallerForgetsToCheck()
    {
        Assert.Equal(Permissions.MedicalRequestsViewTeam, RequestScopeFilter.MissingPermission(RequestScope.Team, Plain));
        Assert.Equal(Permissions.MedicalRequestsViewAll, RequestScopeFilter.MissingPermission(RequestScope.All, TeamLead));
        Assert.Null(RequestScopeFilter.MissingPermission(RequestScope.My, Plain));
        Assert.Null(RequestScopeFilter.MissingPermission(RequestScope.Accessible, Plain));
        Assert.Empty(Ids(RequestScope.Team, Plain with { UnitIds = [Crewing] }));
        Assert.Empty(Ids(RequestScope.All, TeamLead));
    }

    [Fact]
    public void Accessible_AddsWhatTheViewerMayOpen()
    {
        Assert.Equal([Created, Submitted, Assigned, Named], Ids(RequestScope.Accessible, Plain));
        Assert.Equal([Created, Submitted, Assigned, Named, TeamOnly], Ids(RequestScope.Accessible, TeamLead));
        Assert.Equal(7, Ids(RequestScope.Accessible, Plain with { CanApprove = true }).Length);
        Assert.Equal(7, Ids(RequestScope.Accessible, Plain with { CanViewAll = true }).Length);
    }

    /// <summary>The list and the single request must agree, or a listed request couldn't be opened (or the reverse).</summary>
    [Fact]
    public void EveryListedRequestCanBeOpened_AndNoOtherSubmittedOne()
    {
        RequestScopeViewer[] viewers =
            [Plain, TeamLead, Plain with { CanApprove = true }, Plain with { CanViewAll = true }, Plain with { UnitIds = [Crewing] }];
        foreach (var viewer in viewers)
        {
            var openable = Requests.Where(r => r.Stage != MedicalRequestStage.Draft && Access(r, viewer) != RequestAccess.None).Select(r => r.Id);
            Assert.Equal(openable, Ids(RequestScope.Accessible, viewer));
            foreach (var scope in new[] { RequestScope.My, RequestScope.Team, RequestScope.All })
            {
                Assert.Subset(Ids(RequestScope.Accessible, viewer).ToHashSet(), Ids(scope, viewer).ToHashSet());
            }
        }
    }

    private static RequestAccess Access(MedicalRequest r, RequestScopeViewer viewer) => RequestAccessRules.For(
        new RequestAccessFacts(
            r.Stage, r.CreatedBy, r.SubmittedBy, r.RequestingUnitId,
            Assignments.SingleOrDefault(a => a.MedicalRequestId == r.Id && a.IsOpen)?.AssigneeUserId, NamesViewer: r.Id == Named),
        viewer);

    [Theory]
    [InlineData(Created, RequestAccess.Act)]
    [InlineData(Submitted, RequestAccess.Read)]
    [InlineData(Assigned, RequestAccess.Act)]
    [InlineData(WasAssigned, RequestAccess.None)]
    [InlineData(Named, RequestAccess.Act)]
    [InlineData(TeamOnly, RequestAccess.Read)]
    [InlineData(Unrelated, RequestAccess.None)]
    [InlineData(MyDraft, RequestAccess.Act)]
    [InlineData(TeamDraft, RequestAccess.None)]
    public void ATeamLead_ReadsTheTeamsRequests_AndActsOnlyOnTheirOwn(int id, RequestAccess expected) =>
        Assert.Equal(expected, Access(Requests.Single(r => r.Id == id), TeamLead));

    [Fact]
    public void ViewAll_OnlyReads_AndApproversStillAct_ButNobodyOpensAnothersDraft()
    {
        var unrelated = Requests.Single(r => r.Id == Unrelated);
        var draft = Requests.Single(r => r.Id == TeamDraft);

        Assert.Equal(RequestAccess.Read, Access(unrelated, Plain with { CanViewAll = true }));
        Assert.Equal(RequestAccess.Act, Access(unrelated, Plain with { CanApprove = true }));
        Assert.Equal(RequestAccess.None, Access(draft, Plain with { CanApprove = true, CanViewAll = true }));
    }

    // ---- Read-only viewers (T-3) ----

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Approved)]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.InProgress)]
    [InlineData(MedicalRequestStage.ForReview)]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public void AReadOnlyViewer_HoldingEveryPermission_IsOfferedNoAction_AndSeesTheSameTabs(MedicalRequestStage stage)
    {
        var data = OverviewBaseline.Data(stage) with { CreatedBy = Other, SubmittedBy = Other };
        var full = new RequestViewerContext(
            false, false, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true, true);
        var readOnly = full.AsReadOnly();

        var seen = RequestDetailBuilder.Detail(data with { ReadOnly = true }, readOnly, OverviewBaseline.Calendar, OverviewBaseline.Now);
        Assert.Empty(seen.AllowedActions);
        Assert.True(seen.ReadOnly);
        Assert.False(RequestDetailBuilder.Detail(data, full, OverviewBaseline.Calendar, OverviewBaseline.Now).ReadOnly);
        Assert.Equal(RequestDetailTabs.Visible(full), RequestDetailTabs.Visible(readOnly));
        Assert.Equal(ClearanceAccess.CanSeeOutcome(full), ClearanceAccess.CanSeeOutcome(readOnly));
        Assert.True(readOnly.CanViewClinicalDocuments && readOnly.CanViewCost && readOnly.CanViewSlaAnalytics && readOnly.CanViewAccessLog);
        if (stage != MedicalRequestStage.Completed && stage != MedicalRequestStage.Rejected && stage != MedicalRequestStage.Cancelled)
        {
            Assert.NotEmpty(RequestDetailBuilder.Detail(data, full, OverviewBaseline.Calendar, OverviewBaseline.Now).AllowedActions);
        }
    }
}
