using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// How long an approval has left (medical-request-actions.md, Part 3, decision 7 and finding F13). Pure.

/// <summary>Time that doesn't count towards an approval's target: a clarification, from sending to its answer.</summary>
/// <param name="To">Null while it still waits.</param>
public sealed record PausedInterval(DateTimeOffset From, DateTimeOffset? To);

/// <summary>An approval's time, for the queue's bar and its "4h left".</summary>
/// <param name="DueAt">Null while paused, as it moves until the answer; but one that passed before the pause stays.</param>
/// <param name="Minutes">Working minutes left, or past the due time when <paramref name="Overdue"/>.</param>
/// <param name="MinutesPerDay">What one working day is in these minutes: 1,440 for new requests, 540 (office hours) for change steps.</param>
/// <param name="Percent">The share of the target used, 0 to 100.</param>
public sealed record ApprovalTimeLeft(DateTimeOffset? DueAt, int Minutes, int TargetMinutes, int MinutesPerDay, bool Overdue, bool Paused, int Percent);

public static class ApprovalTiming
{
    /// <summary>A working day in minutes for new requests, which count whole days (<see cref="WorkingCalendar.WorkingTimeInDays"/>).</summary>
    public const int RequestMinutesPerDay = 24 * 60;

    /// <summary>A working day in minutes for change steps, which count office hours.</summary>
    public static int StepMinutesPerDay => WorkingHours.PerDay * 60;

    /// <summary>The Approval step's target in the request's own process; the standard one without a snapshot. As With Issues reads it.</summary>
    public static decimal? TargetDays(IReadOnlyList<ProcessStep>? steps) =>
        (steps ?? StandardProcessDefinition.Steps).FirstOrDefault(s => s.Key == RequestMilestones.Approved)?.TargetWorkingDays;

    /// <summary>
    /// A new request's time. It is overdue exactly when With Issues says "approval overdue"
    /// (<see cref="Tracking.RequestIssueRules"/>), apart from paused time. Null when its process has no Approval step.
    /// </summary>
    public static ApprovalTimeLeft? OfRequest(
        DateTimeOffset submittedAt, IReadOnlyList<ProcessStep>? steps, IReadOnlyList<PausedInterval> paused, WorkingCalendar calendar, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(paused);
        ArgumentNullException.ThrowIfNull(calendar);
        if (TargetDays(steps) is not { } target)
        {
            return null;
        }

        // Time that ran out before a question was asked stays run out, so the counted time is walked in order.
        var left = target;
        var from = submittedAt;
        DateTimeOffset? due = null;
        var waiting = false;
        foreach (var interval in paused.OrderBy(p => p.From))
        {
            var used = calendar.WorkingTimeInDays(from, interval.From);
            if (due is null && used >= left)
            {
                due = calendar.AddWorkingTime(from, left);
            }

            left -= used;
            if (interval.To is not { } to)
            {
                waiting = true;
                break;
            }

            from = to > from ? to : from;
        }

        if (!waiting)
        {
            due ??= calendar.AddWorkingTime(from, left);
            left -= calendar.WorkingTimeInDays(from, now);
        }

        return Build(due, (double)(left * RequestMinutesPerDay), (double)(target * RequestMinutesPerDay), RequestMinutesPerDay, waiting);
    }

    /// <summary>A change step's time, in office hours, as the step's due time is set.</summary>
    public static ApprovalTimeLeft OfStep(DateTimeOffset dueAt, int dueWorkingHours, WorkingCalendar calendar, DateTimeOffset now)
    {
        var overdue = now > dueAt;
        var minutes = (overdue ? WorkingHours.Between(calendar, dueAt, now) : WorkingHours.Between(calendar, now, dueAt)).TotalMinutes;
        var target = dueWorkingHours * 60;
        return new ApprovalTimeLeft(dueAt, (int)minutes, target, StepMinutesPerDay, overdue, Paused: false, Share(target, overdue ? 0 : minutes));
    }

    /// <summary>Submission to decision in working days, without the paused time.</summary>
    public static decimal WorkingDaysTaken(DateTimeOffset submittedAt, DateTimeOffset decidedAt, IReadOnlyList<PausedInterval> paused, WorkingCalendar calendar)
    {
        var total = calendar.WorkingTimeInDays(submittedAt, decidedAt);
        foreach (var interval in paused)
        {
            var to = interval.To is { } end && end < decidedAt ? end : decidedAt;
            total -= calendar.WorkingTimeInDays(interval.From, to);
        }

        return Math.Max(0m, total);
    }

    /// <summary>A share of a day such as 26/24 isn't exact, so whole minutes are taken after the last decimals are rounded away.</summary>
    private static ApprovalTimeLeft Build(DateTimeOffset? due, double left, double target, int perDay, bool paused) =>
        new(due, (int)Math.Floor(Math.Round(Math.Abs(left), 6)), (int)target, perDay, left < 0, paused, Share(target, Math.Max(0, left)));

    private static int Share(double target, double left) =>
        target <= 0 ? 100 : (int)Math.Clamp(Math.Floor(100 * (target - left) / target), 0, 100);
}
