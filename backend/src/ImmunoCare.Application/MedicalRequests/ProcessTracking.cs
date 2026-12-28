using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Process Tracking tab (medical-request-process-tracking.md; contract in medical-request-detail.md, section 15):
// the milestone targets (D2), the step statuses (D3), the owners (D4), the remarks (D5) and the four sections. Pure:
// the calendar and the clock are passed in.

// ---- Facts ----

/// <summary>What the store reads for the tab, besides the shared facts.</summary>
/// <param name="DraftCreatedAt">When the draft was created: the start of the first two targets (D2).</param>
/// <param name="SnapshotSteps">The snapshot's steps JSON; null for a request without a snapshot.</param>
/// <param name="ChangeRequests">Its submitted change requests, for the <c>subEvent</c> rows (actions X-8).</param>
public sealed record ProcessTrackingData(DateTimeOffset DraftCreatedAt, string? SnapshotSteps, IReadOnlyList<Approvals.ChangeRequestFact>? ChangeRequests = null)
{
    /// <summary>Assignments and crew reminders, for their <c>subEvent</c> rows (medical-request-tracking.md, decision 8).</summary>
    public IReadOnlyList<Tracking.TrackingActivityFact> Activities { get; init; } = [];

    /// <summary>The clarifications sent about it (medical-request-actions.md, Part 3, decision 7).</summary>
    public IReadOnlyList<Approvals.ClarificationTimeFact> Clarifications { get; init; } = [];
}

/// <summary>Everything the tab is built from.</summary>
/// <param name="Shared">The Overview's facts (request, viewer, calendar, clock, names, approver roles).</param>
/// <param name="Steps">The snapshot's steps; null uses <see cref="StandardProcessDefinition.Steps"/>.</param>
/// <param name="UserRoles">The current role names of the people the tab names (D4), for changes without a role snapshot.</param>
/// <param name="ChangeRequests">The request's change requests, shown as <c>subEvent</c> rows under their step (actions X-8).</param>
public sealed record ProcessTrackingFacts(
    OverviewFacts Shared,
    DateTimeOffset DraftCreatedAt,
    IReadOnlyList<ProcessStep>? Steps,
    IReadOnlyDictionary<int, IReadOnlyList<string>> UserRoles,
    IReadOnlyList<Approvals.ChangeRequestFact>? ChangeRequests = null)
{
    /// <summary>Assignments and crew reminders, shown the same way.</summary>
    public IReadOnlyList<Tracking.TrackingActivityFact> Activities { get; init; } = [];

    /// <summary>Clarifications, shown the same way.</summary>
    public IReadOnlyList<Approvals.ClarificationTimeFact> Clarifications { get; init; } = [];
}

/// <summary>The tab's reads (Infrastructure), for a request the caller has already opened (decision 8).</summary>
public interface IProcessTrackingStore
{
    /// <summary>The draft's creation time and the snapshot; null for an unknown request.</summary>
    Task<ProcessTrackingData?> ReadAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>Each user's current role names, sorted; users without roles are left out.</summary>
    Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRoleNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken);
}

// ---- Statuses ----

/// <summary>A step's status in the details table (D3). Sent by name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProcessStepStatus>))]
public enum ProcessStepStatus
{
    Completed,
    InProgress,
    Pending,

    /// <summary>Not reached because the request ended before it.</summary>
    Skipped,

    /// <summary>The step the request ended at (rejected or cancelled).</summary>
    Cancelled,
}

/// <summary>A milestone's status in Key Milestones &amp; Targets (D3). Sent by name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProcessMilestoneStatus>))]
public enum ProcessMilestoneStatus
{
    Completed,
    Pending,

    /// <summary>Open, not reached, and today is its target date.</summary>
    DueToday,

    /// <summary>Open, not reached, and its target date has ended.</summary>
    Overdue,

    Skipped,
    Cancelled,
}

/// <summary>A completed milestone against its target.</summary>
public static class MilestoneTimings
{
    public const string OnTime = "on-time";
    public const string Late = "late";
}

// ---- Targets (D2) ----

