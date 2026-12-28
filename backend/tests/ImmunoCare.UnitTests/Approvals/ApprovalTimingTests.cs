using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.Approvals.ApprovalsTestData;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>Time left and overdue, on the company's calendar in Manila (Part 3, decision 7).</summary>
public sealed class ApprovalTimingTests
{
    private static ApprovalTimeLeft Of(DateTimeOffset submitted, DateTimeOffset now, params PausedInterval[] paused) =>
        ApprovalTiming.OfRequest(submitted, null, paused, Calendar, now)!;

    [Fact]
    public void ANewRequest_HasTheApprovalStepsTarget_InWorkingDays()
    {
        // The standard target is one working day: Monday 15:00 is due Tuesday 15:00.
        var time = Of(At(12, 28, 15), Now);

        Assert.Equal((At(12, 29, 15), 5 * 60, false, false), (time.DueAt!.Value, time.Minutes, time.Overdue, time.Paused));
        Assert.Equal((1440, 1440, 79), (time.TargetMinutes, time.MinutesPerDay, time.Percent));
    }

    [Fact]
    public void WeekendsAndHolidays_DontCount()
    {
        // Wednesday 12:00: twelve hours that day, then Thursday, Friday (holidays) and the weekend are skipped.
        Assert.Equal(At(1, 4, 12), Of(At(12, 30, 12), At(12, 30, 13)).DueAt);
        Assert.Equal(12 * 60, Of(At(12, 30, 12), At(1, 2, 9)).Minutes);
    }

    [Fact]
    public void PastItsTarget_ItIsOverdue_ByWorkingTime()
    {
        var time = Of(At(12, 28, 8), At(12, 29, 10));

        Assert.Equal((true, 2 * 60, 100), (time.Overdue, time.Minutes, time.Percent));
    }

    /// <summary>The queue and With Issues must never disagree, on the minute it is due either.</summary>
    [Theory]
    [InlineData(28, 15, 29, 14)]
    [InlineData(28, 15, 29, 15)]
    [InlineData(28, 15, 29, 16)]
    [InlineData(25, 10, 28, 9)]
    [InlineData(25, 10, 28, 11)]
    public void Overdue_AgreesWithWithIssues(int submittedDay, int submittedHour, int nowDay, int nowHour)
    {
        var (submitted, now) = (At(12, submittedDay, submittedHour), At(12, nowDay, nowHour));
        var facts = new RequestIssueFacts(
            new SlaFacts(MedicalRequestStage.PendingApproval, null, submitted, null, 5), null, null, EscalationOpen: false, null, [], []);

        Assert.Equal(RequestIssueRules.Evaluate(facts, Calendar, now).Contains(RequestIssueCodes.ApprovalOverdue), Of(submitted, now).Overdue);
    }

    [Fact]
    public void AnOpenClarification_StopsTheClock()
    {
        // Three of the day's hours are used at 18:00 on Monday; it still waits a day later.
        var time = Of(At(12, 28, 15), At(12, 29, 20), new PausedInterval(At(12, 28, 18), null));

        Assert.Equal((21 * 60, false, true), (time.Minutes, time.Overdue, time.Paused));
        Assert.Null(time.DueAt);
    }

    [Fact]
    public void AnAnswer_MovesTheDueTime_ByTheTimeItWaited()
    {
        var time = Of(At(12, 28, 15), At(12, 29, 20), new PausedInterval(At(12, 28, 18), At(12, 29, 4)));

        Assert.Equal((At(12, 30, 1), 5 * 60, false), (time.DueAt!.Value, time.Minutes, time.Overdue));
    }

    [Fact]
    public void AClarificationAskedTooLate_DoesntUndoTheDelay()
    {
        // Due Tuesday 08:00; asked at 10:00, answered at 20:00.
        var time = Of(At(12, 28, 8), At(12, 29, 21), new PausedInterval(At(12, 29, 10), At(12, 29, 20)));

        Assert.Equal((At(12, 29, 8), true, 3 * 60), (time.DueAt!.Value, time.Overdue, time.Minutes));
    }

    [Fact]
    public void TheTargetComesFromTheRequestsOwnProcess()
    {
        var steps = StandardProcessDefinition.Steps.Select(s => s.Key == RequestMilestones.Approved ? s with { TargetWorkingDays = 2m } : s).ToList();

        Assert.Equal(At(12, 30, 15), ApprovalTiming.OfRequest(At(12, 28, 15), steps, [], Calendar, Now)!.DueAt);
        Assert.Null(ApprovalTiming.OfRequest(At(12, 28, 15), [], [], Calendar, Now));
    }

    [Theory]
    [InlineData(29, 10, 29, 14, 4 * 60, false)] // within the day
    [InlineData(29, 16, 30, 9, 2 * 60, false)] // one hour today, one tomorrow
    [InlineData(29, 14, 29, 10, 4 * 60, true)] // late the same day
    [InlineData(30, 9, 28, 16, 11 * 60, true)] // one hour, a whole day of nine, one hour
    public void AChangeStep_CountsOfficeHours(int nowDay, int nowHour, int dueDay, int dueHour, int minutes, bool overdue)
    {
        var time = ApprovalTiming.OfStep(At(12, dueDay, dueHour), 8, Calendar, At(12, nowDay, nowHour));

        Assert.Equal((minutes, overdue, 540), (time.Minutes, time.Overdue, time.MinutesPerDay));
    }

    [Fact]
    public void OfficeHoursBetween_IsTheInverseOfAdd()
    {
        var from = At(12, 30, 16);

        Assert.Equal(TimeSpan.FromHours(20), WorkingHours.Between(Calendar, from, WorkingHours.Add(Calendar, from, 20)));
        Assert.Equal(TimeSpan.Zero, WorkingHours.Between(Calendar, from, from.AddDays(-1)));
    }
}
