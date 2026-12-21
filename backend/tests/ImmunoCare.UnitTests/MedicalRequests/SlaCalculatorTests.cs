using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Working days and the SLA (medical-request-detail.md, decision 2), on Manila time with the 2026 PH holidays.</summary>
public sealed class SlaCalculatorTests
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");

    private static readonly DateOnly[] Holidays2026 =
    [
        new(2026, 1, 1), new(2026, 4, 2), new(2026, 4, 3), new(2026, 4, 9), new(2026, 5, 1),
        new(2026, 6, 12), new(2026, 8, 31), new(2026, 11, 30), new(2026, 12, 25), new(2026, 12, 30),
    ];

    private static readonly WorkingCalendar Calendar = new(Manila, Holidays2026);

    /// <summary>An instant on the Manila clock (UTC+8).</summary>
    private static DateTimeOffset At(int month, int day, int hour, int minute = 0, int year = 2026) =>
        new(year, month, day, hour, minute, 0, TimeSpan.FromHours(8));

    // Monday 7 December 2026, 10:00 Manila. Five working days later: Mon 14 December.
    private static readonly DateTimeOffset Approved = At(12, 7, 10);

    private static SlaResult Calculate(
        MedicalRequestStage stage,
        DateTimeOffset now,
        DateTimeOffset? approvedAt = null,
        DateTimeOffset? completedAt = null,
        int target = 5,
        DateTimeOffset? requestedAt = null) =>
        SlaCalculator.Calculate(new SlaFacts(stage, approvedAt ?? Approved, requestedAt ?? Approved.AddDays(-1), completedAt, target), Calendar, now);

    [Theory]
    [InlineData(2026, 12, 12, false)] // Saturday
    [InlineData(2026, 12, 13, false)] // Sunday
    [InlineData(2026, 12, 25, false)] // Christmas
    [InlineData(2026, 12, 30, false)] // Rizal Day
    [InlineData(2026, 12, 14, true)]
    public void AWorkingDay_IsAWeekdayThatIsNotAHoliday(int year, int month, int day, bool working) =>
        Assert.Equal(working, Calendar.IsWorkingDay(new DateOnly(year, month, day)));

    [Fact]
    public void AddingWorkingDays_SkipsWeekends_AndNeverCountsTheStartDay()
    {
        Assert.Equal(new DateOnly(2026, 12, 14), Calendar.AddWorkingDays(new DateOnly(2026, 12, 7), 5));
        Assert.Equal(new DateOnly(2026, 12, 14), Calendar.AddWorkingDays(new DateOnly(2026, 12, 12), 1)); // from a Saturday
        Assert.Equal(new DateOnly(2026, 12, 7), Calendar.AddWorkingDays(new DateOnly(2026, 12, 7), 0));
    }

    [Fact]
    public void AddingWorkingDays_SkipsHolidays()
    {
        // From Wed 23 Dec: Thu 24, (Fri 25), Mon 28, Tue 29, (Wed 30), Thu 31.
        Assert.Equal(new DateOnly(2026, 12, 31), Calendar.AddWorkingDays(new DateOnly(2026, 12, 23), 4));
    }

    [Fact]
    public void WorkingDaysBetween_CountsTheEndButNotTheStart()
    {
        Assert.Equal(5, Calendar.WorkingDaysBetween(new DateOnly(2026, 12, 7), new DateOnly(2026, 12, 14)));
        Assert.Equal(0, Calendar.WorkingDaysBetween(new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 7)));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Draft)]
    [InlineData(MedicalRequestStage.PendingApproval)]
    public void BeforeApproval_TheClockHasNotStarted(MedicalRequestStage stage)
    {
        var sla = SlaCalculator.Calculate(new SlaFacts(stage, null, Approved, null, 5), Calendar, Approved.AddDays(30));

        Assert.Equal(new SlaResult(SlaStatus.NotStarted, 5, null, null, null), sla);
    }

    [Fact]
    public void AfterApproval_TheDueDateIsTheNthWorkingDayAfterTheApprovalDay()
    {
        var sla = Calculate(MedicalRequestStage.Approved, At(12, 7, 12));

        Assert.Equal(SlaStatus.OnTrack, sla.Status);
        Assert.Equal(Approved, sla.StartedAt);
        Assert.Equal(new DateOnly(2026, 12, 14), sla.DueDate);
        // Half of Monday, Tuesday to Friday, nothing for the weekend, and all of Monday 14.
        Assert.Equal(new SlaRemaining(5.5m, false), sla.Remaining);
    }

    [Fact]
    public void TheApprovalDay_IsTheDayOnTheManilaClock()
    {
        // 17:00 UTC on Monday is 01:00 on Tuesday in Manila: the five days count from Tuesday.
        var sla = Calculate(MedicalRequestStage.Approved, At(12, 8, 9), approvedAt: new DateTimeOffset(2026, 12, 7, 17, 0, 0, TimeSpan.Zero));

        Assert.Equal(new DateOnly(2026, 12, 15), sla.DueDate);
    }

    [Fact]
    public void HolidaysExtendTheDueDate()
    {
        var sla = Calculate(MedicalRequestStage.Approved, At(12, 23, 12), approvedAt: At(12, 23, 10), target: 4);

        Assert.Equal(new DateOnly(2026, 12, 31), sla.DueDate);
    }

    [Fact]
    public void WithNoTarget_TheDefaultApplies()
    {
        var sla = Calculate(MedicalRequestStage.Approved, At(12, 7, 12), target: 0);

        Assert.Equal(SlaCalculator.DefaultTargetWorkingDays, sla.TargetWorkingDays);
    }

    [Fact]
    public void ARequestApprovedBeforeTheHistory_StartsAtItsSubmission()
    {
        var requested = At(12, 4, 9); // Friday
        var sla = SlaCalculator.Calculate(
            new SlaFacts(MedicalRequestStage.Scheduled, null, requested, null, 5), Calendar, At(12, 7, 9));

        Assert.Equal(requested, sla.StartedAt);
        Assert.Equal(new DateOnly(2026, 12, 11), sla.DueDate);
    }

    [Theory]
    [InlineData(11, 0, SlaStatus.OnTrack, 2.0)]   // Friday 00:00: Friday and Monday left
    [InlineData(12, 10, SlaStatus.AtRisk, 1.0)]   // Saturday: only Monday left
    [InlineData(14, 0, SlaStatus.AtRisk, 1.0)]    // Monday 00:00: exactly one day, At Risk
    [InlineData(14, 8, SlaStatus.AtRisk, 0.6)]    // 16 hours left, rounded down
    public void WithLittleTimeLeft_TheRequestIsAtRisk(int day, int hour, SlaStatus status, double left)
    {
        var sla = Calculate(MedicalRequestStage.Scheduled, At(12, day, hour));

        Assert.Equal(status, sla.Status);
        Assert.Equal(new SlaRemaining((decimal)left, false), sla.Remaining);
    }

    [Fact]
    public void ALongTarget_IsAtRiskWithTwentyPercentLeft()
    {
        // Ten days: At Risk at two days or less. Due Mon 21 December.
        Assert.Equal(SlaStatus.OnTrack, Calculate(MedicalRequestStage.Approved, At(12, 17, 12), target: 10).Status);
        Assert.Equal(SlaStatus.AtRisk, Calculate(MedicalRequestStage.Approved, At(12, 18, 0), target: 10).Status);
    }

    [Fact]
    public void PastTheDueTime_AnOpenRequestIsBreached_WithTheTimeOverdue()
    {
        var sla = Calculate(MedicalRequestStage.InProgress, At(12, 15, 12));

        Assert.Equal(SlaStatus.Breached, sla.Status);
        Assert.Equal(new SlaRemaining(0.5m, true), sla.Remaining);
    }

    [Fact]
    public void AtTheDueTime_TheRequestIsBreached()
    {
        Assert.Equal(SlaStatus.Breached, Calculate(MedicalRequestStage.InProgress, At(12, 15, 0)).Status);
    }

    [Fact]
    public void ACompletedRequest_MetOrBreachedTheSla_AndHasNoTimeLeft()
    {
        var met = Calculate(MedicalRequestStage.Completed, At(12, 20, 9), completedAt: At(12, 14, 23, 59));
        var late = Calculate(MedicalRequestStage.Completed, At(12, 20, 9), completedAt: At(12, 15, 0, 1));

        Assert.Equal(SlaStatus.Met, met.Status);
        Assert.Null(met.Remaining);
        Assert.Equal(SlaStatus.Breached, late.Status);
    }

    // ---- Days off right after the due day (open question 6, medical-request-sla-tab.md) ----

    // Approved Fri 4 December 10:00: due Fri 11 December; the next working day is Mon 14 December.
    private static readonly DateTimeOffset ApprovedFriday = At(12, 4, 10);

    [Theory]
    [InlineData(12, 12, 10, 0)] // Saturday
    [InlineData(12, 13, 23, 59)] // Sunday, last minute
    public void AStopOnTheWeekendAfterTheDueDay_IsMet_WithTheTargetElapsed(int month, int day, int hour, int minute)
    {
        var sla = Calculate(MedicalRequestStage.Completed, At(12, 20, 9), approvedAt: ApprovedFriday, completedAt: At(month, day, hour, minute));

        Assert.Equal(SlaStatus.Met, sla.Status);
        Assert.Equal(5m, sla.ElapsedDays);
        Assert.Equal(new DateOnly(2026, 12, 11), sla.DueDate);
    }

    [Fact]
    public void AStopFromTheNextWorkingDay_IsBreached()
    {
        var atStart = Calculate(MedicalRequestStage.Completed, At(12, 20, 9), approvedAt: ApprovedFriday, completedAt: At(12, 14, 0));
        var later = Calculate(MedicalRequestStage.Completed, At(12, 20, 9), approvedAt: ApprovedFriday, completedAt: At(12, 14, 6));

        Assert.Equal(SlaStatus.Breached, atStart.Status);
        Assert.Equal(SlaStatus.Breached, later.Status);
        Assert.Equal(5.2m, later.ElapsedDays);
    }

    [Fact]
    public void OnTheWeekendAfterTheDueDay_AnOpenRequestIsAtRisk_WithNothingLeft_UntilTheNextWorkingDay()
    {
        var weekend = Calculate(MedicalRequestStage.InProgress, At(12, 12, 12), approvedAt: ApprovedFriday);
        var monday = Calculate(MedicalRequestStage.InProgress, At(12, 14, 6), approvedAt: ApprovedFriday);

        Assert.Equal(SlaStatus.AtRisk, weekend.Status);
        Assert.Equal(new SlaRemaining(0m, false), weekend.Remaining);
        Assert.Equal(5m, weekend.ElapsedDays);
        Assert.Equal(SlaStatus.Breached, monday.Status);
        Assert.Equal(new SlaRemaining(0.2m, true), monday.Remaining);
        Assert.Equal(5.2m, monday.ElapsedDays);
    }

    [Fact]
    public void AHolidayAndWeekendAfterTheDueDay_CountTheSame()
    {
        // Approved Thu 17 December: due Thu 24 December; Fri 25 (Christmas), Sat 26 and Sun 27 are days off.
        var approved = At(12, 17, 10);

        Assert.Equal(SlaStatus.Met, Calculate(MedicalRequestStage.Completed, At(12, 31, 9), approvedAt: approved, completedAt: At(12, 25, 15)).Status);
        Assert.Equal(SlaStatus.Met, Calculate(MedicalRequestStage.Completed, At(12, 31, 9), approvedAt: approved, completedAt: At(12, 27, 20)).Status);
        Assert.Equal(SlaStatus.Breached, Calculate(MedicalRequestStage.Completed, At(12, 31, 9), approvedAt: approved, completedAt: At(12, 28, 1)).Status);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public void ARejectedOrCancelledRequest_HasNoSla(MedicalRequestStage stage)
    {
        var closed = Calculate(stage, At(12, 20, 9));
        Assert.Equal(SlaStatus.NotApplicable, closed.Status);
        Assert.Null(closed.DueDate);
        Assert.Null(closed.Remaining);
        Assert.Equal(
            SlaStatus.NotApplicable,
            SlaCalculator.Calculate(new SlaFacts(stage, null, null, null, 5), Calendar, At(12, 20, 9)).Status);
    }

    // ---- Elapsed (section 9, A5) ----

    [Fact]
    public void WhileOpen_ElapsedIsTheTargetLessWhatRemains()
    {
        // The window starts Tue 8 December; on Wed 9 December at noon 3.5 days remain.
        var sla = Calculate(MedicalRequestStage.Approved, At(12, 9, 12));

        Assert.Equal(new SlaRemaining(3.5m, false), sla.Remaining);
        Assert.Equal(1.5m, sla.ElapsedDays);
    }

    [Fact]
    public void OnTheApprovalDay_NothingHasElapsed() =>
        Assert.Equal(0m, Calculate(MedicalRequestStage.Approved, At(12, 7, 12)).ElapsedDays);

    [Fact]
    public void WhenOverdue_ElapsedIsTheTargetPlusTheTimeOverdue()
    {
        // Due at the end of Mon 14 December; Wed 16 December 06:00 is 1.25 working days later.
        var sla = Calculate(MedicalRequestStage.Scheduled, At(12, 16, 6));

        Assert.Equal(new SlaRemaining(1.2m, true), sla.Remaining);
        Assert.Equal(6.2m, sla.ElapsedDays);
    }

    [Fact]
    public void WhenCompleted_ElapsedRunsFromTheWindowStartToCompletion_RoundedDown()
    {
        Assert.Equal(3.7m, Calculate(MedicalRequestStage.Completed, At(12, 20, 9), completedAt: At(12, 11, 18)).ElapsedDays);
        Assert.Equal(0m, Calculate(MedicalRequestStage.Completed, At(12, 20, 9), completedAt: At(12, 7, 15)).ElapsedDays);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public void BeforeApproval_OrWhenEnded_NothingIsElapsed(MedicalRequestStage stage) =>
        Assert.Null(Calculate(stage, At(12, 9, 12)).ElapsedDays);
}
