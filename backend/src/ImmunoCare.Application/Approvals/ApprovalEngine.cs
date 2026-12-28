using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;

namespace ImmunoCare.Application.Approvals;

// The approval engine's rules (medical-request-actions.md, Part 2, decision 1). Pure: no clock, no database.

/// <summary>
/// Office hours on the working calendar: 08:00 to 17:00 client time on working days (decision 1, marked for review).
/// The calendar itself counts whole days; due times are in working hours.
/// </summary>
public static class WorkingHours
{
    public static readonly TimeOnly DayStart = new(8, 0);
    public static readonly TimeOnly DayEnd = new(17, 0);

    /// <summary>The length of one working day in hours.</summary>
    public static int PerDay => (int)(DayEnd - DayStart).TotalHours;

    /// <summary>
    /// The instant <paramref name="hours"/> working hours after <paramref name="from"/>. Time outside office hours, on
    /// weekends and on the client's holidays doesn't count; starting outside office hours counts from the next opening.
    /// </summary>
    public static DateTimeOffset Add(WorkingCalendar calendar, DateTimeOffset from, int hours)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        ArgumentOutOfRangeException.ThrowIfNegative(hours);
        if (hours == 0)
        {
            return from;
        }

        var left = TimeSpan.FromHours(hours);
        var cursor = from;
        while (true)
        {
            var day = calendar.DateOf(cursor);
            if (calendar.IsWorkingDay(day))
            {
                var open = At(calendar, day, DayStart);
                var close = At(calendar, day, DayEnd);
                if (cursor < open)
                {
                    cursor = open;
                }

                if (cursor < close)
                {
                    var available = close - cursor;
                    if (left <= available)
                    {
                        return cursor + left;
                    }

                    left -= available;
                }
            }

            cursor = At(calendar, day.AddDays(1), TimeOnly.MinValue);
        }
    }

    /// <summary>The office hours between two instants, counted as <see cref="Add"/> does; zero when <paramref name="to"/> isn't later.</summary>
    public static TimeSpan Between(WorkingCalendar calendar, DateTimeOffset from, DateTimeOffset to)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var total = TimeSpan.Zero;
        for (var day = calendar.DateOf(from); from < to && day <= calendar.DateOf(to); day = day.AddDays(1))
        {
            if (!calendar.IsWorkingDay(day))
            {
                continue;
            }

            var open = At(calendar, day, DayStart);
            var close = At(calendar, day, DayEnd);
            var start = from > open ? from : open;
            var end = to < close ? to : close;
            if (end > start)
            {
                total += end - start;
            }
        }

        return total;
    }

    private static DateTimeOffset At(WorkingCalendar calendar, DateOnly date, TimeOnly time)
    {
        var local = date.ToDateTime(time, DateTimeKind.Unspecified);
        return new DateTimeOffset(local, calendar.Zone.GetUtcOffset(local));
    }
}

/// <summary>The condition codes a policy may carry (decision 1).</summary>
public static class ApprovalConditions
{
    public const string Always = "always";
    public const string MaterialChange = "material-change";
    public const string RequestApproved = "request-approved";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal) { Always, MaterialChange, RequestApproved };

    /// <summary>Whether a condition holds. Null means always; an unknown code never holds, so a typo can't widen a policy.</summary>
    public static bool Holds(string? code, ApprovalFacts facts) => code switch
    {
        null or Always => true,
        MaterialChange => facts.MaterialChange,
        RequestApproved => facts.RequestApproved,
        _ => false,
    };
}

/// <summary>What a policy's condition is evaluated against.</summary>
/// <param name="MaterialChange">An Edit changes a field that needs approval (decision 5).</param>
/// <param name="RequestApproved">The request has passed its own approval (Approved or later).</param>
public sealed record ApprovalFacts(bool MaterialChange = false, bool RequestApproved = false);

/// <summary>The person trying to decide a step: their id and their role codes in the request's client.</summary>
public sealed record Approver(int UserId, IReadOnlySet<string> RoleCodes);

/// <summary>Why a decision is refused, if it is (each maps to a response in the API).</summary>
public enum DecisionCheck
{
    Allowed,

    /// <summary>409 <c>approval-finished</c>: approved, rejected or withdrawn already.</summary>
    Finished,

    /// <summary>409 <c>step-not-active</c>: another level is waiting (an earlier one, or this one is decided).</summary>
    NotActive,

    /// <summary>403 <c>not-approver</c>: the user doesn't fit the step.</summary>
    NotApprover,

    /// <summary>403 <c>own-change-request</c>: nobody decides their own change request.</summary>
    OwnChangeRequest,

    /// <summary>400 <c>wrong-step-kind</c>: approving an Acknowledge step, or acknowledging an Approve step.</summary>
    WrongKind,
}

/// <summary>A step as shown: waiting, pending (maybe overdue), or decided.</summary>
public enum ApprovalStepStatus
{
    /// <summary>A later level: not active yet.</summary>
    Waiting,
    Pending,
    Approved,
    Rejected,
    Acknowledged,

    /// <summary>Never reached: the instance was rejected or withdrawn before it.</summary>
    Skipped,
}

/// <param name="ActivatedAt">When it became active; null while waiting or skipped.</param>
/// <param name="DueAt">Activation plus the step's working hours; null when it never became active.</param>
/// <param name="Overdue">Still pending after its due time, worked out on read.</param>
public sealed record ApprovalStepState(
    ApprovalStepSpec Step,
    ApprovalStepStatus Status,
    DateTimeOffset? ActivatedAt,
    DateTimeOffset? DueAt,
    bool Overdue,
    int? DecidedBy,
    DateTimeOffset? DecidedAt);

