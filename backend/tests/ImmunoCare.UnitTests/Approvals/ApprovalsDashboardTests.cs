using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.Approvals.ApprovalsTestData;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>The queue's tiles on known data (Part 3, decision 10).</summary>
public sealed class ApprovalsDashboardTests
{
    private static ApprovedRequestFact Approved(DateTimeOffset submitted, DateTimeOffset approved, params PausedInterval[] paused) => new(submitted, approved, paused);

    private static SlaFacts Sla(MedicalRequestStage stage, DateTimeOffset approvedAt) => new(stage, approvedAt, approvedAt.AddDays(-1), null, 5);

    private static ApprovalsDashboardView Build(ApprovalsDashboardFacts facts, IReadOnlyList<WorklistEntry>? pending = null, RequestScope? scope = RequestScope.Team) =>
        ApprovalsDashboardBuilder.Build(pending ?? [], facts, scope, ApprovalsPeriods.At(Calendar, Now), Calendar);

    private static readonly ApprovalsDashboardFacts Nothing = new(0, [], 0, 0, null);

    [Fact]
    public void ThePeriods_AreDaysInManila()
    {
        // 29 December, 02:00 in Manila is still the 28th in UTC.
        var periods = ApprovalsPeriods.At(Calendar, new DateTimeOffset(2026, 12, 28, 18, 0, 0, TimeSpan.Zero));

        Assert.Equal((At(12, 29, 0), new DateOnly(2026, 12, 28)), (periods.Today, periods.PreviousWorkingDay));
        Assert.Equal((At(12, 23, 0), At(12, 16, 0)), (periods.AverageFrom, periods.PreviousAverageFrom));
    }

    [Fact]
    public void ThePreviousWorkingDay_SkipsHolidaysAndTheWeekend() =>
        Assert.Equal(new DateOnly(2026, 12, 30), ApprovalsPeriods.At(Calendar, At(1, 4, 9)).PreviousWorkingDay);

    [Fact]
    public void Pending_CountsBothKinds_AndUrgentTakesCriticalToo()
    {
        WorklistEntry Item(MedicalRequestPriority priority, ApprovalQueueItem? change = null) => new(1, priority, Now, null, change);
        var step = ApprovalQueue.Pending(
            new Approver(ApproverId, new HashSet<string> { SystemRoles.HrManager }), [Change(50, 3, At(12, 29, 9))], [], Calendar, Now);

        var view = Build(
            Nothing with { PendingAtDayStart = 4 },
            [Item(MedicalRequestPriority.Critical), Item(MedicalRequestPriority.Standard), Item(MedicalRequestPriority.Urgent, step[0])]);

        Assert.Equal(new PendingCountView(3, 2, 1, 4), view.Pending);
        Assert.Equal(2, view.Urgent);
    }

    [Fact]
    public void ApprovedToday_IsComparedWithThePreviousWorkingDay()
    {
        var submitted = At(12, 22, 9);
        var view = Build(Nothing with
        {
            Approved =
            [
                Approved(submitted, At(12, 29, 0)), Approved(submitted, At(12, 29, 9)),
                Approved(submitted, At(12, 28, 23, 59)), Approved(submitted, At(12, 27, 9)),
            ],
            EscalatedNow = 3,
            EscalatedAtDayStart = 1,
        });

        Assert.Equal(new ApprovalsCountView(2, 1), view.ApprovedToday);
        Assert.Equal(new ApprovalsCountView(3, 1), view.Escalated);
    }

    [Fact]
    public void ApprovalTime_IsWorkingTime_WithoutPauses_OverSevenDays()
    {
        var view = Build(Nothing with
        {
            Approved =
            [
                Approved(At(12, 28, 9), At(12, 28, 13)), // 4 hours
                Approved(At(12, 25, 20), At(12, 28, 8), new PausedInterval(At(12, 28, 0), At(12, 28, 2))), // 4 on Friday, 8 on Monday, 2 paused: 10
                Approved(At(12, 21, 9), At(12, 21, 11)), // the seven days before
                Approved(At(12, 1, 9), At(12, 2, 9)), // earlier than both
            ],
        });

        Assert.Equal(new ApprovalTimeView(7 * 60, 2, 2 * 60, 1440), view.ApprovalTime);
    }

    [Fact]
    public void WithoutData_AFigureIsMissing_NotZero()
    {
        var view = Build(Nothing);

        Assert.Equal((null, 0, null), (view.ApprovalTime.Minutes, view.ApprovalTime.Sample, view.ApprovalTime.PreviousMinutes));
        Assert.Null(view.TeamSla);
        Assert.Null(Build(Nothing with { TeamSla = [] }).TeamSla!.Percent);
    }

    [Fact]
    public void TeamSla_IsOnTrackOverRunningClocks()
    {
        var view = Build(Nothing with
        {
            TeamSla =
            [
                Sla(MedicalRequestStage.Approved, At(12, 28, 9)), Sla(MedicalRequestStage.Scheduled, At(12, 28, 9)), // on track
                Sla(MedicalRequestStage.Approved, At(12, 1, 9)), // breached
                new SlaFacts(MedicalRequestStage.PendingApproval, null, At(12, 28, 9), null, 5), // no clock yet
            ],
        });

        Assert.Equal(new TeamSlaView(RequestScope.Team, 2, 3, 67), view.TeamSla);
    }

    [Theory]
    [InlineData(true, true, true, RequestScope.Team)]
    [InlineData(true, true, false, RequestScope.All)]
    [InlineData(false, true, true, RequestScope.All)]
    [InlineData(true, false, false, null)]
    [InlineData(false, false, true, null)]
    public void MyTeam_IsTheUsersUnits_OrEverythingTheyMaySee(bool canViewTeam, bool canViewAll, bool hasUnits, RequestScope? expected) =>
        Assert.Equal(expected, ApprovalsDashboardBuilder.TeamScope(canViewTeam, canViewAll, hasUnits));
}