/// <summary>
/// The milestones' target dates (D2). Created and Approved count from the draft's creation; the rest from approval.
/// Each target is the end of a working day on the client's clock; the start day doesn't count, as for the SLA, and a
/// half-day sum rounds up.
/// </summary>
public static class MilestoneTargetCalculator
{
    /// <param name="approvedAt">The approval time; null before approval (the later targets are then unknown).</param>
    /// <returns>One target per step, in order; null where unknown.</returns>
    public static IReadOnlyList<DateOnly?> Targets(
        IReadOnlyList<ProcessStep> steps, DateTimeOffset draftCreatedAt, DateTimeOffset? approvedAt, WorkingCalendar calendar)
    {
        var targets = new List<DateOnly?>(steps.Count);
        var created = calendar.DateOf(draftCreatedAt);
        var sum = 0m;
        for (var i = 0; i < steps.Count && i < ProcessDefinitionRules.FirstApprovalStep; i++)
        {
            sum += steps[i].TargetWorkingDays;
            targets.Add(calendar.AddWorkingDays(created, WholeDays(sum)));
        }

        DateOnly? approved = approvedAt is { } at ? calendar.DateOf(at) : null;
        sum = 0m;
        for (var i = ProcessDefinitionRules.FirstApprovalStep; i < steps.Count; i++)
        {
            sum += steps[i].TargetWorkingDays;
            targets.Add(approved is { } start ? calendar.AddWorkingDays(start, WholeDays(sum)) : null);
        }

        return targets;
    }

    /// <summary>
    /// The first two targets' start (D2): the draft's creation, or the submission when that is earlier. A draft is
    /// never created after its submission, but older and seeded data can say so; the earlier one keeps the targets in order.
    /// </summary>
    public static DateTimeOffset CreationStart(DateTimeOffset draftCreatedAt, DateTimeOffset? requestedAt) =>
        requestedAt is { } submitted && submitted < draftCreatedAt ? submitted : draftCreatedAt;

    /// <summary>The clock's start (D2): the approval time; for a request past approval without one (older data), its submission, as the SLA does.</summary>
    public static DateTimeOffset? ApprovalStart(RequestDetailData data, IReadOnlyList<WorkflowMilestone> milestones)
    {
        var approved = milestones.FirstOrDefault(m => m.Key == RequestMilestones.Approved);
        return approved?.State == MilestoneState.Completed ? approved.ActualAt ?? data.RequestedAt : null;
    }

    private static int WholeDays(decimal days) => (int)Math.Ceiling(days);
}

// ---- Step statuses (D3) ----

/// <param name="StartedAt">When the step began: the previous milestone's time (In Progress rows).</param>
/// <param name="Timing"><see cref="MilestoneTimings"/> on a completed milestone with a known time and target; otherwise null.</param>
public sealed record ResolvedStep(
    int Number,
    ProcessStep Step,
    WorkflowMilestone Milestone,
    ProcessStepStatus Status,
    DateOnly? Target,
    ProcessMilestoneStatus MilestoneStatus,
    string? Timing,
    DateTimeOffset? StartedAt);

/// <summary>Turns the request's milestones into step and milestone statuses (D3).</summary>
public static class StepStatusResolver
{
    public static IReadOnlyList<ResolvedStep> Resolve(
        MedicalRequestStage stage,
        IReadOnlyList<WorkflowMilestone> milestones,
        IReadOnlyList<ProcessStep> steps,
        IReadOnlyList<DateOnly?> targets,
        WorkingCalendar calendar,
        DateTimeOffset now)
    {
        var ended = Ended(stage);
        var resolved = new List<ResolvedStep>(steps.Count);
        for (var i = 0; i < steps.Count; i++)
        {
            var milestone = milestones[i];
            var target = targets[i];
            var status = milestone.State switch
            {
                MilestoneState.Completed => ProcessStepStatus.Completed,
                MilestoneState.Current => ProcessStepStatus.InProgress,
                MilestoneState.Stopped => ProcessStepStatus.Cancelled,
                _ => ended ? ProcessStepStatus.Skipped : ProcessStepStatus.Pending,
            };

            var (milestoneStatus, timing) = status switch
            {
                ProcessStepStatus.Completed => (ProcessMilestoneStatus.Completed, Timing(milestone.ActualAt, target, calendar)),
                ProcessStepStatus.Cancelled => (ProcessMilestoneStatus.Cancelled, null),
                ProcessStepStatus.Skipped => (ProcessMilestoneStatus.Skipped, null),
                _ => (Open(target, calendar, now), null),
            };

            var startedAt = status == ProcessStepStatus.InProgress && i > 0 ? milestones[i - 1].ActualAt : null;
            resolved.Add(new ResolvedStep(i + 1, steps[i], milestone, status, target, milestoneStatus, timing, startedAt));
        }

        return resolved;
    }

