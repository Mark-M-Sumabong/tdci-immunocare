using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// The hub's tiles and the Quick Track presets (medical-request-tracking.md, decisions 4 and 5). Pure.

/// <summary>The tiles that group statuses. A tile and the table's filter use the same group, so they always agree.</summary>
public static class RequestStatusGroups
{
    /// <summary>Every open status but Scheduled.</summary>
    public static readonly IReadOnlyList<MedicalRequestStage> InProgress =
        [MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, MedicalRequestStage.InProgress, MedicalRequestStage.ForReview];

    public static readonly IReadOnlyList<MedicalRequestStage> Closed = [MedicalRequestStage.Rejected, MedicalRequestStage.Cancelled];

    /// <summary>What With Issues looks at.</summary>
    public static readonly IReadOnlyList<MedicalRequestStage> Open = [.. InProgress, MedicalRequestStage.Scheduled];
}

/// <summary>The submission days the tiles count, both included, on the company's calendar.</summary>
public sealed record DashboardRange(DateOnly From, DateOnly To)
{
    public const int DefaultDays = 30;

    /// <summary>The longest range: two years, so one request can't read everything there is.</summary>
    public const int MaxDays = 731;

    public int Days => To.DayNumber - From.DayNumber + 1;

    /// <summary>The range of the same length just before.</summary>
    public DashboardRange Previous => new(From.AddDays(-Days), From.AddDays(-1));

    /// <summary>The range to count; null with field errors when it isn't valid. Without a day, the last 30 days.</summary>
    public static DashboardRange? Create(DateOnly? from, DateOnly? to, DateOnly today, FieldErrors errors)
    {
        var end = to ?? today;
        if (end < DateOnly.MinValue.AddDays(MaxDays * 2) || from < DateOnly.MinValue.AddDays(MaxDays))
        {
            errors.Add("from", "Choose a later date.");
            return null;
        }

        var start = from ?? end.AddDays(1 - DefaultDays);
        if (start > end)
        {
            errors.Add("from", "The start date can't be after the end date.");
            return null;
        }

        var range = new DashboardRange(start, end);
        if (range.Days > MaxDays)
        {
            errors.Add("from", "Choose a period of at most two years.");
            return null;
        }

        return range;
    }
}

/// <param name="Previous">How many were submitted in the period before.</param>
/// <param name="ChangePercent">One decimal; null when the period before had none.</param>
public sealed record DashboardTotalView(int Count, int Previous, decimal? ChangePercent);

/// <param name="AverageDays">Working days from submission to completion, one decimal; null without any.</param>
/// <param name="Sample">How many completed requests it is taken from.</param>
public sealed record DashboardTurnaroundView(decimal? AverageDays, int Sample);

public sealed record RequestDashboardView(
    DateOnly From,
    DateOnly To,
    DashboardTotalView Total,
    int Scheduled,
    int InProgress,
    int Completed,
    int Closed,
    int WithIssues,
    DashboardTurnaroundView Turnaround,
    DateTimeOffset CalculatedAt);

/// <summary>Turns the store's counts into the tiles. Total = Scheduled + In Progress + Completed + Closed.</summary>
public static class RequestDashboardBuilder
{
    /// <param name="stages">The scope's requests submitted in the range, per status.</param>
    /// <param name="previousTotal">The same for <see cref="DashboardRange.Previous"/>.</param>
    /// <param name="withIssues">How many of them have an issue (<see cref="RequestIssueRules"/>).</param>
    /// <param name="turnaroundDays">The completed ones' stored <c>OverallDays</c>, where known.</param>
    public static RequestDashboardView Build(
        DashboardRange range,
        IReadOnlyDictionary<MedicalRequestStage, int> stages,
        int previousTotal,
        int withIssues,
        IReadOnlyCollection<decimal> turnaroundDays,
        DateTimeOffset now)
    {
        int Of(IEnumerable<MedicalRequestStage> group) => group.Sum(s => stages.GetValueOrDefault(s));

        var scheduled = stages.GetValueOrDefault(MedicalRequestStage.Scheduled);
        var inProgress = Of(RequestStatusGroups.InProgress);
        var completed = stages.GetValueOrDefault(MedicalRequestStage.Completed);
        var closed = Of(RequestStatusGroups.Closed);
        var total = scheduled + inProgress + completed + closed;
        return new RequestDashboardView(
            range.From,
            range.To,
            new DashboardTotalView(total, previousTotal, Change(total, previousTotal)),
            scheduled,
            inProgress,
            completed,
            closed,
            withIssues,
            new DashboardTurnaroundView(turnaroundDays.Count == 0 ? null : Round(turnaroundDays.Average()), turnaroundDays.Count),
            now);
    }

