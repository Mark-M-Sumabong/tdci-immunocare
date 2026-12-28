using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;

namespace ImmunoCare.Application.Approvals;

// The Approvals queue's tiles (medical-request-actions.md, Part 3, decision 10). Days are the company's. A figure
// without data is null, never 0, and a comparison that can't be made is left out. Pure, but for the service at the end.

/// <summary>The windows the figures use, from one moment.</summary>
/// <param name="PreviousWorkingDay">The last working day before today.</param>
/// <param name="AverageFrom">The start of the last seven days, today included.</param>
/// <param name="PreviousAverageFrom">The start of the seven days before those.</param>
public sealed record ApprovalsPeriods(
    DateTimeOffset Now, DateTimeOffset Today, DateOnly PreviousWorkingDay, DateTimeOffset AverageFrom, DateTimeOffset PreviousAverageFrom)
{
    public const int AverageDays = 7;

    public static ApprovalsPeriods At(WorkingCalendar calendar, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var today = calendar.DateOf(now);
        var before = today.AddDays(-1);
        while (!calendar.IsWorkingDay(before))
        {
            before = before.AddDays(-1);
        }

        return new ApprovalsPeriods(
            now, calendar.StartOf(today), before, calendar.StartOf(today.AddDays(1 - AverageDays)), calendar.StartOf(today.AddDays(1 - (2 * AverageDays))));
    }
}

/// <summary>An approved new request.</summary>
public sealed record ApprovedRequestFact(DateTimeOffset SubmittedAt, DateTimeOffset ApprovedAt, IReadOnlyList<PausedInterval> Paused);

/// <param name="PendingAtDayStart">The new requests that waited for the user when today began.</param>
/// <param name="Approved">Those approved since the earliest window began, in the scope.</param>
/// <param name="TeamSla">The open requests' SLA facts for Team SLA Status; null when the user has no team and can't see everything.</param>
public sealed record ApprovalsDashboardFacts(
    int PendingAtDayStart,
    IReadOnlyList<ApprovedRequestFact> Approved,
    int EscalatedNow,
    int EscalatedAtDayStart,
    IReadOnlyList<SlaFacts>? TeamSla);

/// <param name="Previous">Null when there is nothing to compare with.</param>
public sealed record ApprovalsCountView(int Count, int? Previous);

/// <param name="Previous">When today began; new requests only, so it compares with <paramref name="NewRequests"/>.</param>
public sealed record PendingCountView(int Count, int NewRequests, int Changes, int Previous);

/// <param name="Minutes">Working minutes; null without an approval in the window.</param>
/// <param name="Sample">How many approvals it is taken from.</param>
public sealed record ApprovalTimeView(int? Minutes, int Sample, int? PreviousMinutes, int MinutesPerDay);

/// <param name="Percent">On Track ÷ requests whose clock runs; null without one.</param>
public sealed record TeamSlaView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<RequestScope>))] RequestScope Scope, int OnTrack, int Running, int? Percent);

/// <param name="TeamSla">Null when the tile doesn't apply to the user.</param>
public sealed record ApprovalsDashboardView(
    PendingCountView Pending,
    ApprovalsCountView ApprovedToday,
    ApprovalsCountView Escalated,
    ApprovalTimeView ApprovalTime,
    int Urgent,
    TeamSlaView? TeamSla,
    DateTimeOffset CalculatedAt);

public static class ApprovalsDashboardBuilder
{
    /// <summary>"My team" for Team SLA Status: the user's units; without any, everything when they may see it.</summary>
    public static RequestScope? TeamScope(bool canViewTeam, bool canViewAll, bool hasUnits) =>
        canViewTeam && hasUnits ? RequestScope.Team
        : canViewAll ? RequestScope.All
        : null;

    /// <param name="pending">What the user can decide now, without a filter.</param>
    public static ApprovalsDashboardView Build(
        IReadOnlyList<WorklistEntry> pending, ApprovalsDashboardFacts facts, RequestScope? teamScope, ApprovalsPeriods periods, WorkingCalendar calendar)
    {
        var changes = pending.Count(p => p.Change is not null);
        var (minutes, sample) = Average(facts.Approved.Where(a => a.ApprovedAt >= periods.AverageFrom && a.ApprovedAt <= periods.Now), calendar);
        var (before, _) = Average(facts.Approved.Where(a => a.ApprovedAt >= periods.PreviousAverageFrom && a.ApprovedAt < periods.AverageFrom), calendar);
        return new ApprovalsDashboardView(
            new PendingCountView(pending.Count, pending.Count - changes, changes, facts.PendingAtDayStart),
            new ApprovalsCountView(
                facts.Approved.Count(a => a.ApprovedAt >= periods.Today && a.ApprovedAt <= periods.Now),
                facts.Approved.Count(a => calendar.DateOf(a.ApprovedAt) == periods.PreviousWorkingDay)),
            new ApprovalsCountView(facts.EscalatedNow, facts.EscalatedAtDayStart),
            new ApprovalTimeView(minutes, sample, before, ApprovalTiming.RequestMinutesPerDay),
            pending.Count(p => ApprovalWorklist.UrgentOnes.Contains(p.Priority)),
            teamScope is { } scope && facts.TeamSla is { } sla ? Team(scope, sla, periods.Now, calendar) : null,
            periods.Now);
    }