    public static bool Ended(MedicalRequestStage stage) => stage is MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled;

    /// <summary>Due Today on the target date; Overdue once the target date has ended; Pending otherwise, and without a target.</summary>
    public static ProcessMilestoneStatus Open(DateOnly? target, WorkingCalendar calendar, DateTimeOffset now)
    {
        if (target is not { } date)
        {
            return ProcessMilestoneStatus.Pending;
        }

        if (now >= calendar.StartOf(date.AddDays(1)))
        {
            return ProcessMilestoneStatus.Overdue;
        }

        return calendar.DateOf(now) == date ? ProcessMilestoneStatus.DueToday : ProcessMilestoneStatus.Pending;
    }

    /// <summary>On time when reached before the end of its target date; null when either is unknown.</summary>
    public static string? Timing(DateTimeOffset? reachedAt, DateOnly? target, WorkingCalendar calendar) =>
        reachedAt is { } at && target is { } date
            ? at < calendar.StartOf(date.AddDays(1)) ? MilestoneTimings.OnTime : MilestoneTimings.Late
            : null;
}

// ---- Remarks (D5) ----

/// <summary>Text keys under <c>medicalRequests.detail.processTracking.*</c> (section 15.5).</summary>
public static class ProcessTextKeys
{
    public const string EventPrefix = "events.";
    public const string WaitingPrefix = "waiting.";

    /// <summary>A step's completion without the details its full key needs (older data).</summary>
    public const string PlainSuffix = "-plain";

    public const string FitToWorkOutcome = "events.fit-to-work-outcome";
    public const string Rejected = "events.rejected";
    public const string Cancelled = "events.cancelled";
    public const string CancelledPlain = "events.cancelled-plain";
}

/// <summary>A remark: a text key with safe parameters, or the step's description from the snapshot (D5).</summary>
public sealed record ProcessRemarkView(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Key = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Params = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text = null);

/// <summary>
/// The remarks' event summaries (D5). Only a text key and safe parameters: service, clinic and reason names, dates,
/// approver role names, and the clearance outcome to viewers with <c>view-clearance</c>. Never a status history note,
/// a result value, a restriction or a closing note.
/// </summary>
public static class ProcessEventSummaries
{
    /// <summary>What happened when the step was completed.</summary>
    public static ProcessRemarkView Completed(string key, RequestDetailData data, RequestViewerContext viewer) => key switch
    {
        RequestMilestones.Created when data.Services.Count > 0 =>
            Remark(ProcessTextKeys.EventPrefix + key, ("services", string.Join(", ", data.Services.Select(s => s.Name)))),
        RequestMilestones.Created => Remark(ProcessTextKeys.EventPrefix + key + ProcessTextKeys.PlainSuffix),
        RequestMilestones.ClinicScheduled when data.ClinicName is { } clinic && data.AppointmentDate is { } date =>
            Remark(ProcessTextKeys.EventPrefix + key, ("clinic", clinic), ("date", Iso(date))),
        RequestMilestones.MedicalExamination when data.ClinicName is { } clinic => Remark(ProcessTextKeys.EventPrefix + key, ("clinic", clinic)),
        RequestMilestones.ClinicScheduled or RequestMilestones.MedicalExamination => Remark(ProcessTextKeys.EventPrefix + key + ProcessTextKeys.PlainSuffix),
        RequestMilestones.FitToWork when viewer.CanViewClearance && data.Results is { } results =>
            Remark(ProcessTextKeys.FitToWorkOutcome, ("outcome", Outcome(results.Clearance))),
        _ => Remark(ProcessTextKeys.EventPrefix + key),
    };

