using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>One stored status transition, as the workflow reads it.</summary>
/// <param name="ChangedBy">The user who made the change; null for system changes and when not read.</param>
/// <param name="Note">The note, or a rejection's reason; null when there is none or it wasn't read.</param>
/// <param name="ActorRoles">That user's roles then (the journal's snapshot); null without a journal row or when not read.</param>
public sealed record StatusChangeView(
    MedicalRequestStage? FromStatus,
    MedicalRequestStage ToStatus,
    DateTimeOffset ChangedAt,
    int? ChangedBy = null,
    string? Note = null,
    string? ActorRoles = null);

/// <summary>A workflow milestone: completed once the request has reached <see cref="ReachedAt"/>.</summary>
/// <param name="Key">The browser's text key, e.g. <c>clinic-scheduled</c>. Never rename one.</param>
public sealed record RequestMilestone(string Key, MedicalRequestStage ReachedAt);

/// <summary>
/// The six workflow milestones (medical-request-detail.md, section 4), in order. One static config for the Step 5
/// confirmation timeline and the request detail page's tracker and timeline; the texts are the browser's, by key.
/// </summary>
public static class RequestMilestones
{
    public const string Created = "created";
    public const string Approved = "approved";
    public const string ClinicScheduled = "clinic-scheduled";
    public const string MedicalExamination = "medical-examination";
    public const string ResultsClearance = "results-clearance";
    public const string FitToWork = "fit-to-work";

    public static readonly IReadOnlyList<RequestMilestone> All =
    [
        new(Created, MedicalRequestStage.PendingApproval),
        new(Approved, MedicalRequestStage.Approved),
        new(ClinicScheduled, MedicalRequestStage.Scheduled),
        new(MedicalExamination, MedicalRequestStage.InProgress),
        new(ResultsClearance, MedicalRequestStage.ForReview),
        new(FitToWork, MedicalRequestStage.Completed),
    ];

    /// <summary>The order of the stages on the way to completion; Draft, Rejected and Cancelled have no place in it.</summary>
    private static readonly MedicalRequestStage[] Progress = All.Select(m => m.ReachedAt).ToArray();

    /// <summary>The stage's place in the workflow; -1 for Draft, Rejected and Cancelled.</summary>
    public static int Rank(MedicalRequestStage stage) => Array.IndexOf(Progress, stage);
}

[JsonConverter(typeof(JsonStringEnumConverter<MilestoneState>))]
public enum MilestoneState
{
    [JsonStringEnumMemberName("completed")]
    Completed,

    /// <summary>The step the request is at now (the first one not completed).</summary>
    [JsonStringEnumMemberName("current")]
    Current,

    [JsonStringEnumMemberName("upcoming")]
    Upcoming,

    /// <summary>The step a rejected or cancelled request stopped at; it will not be reached.</summary>
    [JsonStringEnumMemberName("stopped")]
    Stopped,
}

/// <param name="ActualAt">When the milestone was reached (from the status history); null until then, and for old requests without history.</param>
/// <param name="ExpectedOn">A date the data gives for a milestone not reached yet (the appointment for the examination); never an actual date.</param>
/// <param name="ActorUserId">Who made the change that completed it; null when unknown.</param>
public sealed record WorkflowMilestone(string Key, MilestoneState State, DateTimeOffset? ActualAt, DateOnly? ExpectedOn, int? ActorUserId);

/// <summary>Builds a request's milestones from its status and status history.</summary>
public static class RequestWorkflow
{
    /// <summary>
    /// The history that still stands. A move to another clinic takes a request back from Clinic Scheduled to Approved
    /// (request actions, X-4): the confirmation before it no longer counts, and the way back isn't an approval. Everything
    /// that asks when a milestone was reached, or by whom, asks this; the full history is for the Audit Trail.
    /// </summary>
    public static IReadOnlyList<StatusChangeView> Standing(IReadOnlyList<StatusChangeView> history)
    {
        var undoneAt = history.Where(WentBack).Select(h => (DateTimeOffset?)h.ChangedAt).Max();
        return undoneAt is null
            ? history
            : [.. history.Where(h => !WentBack(h) && !(h.ToStatus == MedicalRequestStage.Scheduled && h.ChangedAt <= undoneAt))];
    }

    private static bool WentBack(StatusChangeView change) =>
        change is { FromStatus: MedicalRequestStage.Scheduled, ToStatus: MedicalRequestStage.Approved };

    /// <param name="stage">The request's current status.</param>
    /// <param name="submittedAt"><c>RequestedAt</c>: the "created" time for requests that predate the status history.</param>
    /// <param name="history">The stored status changes, in any order.</param>
    /// <param name="appointmentDate">The appointment, if any: the examination's expected date until it starts.</param>
    public static IReadOnlyList<WorkflowMilestone> Build(
        MedicalRequestStage stage,
        DateTimeOffset? submittedAt,
        IReadOnlyList<StatusChangeView> history,
        DateOnly? appointmentDate = null)
    {
        history = Standing(history);

        // The furthest milestone reached: the current stage's, or one in the history (a cancelled or rejected request
        // keeps the milestones it completed before it ended).
        var reached = history.Select(h => RequestMilestones.Rank(h.ToStatus)).Append(RequestMilestones.Rank(stage)).Max();
        var ended = stage is MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled;
        var open = stage != MedicalRequestStage.Draft && !ended;

        var items = new List<WorkflowMilestone>(RequestMilestones.All.Count);
        var nextGiven = false;
        for (var rank = 0; rank < RequestMilestones.All.Count; rank++)
        {
            var milestone = RequestMilestones.All[rank];
            if (rank <= reached)
            {
                var change = history.Where(h => h.ToStatus == milestone.ReachedAt).MinBy(h => h.ChangedAt);
                var at = change?.ChangedAt ?? (milestone.ReachedAt == MedicalRequestStage.PendingApproval ? submittedAt : null);
                items.Add(new WorkflowMilestone(milestone.Key, MilestoneState.Completed, at, null, change?.ChangedBy));
                continue;
            }

            var expected = milestone.Key == RequestMilestones.MedicalExamination && open ? appointmentDate : null;
            var state = MilestoneState.Upcoming;
            if (!nextGiven && stage != MedicalRequestStage.Draft)
            {
                state = ended ? MilestoneState.Stopped : MilestoneState.Current;
                nextGiven = true;
            }

            items.Add(new WorkflowMilestone(milestone.Key, state, null, expected, null));
        }

        return items;
    }
}