    public static decimal? Change(int count, int previous) => previous == 0 ? null : Round(100m * (count - previous) / previous);

    private static decimal Round(decimal value) => Math.Round(value, 1, MidpointRounding.AwayFromZero);
}

/// <summary>A Quick Track preset's filter.</summary>
/// <param name="Scope">The scope it always uses; null uses the one asked for.</param>
/// <param name="SubmittedWithinDays">Submitted in the last so many days, today included; null for no limit.</param>
/// <param name="ReadyForDeployment">Also limited by <see cref="QuickTrackPresets.IsReadyForDeployment"/>, and hidden without the outcome.</param>
public sealed record QuickTrackPreset(
    string Key,
    IReadOnlyList<MedicalRequestStage>? Stages,
    RequestScope? Scope = null,
    int? SubmittedWithinDays = null,
    bool ReadyForDeployment = false)
{
    /// <summary>The first submission day it takes; null for no limit.</summary>
    public DateOnly? SubmittedFrom(DateOnly today) => SubmittedWithinDays is { } days ? today.AddDays(1 - days) : null;
}

/// <summary>A request's outcome for Ready for Deployment, newest recording first by <see cref="RecordedAt"/>.</summary>
public sealed record RecordedOutcome(int RequestId, MedicalRequestStage Stage, MedicalClearance Clearance, DateOnly? ValidUntil, DateTimeOffset RecordedAt);

/// <summary>The presets, in the card's order.</summary>
public static class QuickTrackPresets
{
    public const string MyRecent = "my-recent";
    public const string InProgress = "in-progress";
    public const string PendingResults = "pending-results";
    public const string ForClearance = "for-clearance";
    public const string ReadyForDeployment = "ready-for-deployment";

    public static readonly IReadOnlyList<QuickTrackPreset> All =
    [
        new(MyRecent, null, RequestScope.My, SubmittedWithinDays: 7),
        new(InProgress, RequestStatusGroups.InProgress),
        new(PendingResults, [MedicalRequestStage.InProgress]),
        new(ForClearance, [MedicalRequestStage.ForReview]),
        new(ReadyForDeployment, [MedicalRequestStage.Completed], ReadyForDeployment: true),
    ];

    /// <summary>The presets a viewer sees: Ready for Deployment only with the outcome, because its list reveals who was cleared.</summary>
    /// <param name="canSeeOutcome">view-clearance or view-clinical-documents (R3).</param>
    public static IReadOnlyList<QuickTrackPreset> Visible(bool canSeeOutcome) => All.Where(p => canSeeOutcome || !p.ReadyForDeployment).ToList();

    /// <summary>The preset; null when there is none by that key, or the viewer may not see it (answered the same).</summary>
    public static QuickTrackPreset? Find(string? key, bool canSeeOutcome) =>
        Visible(canSeeOutcome).FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.Ordinal));

    /// <summary>
    /// Completed, Cleared, and valid today or later (without an end date it stays valid, as on the request's page). Not
    /// when the crew member has a newer recorded outcome other than Cleared, on any request. Conditionally Cleared never is.
    /// </summary>
    /// <param name="crewOutcomes">The crew member's recorded outcomes in the company, whether or not the viewer can open them: a yes here must be safe.</param>
    public static bool IsReadyForDeployment(RecordedOutcome outcome, IEnumerable<RecordedOutcome> crewOutcomes, DateOnly today) =>
        outcome is { Stage: MedicalRequestStage.Completed, Clearance: MedicalClearance.Cleared }
        && ClearanceReadinessResolver.Resolve(outcome.Clearance, outcome.ValidUntil, today) == ClearanceReadiness.ReadyForOnboarding
        && !crewOutcomes.Any(o => o.RequestId != outcome.RequestId && o.RecordedAt > outcome.RecordedAt && o.Clearance != MedicalClearance.Cleared);
}