    /// <summary>What the step in progress is waiting for.</summary>
    public static ProcessRemarkView Waiting(string key, RequestDetailData data, IReadOnlyList<string> approverRoles) => key switch
    {
        RequestMilestones.Approved => Remark(ProcessTextKeys.WaitingPrefix + key, ("approverRoles", string.Join(", ", approverRoles))),
        RequestMilestones.MedicalExamination when data.ClinicName is { } clinic && data.AppointmentDate is { } date =>
            Remark(ProcessTextKeys.WaitingPrefix + key, ("clinic", clinic), ("date", Iso(date)), ("time", Time(data.Schedule?.StartTime))),
        RequestMilestones.MedicalExamination => Remark(ProcessTextKeys.WaitingPrefix + key + ProcessTextKeys.PlainSuffix),
        _ => Remark(ProcessTextKeys.WaitingPrefix + key),
    };

    /// <summary>Why the request ended (rejected or cancelled). A rejection's reason is free text, so it is never shown.</summary>
    public static ProcessRemarkView Ended(RequestDetailData data) => data.Stage == MedicalRequestStage.Rejected
        ? Remark(ProcessTextKeys.Rejected)
        : data.Cancellation is { } cancellation
            ? Remark(ProcessTextKeys.Cancelled, ("reason", cancellation.ReasonName))
            : Remark(ProcessTextKeys.CancelledPlain);

    /// <summary>The clearance outcome's key (<c>outcome</c> parameter of <see cref="ProcessTextKeys.FitToWorkOutcome"/>).</summary>
    public static string Outcome(MedicalClearance clearance) => clearance switch
    {
        MedicalClearance.Cleared => "cleared",
        MedicalClearance.ConditionallyCleared => "conditionally-cleared",
        MedicalClearance.NotCleared => "not-cleared",
        _ => "pending",
    };

    public static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Time(TimeOnly? time) => time?.ToString("HH:mm", CultureInfo.InvariantCulture) ?? "";

    private static ProcessRemarkView Remark(string key, params (string Name, string Value)[] values) =>
        new(key, values.ToDictionary(v => v.Name, v => v.Value));
}

// ---- Sections ----

public static class ProcessTrackingSectionTypes
{
    public const string WorkflowProgress = "workflowProgress";
    public const string ProcessTrackingDetails = "processTrackingDetails";
    public const string CurrentStepDetails = "currentStepDetails";
    public const string KeyMilestones = "keyMilestones";

    /// <summary>The one layout, <c>default</c>, for every status: these, in order (main column, then side column).</summary>
    public static readonly IReadOnlyList<string> Default = [WorkflowProgress, ProcessTrackingDetails, CurrentStepDetails, KeyMilestones];
}

/// <summary>A section: its data, or <paramref name="Error"/> true when it couldn't be built (the others still are).</summary>
public sealed record ProcessTrackingSection(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Data,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Error = false);

/// <param name="CrewMemberId">For the access log only; not sent.</param>
public sealed record ProcessTrackingView(string Layout, IReadOnlyList<ProcessTrackingSection> Sections, [property: JsonIgnore] int CrewMemberId);

public sealed record WorkflowProgressStepView(string Key, string Name, MilestoneState State);

/// <param name="Percent">Completed of total, rounded to a whole number.</param>
public sealed record WorkflowProgressSection(int Completed, int Total, int Percent, IReadOnlyList<WorkflowProgressStepView> Steps);

/// <summary>Who is (or was) responsible for a row (D4).</summary>
public static class OwnerKinds
{
    /// <summary>The person who did it, with their roles then (the requesting unit for Request Created).</summary>
    public const string Person = "person";

    /// <summary>The snapshot's responsible role.</summary>
    public const string Responsible = "responsible";

    /// <summary>A change the system made (no user).</summary>
    public const string System = "system";

    /// <summary>Completed before the status history existed, or by a user who is gone.</summary>
    public const string Unknown = "unknown";
}