public static class ApprovalEngine
{
    public const string NoPolicy = "no-approval-policy";
    public const string ApproverNotFound = "approver-not-found";

    /// <summary>The first active policy, by order, for the action whose condition holds; null when none does.</summary>
    public static ApprovalPolicy? Resolve(IEnumerable<ApprovalPolicy> policies, ApprovalActionType action, ApprovalFacts facts) =>
        policies
            .Where(p => p.IsActive && p.ActionType == action && ApprovalConditions.Holds(p.ConditionCode, facts))
            .OrderBy(p => p.Order)
            .ThenBy(p => p.Id)
            .FirstOrDefault();

    /// <summary>
    /// Why a policy can't be started, or null. It needs steps with distinct levels, and every step must name someone the
    /// engine can route to: a role, a user, but not the requester's manager (users have none yet).
    /// </summary>
    public static string? CannotStart(ApprovalPolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        if (policy.Steps.Count == 0 || policy.Steps.Select(s => s.Level).Distinct().Count() != policy.Steps.Count)
        {
            return NoPolicy;
        }

        return policy.Steps.Any(s => s.ApproverKind switch
        {
            ApproverKind.Role => string.IsNullOrWhiteSpace(s.ApproverRoleCode),
            ApproverKind.User => s.ApproverUserId is null,
            _ => true,
        })
            ? ApproverNotFound
            : null;
    }

    /// <summary>Whether a person fits a step: holds its role, or is the named user.</summary>
    public static bool Fits(ApprovalStepSpec step, Approver approver)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(approver);
        return step.ApproverKind switch
        {
            ApproverKind.Role => step.RoleCode is { } role && approver.RoleCodes.Contains(role),
            ApproverKind.User => step.UserId == approver.UserId,
            _ => false,
        };
    }

    /// <summary>Whether <paramref name="approver"/> may record <paramref name="decision"/> on <paramref name="level"/>.</summary>
    /// <param name="requesterId">The change request's submitter: never an approver of it.</param>
    public static DecisionCheck Check(ApprovalInstance instance, int level, ApprovalDecisionKind decision, Approver approver, int? requesterId)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(approver);
        if (!instance.IsPending)
        {
            return DecisionCheck.Finished;
        }

        var step = instance.Current!;
        if (step.Level != level)
        {
            return DecisionCheck.NotActive;
        }

        if (requesterId == approver.UserId)
        {
            return DecisionCheck.OwnChangeRequest;
        }

        if (!Fits(step, approver))
        {
            return DecisionCheck.NotApprover;
        }

        return decision switch
        {
            ApprovalDecisionKind.Approved when step.Kind != ApprovalStepKind.Approve => DecisionCheck.WrongKind,
            ApprovalDecisionKind.Acknowledged when step.Kind != ApprovalStepKind.Acknowledge => DecisionCheck.WrongKind,
            _ => DecisionCheck.Allowed,
        };
    }

    /// <summary>When the active step is due: its activation plus its working hours.</summary>
    public static DateTimeOffset? DueAt(ApprovalInstance instance, WorkingCalendar calendar) =>
        instance.Current is { } step ? WorkingHours.Add(calendar, instance.LevelActivatedAt, step.DueWorkingHours) : null;

    /// <summary>Every step of the instance as shown, in level order, with due and overdue worked out at <paramref name="now"/>.</summary>
    public static IReadOnlyList<ApprovalStepState> States(
        ApprovalInstance instance, IEnumerable<ApprovalStepDecision> decisions, WorkingCalendar calendar, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(instance);
        ArgumentNullException.ThrowIfNull(calendar);
        var final = decisions
            .Where(d => d.InstanceId == instance.Id && d.Decision != ApprovalDecisionKind.Commented)
            .GroupBy(d => d.Level)
            .ToDictionary(g => g.Key, g => g.OrderBy(d => d.DecidedAt).Last());

        var states = new List<ApprovalStepState>();
        DateTimeOffset? activatedAt = instance.StartedAt;
        foreach (var step in instance.Steps.OrderBy(s => s.Level))
        {
            if (final.TryGetValue(step.Level, out var decision))
            {
                var status = decision.Decision switch
                {
                    ApprovalDecisionKind.Approved => ApprovalStepStatus.Approved,
                    ApprovalDecisionKind.Acknowledged => ApprovalStepStatus.Acknowledged,
                    _ => ApprovalStepStatus.Rejected,
                };
                states.Add(new ApprovalStepState(step, status, activatedAt, Due(step, activatedAt, calendar), false, decision.DecidedBy, decision.DecidedAt));
                activatedAt = status == ApprovalStepStatus.Rejected ? null : decision.DecidedAt;
                continue;
            }

            if (instance.IsPending && step.Level == instance.CurrentLevel)
            {
                var due = WorkingHours.Add(calendar, instance.LevelActivatedAt, step.DueWorkingHours);
                states.Add(new ApprovalStepState(step, ApprovalStepStatus.Pending, instance.LevelActivatedAt, due, now > due, null, null));
                activatedAt = null;
                continue;
            }

            states.Add(new ApprovalStepState(
                step, instance.IsPending ? ApprovalStepStatus.Waiting : ApprovalStepStatus.Skipped, null, null, false, null, null));
            activatedAt = null;
        }

        return states;
    }

    private static DateTimeOffset? Due(ApprovalStepSpec step, DateTimeOffset? activatedAt, WorkingCalendar calendar) =>
        activatedAt is { } at ? WorkingHours.Add(calendar, at, step.DueWorkingHours) : null;
}
