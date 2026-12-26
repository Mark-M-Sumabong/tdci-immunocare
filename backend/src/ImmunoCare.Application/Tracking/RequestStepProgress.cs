using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

/// <summary>
/// How far a request is: completed steps ÷ total steps of its own process snapshot, by the milestones Process Tracking
/// uses, so the list and the tab always agree.
/// </summary>
/// <param name="Current">The step in progress, with its responsible role; null once the request is completed or closed.</param>
public sealed record RequestStepProgress(int Completed, int Total, int Percent, ProcessStep? Current)
{
    /// <param name="steps">The snapshot's steps; null (older requests) uses <see cref="StandardProcessDefinition.Steps"/>.</param>
    public static RequestStepProgress Of(
        MedicalRequestStage stage, DateTimeOffset? requestedAt, IReadOnlyList<StatusChangeView> history, IReadOnlyList<ProcessStep>? steps)
    {
        steps ??= StandardProcessDefinition.Steps;
        var states = RequestWorkflow.Build(stage, requestedAt, history).ToDictionary(m => m.Key, m => m.State, StringComparer.Ordinal);
        var completed = steps.Count(s => states.GetValueOrDefault(s.Key, MilestoneState.Upcoming) == MilestoneState.Completed);
        var current = steps.FirstOrDefault(s => states.GetValueOrDefault(s.Key, MilestoneState.Upcoming) == MilestoneState.Current);
        return new RequestStepProgress(completed, steps.Count, PercentOf(completed, steps.Count), current);
    }

    /// <summary>A whole percent; 0 without steps.</summary>
    public static int PercentOf(int completed, int total) =>
        total == 0 ? 0 : (int)Math.Round(100m * completed / total, MidpointRounding.AwayFromZero);
}

/// <summary>An assignment or a crew reminder, as Process Tracking shows it (decision 8).</summary>
/// <param name="Id">The assignment's or reminder's id, unique within <paramref name="Kind"/>.</param>
/// <param name="ByName">Who did it.</param>
/// <param name="PersonName">For an assignment: who was assigned, or no longer is.</param>
public sealed record TrackingActivityFact(TrackingActivityKind Kind, int Id, DateTimeOffset At, string? ByName, string? PersonName = null);

public enum TrackingActivityKind
{
    Assigned,
    Unassigned,
    ReminderQueued,
}

/// <summary>Their <c>subEvent</c> rows, beside the change requests'. Texts are keys: <c>subEvents.{name}</c> and <c>subEvents.activity.{what}</c>.</summary>
public static class TrackingSubEvents
{
    /// <param name="history">The status history: a row sits under the step that was active when it happened.</param>
    public static IReadOnlyList<ProcessTrackingRowView> Rows(IEnumerable<TrackingActivityFact> facts, IReadOnlyList<StatusChangeView> history) =>
        facts
            .OrderBy(f => f.At)
            .ThenBy(f => f.Id)
            .Select(f =>
            {
                var (key, name, what) = f.Kind switch
                {
                    TrackingActivityKind.Assigned => ("assigned", "assignment", "assigned"),
                    TrackingActivityKind.Unassigned => ("unassigned", "assignment", "unassigned"),
                    _ => ("crew-reminder", "crew-reminder", "queued"),
                };
                return new ProcessTrackingRowView(
                    ChangeRequestSubEvents.Kind,
                    $"{key}-{f.Id}",
                    Number: 0,
                    Name: $"subEvents.{name}",
                    ProcessStepStatus.Completed,
                    new ProcessOwnerView(OwnerKinds.Person, f.ByName, null),
                    f.At,
                    new ProcessRemarkView(
                        $"subEvents.activity.{what}",
                        f.PersonName is { } person ? new Dictionary<string, string> { ["name"] = person } : null))
                {
                    ParentKey = ChangeRequestSubEvents.ParentKeyFor(StageAt(f.At, history)),
                };
            })
            .ToList();

    private static MedicalRequestStage StageAt(DateTimeOffset at, IReadOnlyList<StatusChangeView> history) =>
        history.Where(h => h.ChangedAt <= at).MaxBy(h => h.ChangedAt)?.ToStatus ?? MedicalRequestStage.PendingApproval;
}