public sealed record ProcessOwnerView(string Kind, string? Person, string? Role);

/// <param name="Kind"><c>step</c>, or <c>subEvent</c> for a change request or escalation (D6; actions X-8).</param>
/// <param name="At">Completed: when; In Progress: since when; Cancelled: when it ended; otherwise null.</param>
public sealed record ProcessTrackingRowView(
    string Kind,
    string Key,
    int Number,
    string Name,
    ProcessStepStatus Status,
    ProcessOwnerView Owner,
    DateTimeOffset? At,
    ProcessRemarkView Remark)
{
    /// <summary>A sub-event's step: the one that was active when it started. Null (and left out) for steps.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? ParentKey { get; init; }
}

public sealed record ProcessTrackingDetailsSection(IReadOnlyList<ProcessTrackingRowView> Rows);

public sealed record CurrentStepView(string Key, string Name, ProcessStepStatus Status);

/// <param name="Time"><c>HH:mm</c> on the clinic's clock; null when unknown.</param>
public sealed record ScheduledDateView(DateOnly Date, string? Time);

public sealed record NextStepView(string Name, string StartsWhen);

/// <param name="Kind"><c>completed</c> or <c>ended</c>.</param>
/// <param name="At">When it completed or ended; null when unknown.</param>
/// <param name="Reason">Why it ended, or the clearance outcome of a completed request (with <c>view-clearance</c>).</param>
public sealed record ClosedView(string Kind, DateTimeOffset? At, ProcessRemarkView? Reason);

/// <summary>The current step, or <see cref="Closed"/> instead when the request is closed.</summary>
public sealed record CurrentStepDetailsSection(
    CurrentStepView? Step,
    ScheduledDateView? ScheduledDate,
    string? Clinic,
    string? Owner,
    NextStepView? Next,
    ClosedView? Closed);

public sealed record KeyMilestoneRowView(string Key, string Name, DateOnly? TargetDate, ProcessMilestoneStatus Status, string? Timing);

public sealed record KeyMilestonesSection(IReadOnlyList<KeyMilestoneRowView> Rows);

/// <summary>Builds the Process Tracking tab's sections (section 15.3). Each section is built on its own.</summary>
public static class ProcessTrackingBuilder
{
    public const string DefaultLayout = "default";

    /// <summary>The kind of a row that is one of the process's steps.</summary>
    public const string StepKind = "step";

    /// <summary>The users the tab names: whoever made a status change.</summary>
    public static IEnumerable<int> NamedUsers(RequestDetailData data) =>
        data.History.Select(h => h.ChangedBy).Append(data.SubmittedBy ?? data.CreatedBy).OfType<int>();

    public static ProcessTrackingView Build(ProcessTrackingFacts facts)
    {
        var context = new Context(facts);
        var sections = ProcessTrackingSectionTypes.Default.Select(type => Section(type, () => type switch
        {
            ProcessTrackingSectionTypes.WorkflowProgress => Progress(context),
            ProcessTrackingSectionTypes.ProcessTrackingDetails => Details(context),
            ProcessTrackingSectionTypes.CurrentStepDetails => CurrentStep(context),
            ProcessTrackingSectionTypes.KeyMilestones => Milestones(context),
            _ => throw new InvalidOperationException($"Unknown section {type}."),
        })).ToList();
        return new ProcessTrackingView(DefaultLayout, sections, facts.Shared.Data.Crew.Id);
    }

    /// <summary>A section that throws is sent as an error; the others are unaffected.</summary>
    public static ProcessTrackingSection Section(string type, Func<object> build)
    {
        try
        {
            return new ProcessTrackingSection(type, build());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new ProcessTrackingSection(type, null, Error: true);
        }
    }

    private static WorkflowProgressSection Progress(Context c)
    {
        var completed = c.Steps.Count(s => s.Status == ProcessStepStatus.Completed);
        var total = c.Steps.Count;
        var percent = Tracking.RequestStepProgress.PercentOf(completed, total);
        return new WorkflowProgressSection(
            completed, total, percent, c.Steps.Select(s => new WorkflowProgressStepView(s.Step.Key, s.Step.Name, s.Milestone.State)).ToList());
    }

