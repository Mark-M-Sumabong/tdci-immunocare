using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>A request's SLA status (medical-request-detail.md, decision 2). Sent by name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SlaStatus>))]
public enum SlaStatus
{
    /// <summary>Not approved yet: the clock starts at approval.</summary>
    NotStarted,

    OnTrack,

    /// <summary>Running, with at most <see cref="SlaCalculator.AtRiskMinimumDays"/> or <see cref="SlaCalculator.AtRiskShare"/> of the target left.</summary>
    AtRisk,

    /// <summary>Not finished by the due time (open and overdue, or completed late).</summary>
    Breached,

    /// <summary>Completed by the due time.</summary>
    Met,

    /// <summary>Rejected or cancelled: no SLA applies.</summary>
    NotApplicable,
}

/// <summary>What the SLA needs to know about a request.</summary>
/// <param name="ApprovedAt">When it reached Approved (status history); null if not approved, or approved before the history existed.</param>
/// <param name="RequestedAt">When it was submitted: the start for requests past approval with no approval time (older data).</param>
/// <param name="TargetWorkingDays">The purpose's target (<see cref="SlaCalculator.DefaultTargetWorkingDays"/> when it has none).</param>
public sealed record SlaFacts(
    MedicalRequestStage Stage,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? RequestedAt,
    DateTimeOffset? CompletedAt,
    int TargetWorkingDays);

/// <param name="Days">Working days, one decimal, rounded down.</param>
/// <param name="Overdue">True: <see cref="Days"/> is how long past the due time it is.</param>
public sealed record SlaRemaining(decimal Days, bool Overdue);

/// <param name="StartedAt">When the clock started; null before approval.</param>
/// <param name="DueDate">The last working day of the SLA (it ends at the end of that day, on the client's clock).</param>
/// <param name="Remaining">For an open request with a running clock; null otherwise.</param>
/// <param name="ElapsedDays">
/// Working days used (section 9, A5), one decimal: open, target − remaining (never below 0); overdue, target +
/// overdue; completed, from the window start to completion, rounded down. Null before approval, rejected or cancelled.
/// </param>
public sealed record SlaResult(
    SlaStatus Status,
    int TargetWorkingDays,
    DateTimeOffset? StartedAt,
    DateOnly? DueDate,
    SlaRemaining? Remaining,
    decimal? ElapsedDays = null);

/// <summary>
/// The SLA calculation (medical-request-detail.md, decision 2). Pure: the calendar and the current time are passed in.
/// The clock starts at approval; the due time is the end of the Nth working day after the approval day, on the
/// client's clock; the clock stops at Completed.
/// </summary>
public static class SlaCalculator
{
    public const int DefaultTargetWorkingDays = 5;

    /// <summary>At Risk when at most this many working days are left…</summary>
    public const decimal AtRiskMinimumDays = 1m;

    /// <summary>…or at most this share of the target, whichever is larger.</summary>
    public const decimal AtRiskShare = 0.2m;

    public static SlaResult Calculate(SlaFacts facts, WorkingCalendar calendar, DateTimeOffset now)
    {
        var target = facts.TargetWorkingDays > 0 ? facts.TargetWorkingDays : DefaultTargetWorkingDays;
        if (facts.Stage is MedicalRequestStage.Draft or MedicalRequestStage.PendingApproval)
        {
            return new SlaResult(SlaStatus.NotStarted, target, null, null, null);
        }

        // Approved and later: the approval time, or the submission time for requests that predate approvals.
        var startedAt = facts.ApprovedAt ?? facts.RequestedAt;
        if (startedAt is not { } start)
        {
            var ended = facts.Stage is MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled;
            return new SlaResult(ended ? SlaStatus.NotApplicable : SlaStatus.NotStarted, target, null, null, null);
        }

        var dueDate = calendar.AddWorkingDays(calendar.DateOf(start), target);
        var dueEnd = calendar.StartOf(dueDate.AddDays(1));

        switch (facts.Stage)
        {
            case MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled:
                return new SlaResult(SlaStatus.NotApplicable, target, startedAt, dueDate, null);
            case MedicalRequestStage.Completed:
                var finished = facts.CompletedAt ?? now;
                // The window starts with the first working day after approval: the approval day doesn't count.
                var windowStart = calendar.StartOf(calendar.DateOf(start).AddDays(1));
                var used = RoundDown(calendar.WorkingTimeInDays(windowStart, finished));
                return new SlaResult(finished < dueEnd ? SlaStatus.Met : SlaStatus.Breached, target, startedAt, dueDate, null, used);
        }

        if (now >= dueEnd)
        {
            var overdue = RoundDown(calendar.WorkingTimeInDays(dueEnd, now));
            return new SlaResult(SlaStatus.Breached, target, startedAt, dueDate, new SlaRemaining(overdue, Overdue: true), target + overdue);
        }

        var left = RoundDown(calendar.WorkingTimeInDays(now, dueEnd));
        var atRisk = left <= Math.Max(AtRiskMinimumDays, AtRiskShare * target);
        // On the approval day itself the remaining time can exceed the target; elapsed is then 0.
        var elapsed = Math.Max(0m, target - left);
        return new SlaResult(
            atRisk ? SlaStatus.AtRisk : SlaStatus.OnTrack, target, startedAt, dueDate, new SlaRemaining(left, Overdue: false), elapsed);
    }

    private static decimal RoundDown(decimal days) => Math.Floor(days * 10m) / 10m;
}