    private static (int? Minutes, int Sample) Average(IEnumerable<ApprovedRequestFact> approved, WorkingCalendar calendar)
    {
        var days = approved.Select(a => ApprovalTiming.WorkingDaysTaken(a.SubmittedAt, a.ApprovedAt, a.Paused, calendar)).ToList();
        return days.Count == 0
            ? (null, 0)
            : ((int)Math.Round(days.Average() * ApprovalTiming.RequestMinutesPerDay, MidpointRounding.AwayFromZero), days.Count);
    }

    /// <summary>Requests still waiting for approval have no running clock, so they aren't counted.</summary>
    private static TeamSlaView Team(RequestScope scope, IReadOnlyList<SlaFacts> facts, DateTimeOffset now, WorkingCalendar calendar)
    {
        var running = facts
            .Select(f => SlaCalculator.Calculate(f, calendar, now).Status)
            .Where(s => s is SlaStatus.OnTrack or SlaStatus.AtRisk or SlaStatus.Breached)
            .ToList();
        var onTrack = running.Count(s => s == SlaStatus.OnTrack);
        return new TeamSlaView(
            scope, onTrack, running.Count, running.Count == 0 ? null : (int)Math.Round(100m * onTrack / running.Count, MidpointRounding.AwayFromZero));
    }
}

// ---- The store and the service ----

public interface IApprovalsDashboardStore
{
    /// <summary>Whether the user is in any requesting unit now.</summary>
    Task<bool> HasUnitsAsync(int userId, CancellationToken cancellationToken);

    /// <summary>The figures' facts: approvals and escalations in <see cref="RequestScope.Accessible"/>, the SLA in <paramref name="teamScope"/>.</summary>
    Task<ApprovalsDashboardFacts> FactsAsync(
        RequestScopeViewer viewer, RequestScope? teamScope, ApprovalsPeriods periods, WorkingCalendar calendar, CancellationToken cancellationToken);
}

public interface IApprovalsDashboard
{
    /// <summary><c>GET approvals/dashboard</c>, kept for a minute per user; null when nobody is signed in.</summary>
    /// <param name="fresh">Counts now, for the page right after a decision.</param>
    Task<ApprovalsDashboardView?> GetAsync(bool fresh, CancellationToken cancellationToken);
}

public sealed class ApprovalsDashboardService(
    IApprovalsDashboardStore store,
    IApprovalWorklistQueries worklist,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IApprovalsDashboard
{
    private sealed record Key(int ClientId, int UserId, bool CanApprove, bool CanViewTeam, bool CanViewAll, DateOnly Today);

    public async Task<ApprovalsDashboardView?> GetAsync(bool fresh, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId || currentUser.UserId is not { } userId)
        {
            return null;
        }

        var viewer = RequestScopeViewer.From(userId, permissions);
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        return await cache.GetAsync(
            new Key(clientId, userId, viewer.CanApprove, viewer.CanViewTeam, viewer.CanViewAll, calendar.DateOf(now)),
            () => CountAsync(viewer, calendar, now, cancellationToken),
            fresh);
    }

    private async Task<ApprovalsDashboardView> CountAsync(
        RequestScopeViewer viewer, WorkingCalendar calendar, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var periods = ApprovalsPeriods.At(calendar, now);
        var hasUnits = viewer.CanViewTeam && await store.HasUnitsAsync(viewer.UserId, cancellationToken);
        var teamScope = ApprovalsDashboardBuilder.TeamScope(viewer.CanViewTeam, viewer.CanViewAll, hasUnits);
        return ApprovalsDashboardBuilder.Build(
            await worklist.PendingAsync(cancellationToken),
            await store.FactsAsync(viewer, teamScope, periods, calendar, cancellationToken),
            teamScope,
            periods,
            calendar);
    }
}