    private static ProcessTrackingDetailsSection Details(Context c)
    {
        var steps = c.Steps.Select(s => s.Status switch
        {
            ProcessStepStatus.Completed => Row(s, c.CompletedOwner(s), s.Milestone.ActualAt, ProcessEventSummaries.Completed(s.Step.Key, c.Data, c.Viewer)),
            ProcessStepStatus.InProgress => Row(s, Responsible(s), s.StartedAt, ProcessEventSummaries.Waiting(s.Step.Key, c.Data, c.Facts.Shared.ApproverRoles)),
            ProcessStepStatus.Cancelled => Row(s, c.EndedOwner(), c.EndedChange?.ChangedAt, ProcessEventSummaries.Ended(c.Data)),
            _ => Row(s, Responsible(s), null, new ProcessRemarkView(Text: s.Step.Description)),
        }).ToList();
        var changeRequests = c.Facts.ChangeRequests ?? [];
        if (changeRequests.Count == 0 && c.Facts.Activities.Count == 0 && c.Facts.Clarifications.Count == 0)
        {
            return new(steps);
        }

        // Each sub-event follows its step. One without a step (or whose step isn't shown) follows the step the request
        // stopped at, as a reopening does, else the last.
        var keys = steps.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var stoppedAt = steps.Find(r => r.Status == ProcessStepStatus.Cancelled)?.Key;
        var subEvents = Approvals.ChangeRequestSubEvents.Rows(changeRequests)
            .Concat(Tracking.TrackingSubEvents.Rows(c.Facts.Activities, c.Data.History))
            .Concat(Approvals.ClarificationSubEvents.Rows(c.Facts.Clarifications, c.Facts.Shared.Calendar))
            .Select(e => e.ParentKey is { } parent && keys.Contains(parent) ? e : e with { ParentKey = stoppedAt })
            .ToList();
        var rows = new List<ProcessTrackingRowView>();
        foreach (var step in steps)
        {
            rows.Add(step);
            rows.AddRange(subEvents.Where(e => e.ParentKey == step.Key));
        }

        rows.AddRange(subEvents.Where(e => e.ParentKey is null));
        return new(rows);
    }

    private static CurrentStepDetailsSection CurrentStep(Context c)
    {
        var data = c.Data;
        if (StepStatusResolver.Ended(data.Stage))
        {
            return new CurrentStepDetailsSection(null, null, null, null, null, new ClosedView("ended", c.EndedChange?.ChangedAt, ProcessEventSummaries.Ended(data)));
        }

        if (c.Steps.All(s => s.Status == ProcessStepStatus.Completed))
        {
            var last = c.Steps[^1];
            var outcome = c.Viewer.CanViewClearance && data.Results is not null ? ProcessEventSummaries.Completed(last.Step.Key, data, c.Viewer) : null;
            return new CurrentStepDetailsSection(null, null, null, null, null, new ClosedView("completed", data.CompletedAt ?? last.Milestone.ActualAt, outcome));
        }

        var current = c.Steps.First(s => s.Status == ProcessStepStatus.InProgress);
        var next = current.Number < c.Steps.Count ? c.Steps[current.Number] : null;
        var key = current.Step.Key;

        // The confirmed appointment once the request is Scheduled; the clinic from scheduling until the results.
        var confirmed = RequestMilestones.Rank(data.Stage) >= RequestMilestones.Rank(MedicalRequestStage.Scheduled);
        ScheduledDateView? scheduled = key == RequestMilestones.MedicalExamination && confirmed && data.AppointmentDate is { } date
            ? new ScheduledDateView(date, data.Schedule?.StartTime?.ToString("HH:mm", CultureInfo.InvariantCulture))
            : null;
        var clinic = key is RequestMilestones.ClinicScheduled or RequestMilestones.MedicalExamination or RequestMilestones.ResultsClearance
            ? data.ClinicName
            : null;

        return new CurrentStepDetailsSection(
            new CurrentStepView(key, current.Step.Name, current.Status), scheduled, clinic, current.Step.ResponsibleRole,
            next is null ? null : new NextStepView(next.Step.Name, next.Step.StartsWhen), null);
    }

    private static KeyMilestonesSection Milestones(Context c) =>
        new(c.Steps.Select(s => new KeyMilestoneRowView(s.Step.Key, s.Step.Name, s.Target, s.MilestoneStatus, s.Timing)).ToList());

    private static ProcessTrackingRowView Row(ResolvedStep s, ProcessOwnerView owner, DateTimeOffset? at, ProcessRemarkView remark) =>
        new(StepKind, s.Step.Key, s.Number, s.Step.Name, s.Status, owner, at, remark);

    private static ProcessOwnerView Responsible(ResolvedStep s) => new(OwnerKinds.Responsible, null, s.Step.ResponsibleRole);

    /// <summary>What every section works from, worked out once.</summary>
    private sealed class Context
    {
        public Context(ProcessTrackingFacts facts)
        {
            Facts = facts;
            var steps = facts.Steps ?? StandardProcessDefinition.Steps;
            var shared = facts.Shared;
            var milestones = RequestWorkflow.Build(Data.Stage, Data.RequestedAt, Data.History, Data.AppointmentDate);
            var targets = MilestoneTargetCalculator.Targets(
                steps,
                MilestoneTargetCalculator.CreationStart(facts.DraftCreatedAt, Data.RequestedAt),
                MilestoneTargetCalculator.ApprovalStart(Data, milestones),
                shared.Calendar);
            Steps = StepStatusResolver.Resolve(Data.Stage, milestones, steps, targets, shared.Calendar, shared.Now);
            EndedChange = StepStatusResolver.Ended(Data.Stage)
                ? Data.History.Where(h => h.ToStatus == Data.Stage).MaxBy(h => h.ChangedAt)
                : null;
        }

        public ProcessTrackingFacts Facts { get; }

        public RequestDetailData Data => Facts.Shared.Data;

        public RequestViewerContext Viewer => Facts.Shared.Viewer;

        public IReadOnlyList<ResolvedStep> Steps { get; }

        /// <summary>The change that rejected or cancelled the request; null while it is open, or without history.</summary>
        public StatusChangeView? EndedChange { get; }

        /// <summary>D4: who completed the step, with their roles then; Request Created shows the requesting unit.</summary>
        public ProcessOwnerView CompletedOwner(ResolvedStep s)
        {
            var reachedAt = RequestMilestones.All[s.Number - 1].ReachedAt;
            var change = RequestWorkflow.Standing(Data.History).Where(h => h.ToStatus == reachedAt).MinBy(h => h.ChangedAt);
            var isCreated = s.Step.Key == RequestMilestones.Created;
            if (change is null && !isCreated)
            {
                return new ProcessOwnerView(OwnerKinds.Unknown, null, null);
            }

            if (change is not null && change.ChangedBy is null)
            {
                return new ProcessOwnerView(OwnerKinds.System, null, null);
            }

            var userId = change?.ChangedBy ?? Data.SubmittedBy ?? Data.CreatedBy;
            return Person(userId, isCreated ? Data.RequestingUnit : change?.ActorRoles);
        }

        /// <summary>Who rejected or cancelled the request.</summary>
        public ProcessOwnerView EndedOwner() => EndedChange switch
        {
            null => new ProcessOwnerView(OwnerKinds.Unknown, null, null),
            { ChangedBy: null } => new ProcessOwnerView(OwnerKinds.System, null, null),
            { ChangedBy: var by, ActorRoles: var roles } => Person(by, roles),
        };

        private ProcessOwnerView Person(int? userId, string? role)
        {
            if (userId is not { } id || !Facts.Shared.UserNames.TryGetValue(id, out var name))
            {
                return new ProcessOwnerView(OwnerKinds.Unknown, null, null);
            }

            var roles = role ?? (Facts.UserRoles.TryGetValue(id, out var names) && names.Count > 0 ? string.Join(", ", names) : null);
            return new ProcessOwnerView(OwnerKinds.Person, name, roles);
        }
    }
}
