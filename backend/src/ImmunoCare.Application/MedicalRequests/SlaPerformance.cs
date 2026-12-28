using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The SLA & Performance tab (medical-request-sla-tab.md, S1 to S13; contract in medical-request-detail.md, section 16):
// step durations and variance (S2), the projection and the risk of delay (S3), the insights (S7), the outcome rows the
// company figures are read from (S5), and the nine sections (S6). Pure: the calendar and the clock are passed in. The
// SLA itself is SlaCalculator's (S1); nothing here feeds back into it.

// ---- Settings (S12) ----

/// <summary>A client's SLA performance settings (S12), flagged for business review.</summary>
/// <param name="RiskSlackDays">X: Risk of Delay is Medium when the projected stop leaves less than this before the due time.</param>
/// <param name="MedianMinimumSamples">N: a step's company median is used in the projection from this many completed requests.</param>
/// <param name="MinimumSampleSize">An average or a rate needs this many completed requests; below it, "Not enough data".</param>
public sealed record SlaPerformanceSettings(decimal RiskSlackDays, int MedianMinimumSamples, int MinimumSampleSize, bool NeedsBusinessReview = true)
{
    public static readonly SlaPerformanceSettings Default = new(1.0m, 10, 5);
}

// ---- Durations and variance (S2) ----

/// <summary>A step against its own target (S2). Sent by name.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<StepTimeliness>))]
public enum StepTimeliness
{
    /// <summary>Reached by the end of its target date: Process Tracking's milestone timing.</summary>
    OnTime,

    Late,
    InProgress,
    NotStarted,
}

/// <summary>A step's working time (S2).</summary>
/// <param name="Days">Working days, unrounded; null when not reached or a time is missing.</param>
/// <param name="VarianceDays">Shown duration − target, for completed steps with a known duration; otherwise null.</param>
/// <param name="Timeliness">Null for a step where the request ended, a skipped step, or a completed one without a known time or target.</param>
/// <param name="NotRecorded">The step was reached (or is running), but a time it needs predates the status history.</param>
public sealed record StepDuration(
    ResolvedStep Step,
    DateTimeOffset? StartedAt,
    DateTimeOffset? EndedAt,
    decimal? Days,
    decimal? VarianceDays,
    StepTimeliness? Timeliness,
    bool NotRecorded)
{
    /// <summary>Shown to one decimal, rounded down, like the SLA.</summary>
    public decimal? ShownDays => Days is { } days ? SlaCalculator.RoundDown(days) : null;
}

/// <summary>Each step's working time and its variance (S2).</summary>
public static class StepDurationCalculator
{
    /// <param name="creationStart">Step 1's start: the earlier of the draft's creation and the submission.</param>
    /// <param name="endedAt">When a rejected or cancelled request ended; null otherwise.</param>
    public static IReadOnlyList<StepDuration> Calculate(
        IReadOnlyList<ResolvedStep> steps, DateTimeOffset creationStart, DateTimeOffset? endedAt, WorkingCalendar calendar, DateTimeOffset now)
    {
        var durations = new List<StepDuration>(steps.Count);
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            var start = i == 0 ? creationStart : steps[i - 1].Milestone.ActualAt;
            durations.Add(step.Status switch
            {
                ProcessStepStatus.Completed => Completed(step, start, calendar),
                ProcessStepStatus.InProgress => Measured(step, start, now, StepTimeliness.InProgress, calendar),
                ProcessStepStatus.Cancelled => Measured(step, start, endedAt, null, calendar),
                ProcessStepStatus.Pending => new StepDuration(step, null, null, null, null, StepTimeliness.NotStarted, false),
                _ => new StepDuration(step, null, null, null, null, null, false),
            });
        }

        return durations;
    }

    /// <summary>Duration − target, in working days: negative is faster, positive slower.</summary>
    public static decimal Variance(decimal shownDays, decimal targetDays) => shownDays - targetDays;

    private static StepDuration Completed(ResolvedStep step, DateTimeOffset? start, WorkingCalendar calendar)
    {
        var end = step.Milestone.ActualAt;
        var timeliness = step.Timing switch
        {
            MilestoneTimings.OnTime => StepTimeliness.OnTime,
            MilestoneTimings.Late => (StepTimeliness?)StepTimeliness.Late,
            _ => null,
        };
        if (start is not { } from || end is not { } to)
        {
            return new StepDuration(step, start, end, null, null, timeliness, NotRecorded: true);
        }

        var days = calendar.WorkingTimeInDays(from, to);
        return new StepDuration(step, from, to, days, Variance(SlaCalculator.RoundDown(days), step.Step.TargetWorkingDays), timeliness, false);
    }

    private static StepDuration Measured(ResolvedStep step, DateTimeOffset? start, DateTimeOffset? end, StepTimeliness? timeliness, WorkingCalendar calendar) =>
        start is { } from && end is { } to
            ? new StepDuration(step, from, to, calendar.WorkingTimeInDays(from, to), null, timeliness, false)
            : new StepDuration(step, start, end, null, null, timeliness, NotRecorded: true);
}

/// <summary>A request's steps worked out once: statuses (Process Tracking's), targets and durations.</summary>
/// <param name="EndedAt">When a rejected or cancelled request ended; null otherwise.</param>
public sealed record SlaStepTimeline(IReadOnlyList<StepDuration> Steps, DateTimeOffset? EndedAt)
{
    /// <summary>The steps the SLA covers: up to Results &amp; Clearance, when it stops (R6).</summary>
    public IEnumerable<StepDuration> UntilSlaStop =>
        Steps.TakeWhile(s => s.Step.Step.Key != RequestMilestones.FitToWork);

    public static SlaStepTimeline Build(
        MedicalRequestStage stage,
        DateTimeOffset? requestedAt,
        IReadOnlyList<StatusChangeView> history,
        DateOnly? appointmentDate,
        DateTimeOffset draftCreatedAt,
        IReadOnlyList<ProcessStep>? snapshot,
        WorkingCalendar calendar,
        DateTimeOffset now)
    {
        var steps = snapshot ?? StandardProcessDefinition.Steps;
        var milestones = RequestWorkflow.Build(stage, requestedAt, history, appointmentDate);
        var approved = milestones.FirstOrDefault(m => m.Key == RequestMilestones.Approved);
        var approvalStart = approved?.State == MilestoneState.Completed ? approved.ActualAt ?? requestedAt : null;
        var creationStart = MilestoneTargetCalculator.CreationStart(draftCreatedAt, requestedAt);
        var targets = MilestoneTargetCalculator.Targets(steps, creationStart, approvalStart, calendar);
        var resolved = StepStatusResolver.Resolve(stage, milestones, steps, targets, calendar, now);
        DateTimeOffset? endedAt = StepStatusResolver.Ended(stage)
            ? history.Where(h => h.ToStatus == stage).Select(h => (DateTimeOffset?)h.ChangedAt).Max()
            : null;
        return new SlaStepTimeline(StepDurationCalculator.Calculate(resolved, creationStart, endedAt, calendar, now), endedAt);
    }

    public static SlaStepTimeline Build(
        RequestDetailData data, DateTimeOffset draftCreatedAt, IReadOnlyList<ProcessStep>? snapshot, WorkingCalendar calendar, DateTimeOffset now) =>
        Build(data.Stage, data.RequestedAt, data.History, data.AppointmentDate, draftCreatedAt, snapshot, calendar, now);
}

// ---- Projection and risk (S3) ----

[JsonConverter(typeof(JsonStringEnumConverter<DelayRisk>))]
public enum DelayRisk
{
    Low,
    Medium,
    High,
}

/// <summary>The company's median duration of a step, for one purpose, over completed requests.</summary>
public sealed record StepMedian(string StepKey, decimal MedianDays, int Sample);

/// <param name="LeftDays">Working days expected before the SLA stops.</param>
/// <param name="DelayDays">Working time from the due time to the projected stop; null when it is not later.</param>
/// <param name="SlackDays">Working time from the projected stop to the due time; 0 when it is not earlier.</param>
/// <param name="UsesCompanyHistory">At least one remaining step used a company median rather than its target.</param>
public sealed record SlaProjection(
    DateTimeOffset ProjectedStop, decimal LeftDays, decimal? DelayDays, decimal SlackDays, DelayRisk Risk, bool UsesCompanyHistory);

/// <summary>When the SLA is expected to stop, and the risk of missing it (S3). It never changes the SLA status (S4).</summary>
public static class SlaProjectionCalculator
{
    /// <summary>Null unless the request is open with a running SLA (a remaining time).</summary>
    public static SlaProjection? Project(
        SlaResult sla,
        SlaStepTimeline timeline,
        IReadOnlyList<StepMedian> medians,
        SlaPerformanceSettings settings,
        WorkingCalendar calendar,
        DateTimeOffset now)
    {
        if (sla.Remaining is null || sla.DueDate is not { } due)
        {
            return null;
        }

        var usesHistory = false;
        decimal Expected(ProcessStep step)
        {
            var (days, median) = ExpectedDays(step, medians, settings);
            usesHistory |= median;
            return days;
        }

        var left = 0m;
        foreach (var step in timeline.UntilSlaStop)
        {
            switch (step.Step.Status)
            {
                case ProcessStepStatus.InProgress:
                    left += Math.Max(0m, Expected(step.Step.Step) - (step.Days ?? 0m));
                    break;
                case ProcessStepStatus.Pending:
                    left += Expected(step.Step.Step);
                    break;
            }
        }

        var stop = calendar.AddWorkingTime(now, left);
        var dueEnd = calendar.StartOf(due.AddDays(1));
        var delay = calendar.WorkingTimeInDays(dueEnd, stop);
        var slack = calendar.WorkingTimeInDays(stop, dueEnd);
        var risk = sla.Status == SlaStatus.Breached || delay > 0m
            ? DelayRisk.High
            : sla.Status == SlaStatus.AtRisk || slack < settings.RiskSlackDays ? DelayRisk.Medium : DelayRisk.Low;
        return new SlaProjection(stop, left, delay > 0m ? delay : null, slack, risk, usesHistory);
    }

    /// <summary>
    /// When the SLA would stop if the crew member is examined at <paramref name="examinationAt"/>: that time and the
    /// steps that follow it, whatever is left to do before (request actions, decision 9).
    /// </summary>
    public static DateTimeOffset StopAfterExamination(
        SlaStepTimeline timeline, IReadOnlyList<StepMedian> medians, SlaPerformanceSettings settings, WorkingCalendar calendar, DateTimeOffset examinationAt) =>
        calendar.AddWorkingTime(
            examinationAt,
            timeline.UntilSlaStop
                .SkipWhile(s => s.Step.Step.Key != RequestMilestones.MedicalExamination).Skip(1)
                .Sum(s => ExpectedDays(s.Step.Step, medians, settings).Days));

    /// <summary>The company's median once it has enough samples, else the step's target.</summary>
    private static (decimal Days, bool FromHistory) ExpectedDays(ProcessStep step, IReadOnlyList<StepMedian> medians, SlaPerformanceSettings settings)
    {
        var median = medians.FirstOrDefault(m => m.StepKey == step.Key);
        return median is not null && median.Sample >= settings.MedianMinimumSamples ? (median.MedianDays, true) : (step.TargetWorkingDays, false);
    }
}

// ---- Insights (S7) ----

public static class SlaInsightKeys
{
    public const string NotStarted = "not-started";
    public const string NotApplicable = "not-applicable";
    public const string BreachedOpen = "breached-open";
    public const string ProjectedDelay = "projected-delay";
    public const string AtRisk = "at-risk";
    public const string OnTrack = "on-track";
    public const string NextCriticalSteps = "next-critical-steps";
    public const string StepSlower = "step-slower";
    public const string UsesCompanyHistory = "uses-company-history";
    public const string ClosedMet = "closed-met";
    public const string ClosedBreached = "closed-breached";
    public const string NoRisk = "no-risk";
}

public static class SlaInsightTones
{
    public const string Success = "success";
    public const string Info = "info";
    public const string Warning = "warning";
    public const string Danger = "danger";
}

/// <summary>An insight: a text key under <c>medicalRequests.detail.sla.insights.*</c> with numbers, dates and step names only.</summary>
public sealed record SlaInsightView(string Key, string Tone, IReadOnlyDictionary<string, string> Params);

/// <summary>The rule-based insights (S7): at most <see cref="MaxItems"/>, most important first.</summary>
public static class SlaInsightRules
{
    public const int MaxItems = 4;

    public static IReadOnlyList<SlaInsightView> Evaluate(
        MedicalRequestStage stage, SlaResult sla, SlaProjection? projection, SlaStepTimeline timeline, SlaPerformanceSettings settings)
    {
        var items = new List<SlaInsightView>();
        var open = sla.Remaining is not null;

        if (sla.Status == SlaStatus.NotApplicable)
        {
            items.Add(Item(SlaInsightKeys.NotApplicable, SlaInsightTones.Info));
        }
        else if (sla.Status == SlaStatus.NotStarted)
        {
            items.Add(Item(SlaInsightKeys.NotStarted, SlaInsightTones.Info, ("target", Count(sla.TargetWorkingDays))));
        }
        else if (!open && sla.ElapsedDays is { } used)
        {
            items.Add(sla.Status == SlaStatus.Met
                ? Item(SlaInsightKeys.ClosedMet, SlaInsightTones.Success, ("days", Number(used)))
                : Item(SlaInsightKeys.ClosedBreached, SlaInsightTones.Danger,
                    ("days", Number(used)), ("over", Number(Math.Max(0m, used - sla.TargetWorkingDays)))));
        }

        if (open && sla.Remaining is { } remaining)
        {
            if (remaining.Overdue)
            {
                items.Add(Item(SlaInsightKeys.BreachedOpen, SlaInsightTones.Danger, ("days", Number(remaining.Days))));
            }
            else if (projection?.DelayDays is { } delay)
            {
                items.Add(Item(SlaInsightKeys.ProjectedDelay, SlaInsightTones.Warning, ("days", Number(SlaCalculator.RoundDown(delay)))));
            }

            if (sla.Status == SlaStatus.AtRisk)
            {
                items.Add(Item(SlaInsightKeys.AtRisk, SlaInsightTones.Warning, ("days", Number(remaining.Days))));
            }
            else if (sla.Status == SlaStatus.OnTrack && projection?.Risk == DelayRisk.Low)
            {
                items.Add(Item(SlaInsightKeys.OnTrack, SlaInsightTones.Success, ("days", Number(remaining.Days))));
            }
        }

        // The slowest completed step against its own target.
        var slowest = timeline.Steps
            .Where(s => s.Step.Status == ProcessStepStatus.Completed && s.VarianceDays > 0m)
            .MaxBy(s => s.VarianceDays);
        if (slowest is not null)
        {
            items.Add(Item(SlaInsightKeys.StepSlower, SlaInsightTones.Warning, ("step", slowest.Step.Step.Name), ("days", Number(slowest.VarianceDays!.Value))));
        }

        if (open)
        {
            var remainingSteps = timeline.UntilSlaStop.Where(s => s.Step.Status is ProcessStepStatus.InProgress or ProcessStepStatus.Pending).ToList();
            if (remainingSteps.Count > 0)
            {
                var values = new List<(string, string)> { ("step", remainingSteps[0].Step.Step.Name) };
                if (remainingSteps.Count > 1)
                {
                    values.Add(("next", remainingSteps[1].Step.Step.Name));
                }

                items.Add(Item(SlaInsightKeys.NextCriticalSteps, SlaInsightTones.Info, [.. values]));
            }

            if (projection?.UsesCompanyHistory == true)
            {
                items.Add(Item(SlaInsightKeys.UsesCompanyHistory, SlaInsightTones.Info, ("samples", Count(settings.MedianMinimumSamples))));
            }

            if (projection?.Risk == DelayRisk.Low && !timeline.Steps.Any(s => s.Timeliness == StepTimeliness.Late))
            {
                items.Add(Item(SlaInsightKeys.NoRisk, SlaInsightTones.Success));
            }
        }

        return items.Take(MaxItems).ToList();
    }

    public static string Number(decimal value) => value.ToString("0.0", CultureInfo.InvariantCulture);

    public static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static SlaInsightView Item(string key, string tone, params (string Name, string Value)[] values) =>
        new(key, tone, values.ToDictionary(v => v.Name, v => v.Value));
}

// ---- Outcome rows (S5) ----

/// <summary>What an ended request's outcome row is built from: what Finalize, Reject, Cancel and the backfill read.</summary>
/// <param name="ClinicId">The request's clinic (requested, then confirmed); null when it has none.</param>
/// <param name="Steps">The snapshot's steps; null uses the standard ones.</param>
public sealed record SlaOutcomeFacts(
    int RequestId,
    int PurposeId,
    int? ClinicId,
    MedicalRequestStage Stage,
    DateTimeOffset? RequestedAt,
    DateTimeOffset DraftCreatedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? ResultsRecordedAt,
    int? PurposeSlaTargetWorkingDays,
    IReadOnlyList<StatusChangeView> History,
    IReadOnlyList<ProcessStep>? Steps);

/// <summary>One completed step's duration (<c>MedicalRequestStepDurations</c>): medians and averages are read from these.</summary>
public sealed record StepDurationRecord(string StepKey, int Number, decimal Days, decimal TargetDays, StepTimeliness? Timeliness);

/// <summary>
/// An ended request's SLA outcome (<c>MedicalRequestSlaOutcomes</c>, S5). Durations are unrounded working days.
/// </summary>
/// <param name="EndedMonth">The first day of the month it ended, on the client's clock.</param>
/// <param name="SlaStatus">Met or Breached, for Completed only.</param>
/// <param name="SlaDays">The SLA's Time Elapsed (approval to results recorded), for Completed only: the figure the SLA shows.</param>
/// <param name="ApprovalDays">Step 2 (submission to approval), when completed.</param>
/// <param name="ClinicDays">Step 5 (check-in to results recorded), when completed.</param>
/// <param name="OverallDays">Submission to completion, for Completed only.</param>
/// <param name="Steps">Each step's duration, for Completed requests whose times are all known; otherwise empty.</param>
public sealed record SlaOutcomeRecord(
    int RequestId,
    int PurposeId,
    int? ClinicId,
    RequestSlaOutcome Outcome,
    DateTimeOffset EndedAt,
    DateOnly EndedMonth,
    SlaStatus? SlaStatus,
    int TargetWorkingDays,
    decimal? SlaDays,
    decimal? ApprovalDays,
    decimal? ClinicDays,
    decimal? OverallDays,
    IReadOnlyList<StepDurationRecord> Steps);

/// <summary>Builds an ended request's outcome row and step durations (S5): the "aggregate updater". Pure.</summary>
public static class SlaOutcomeBuilder
{
    /// <summary>When the request ended: its completion, or the change that rejected or cancelled it. Null when unknown or still open.</summary>
    public static DateTimeOffset? EndedAt(SlaOutcomeFacts facts) => facts.Stage switch
    {
        MedicalRequestStage.Completed => facts.CompletedAt ?? LastChangeTo(facts, MedicalRequestStage.Completed),
        MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled => LastChangeTo(facts, facts.Stage),
        _ => null,
    };

    /// <summary>Null for a request that hasn't ended (only Completed, Rejected and Cancelled have an outcome).</summary>
    public static SlaOutcomeRecord? Build(SlaOutcomeFacts facts, WorkingCalendar calendar, DateTimeOffset endedAt)
    {
        RequestSlaOutcome? kind = facts.Stage switch
        {
            MedicalRequestStage.Completed => RequestSlaOutcome.Completed,
            MedicalRequestStage.Rejected => RequestSlaOutcome.Rejected,
            MedicalRequestStage.Cancelled => RequestSlaOutcome.Cancelled,
            _ => null,
        };
        if (kind is not { } outcome)
        {
            return null;
        }

        var completedAt = facts.Stage == MedicalRequestStage.Completed ? facts.CompletedAt ?? endedAt : facts.CompletedAt;
        var sla = SlaCalculator.Calculate(
            SlaCalculator.FactsFor(facts.Stage, facts.History, facts.RequestedAt, completedAt, facts.PurposeSlaTargetWorkingDays, facts.ResultsRecordedAt),
            calendar,
            endedAt);
        var timeline = SlaStepTimeline.Build(facts.Stage, facts.RequestedAt, facts.History, null, facts.DraftCreatedAt, facts.Steps, calendar, endedAt);
        var completed = outcome == RequestSlaOutcome.Completed;

        IReadOnlyList<StepDurationRecord> steps = completed && timeline.Steps.All(s => s.Days is not null)
            ? timeline.Steps.Select(s => new StepDurationRecord(s.Step.Step.Key, s.Step.Number, s.Days!.Value, s.Step.Step.TargetWorkingDays, s.Timeliness)).ToList()
            : [];
        var day = calendar.DateOf(endedAt);
        return new SlaOutcomeRecord(
            facts.RequestId,
            facts.PurposeId,
            facts.ClinicId,
            outcome,
            endedAt,
            new DateOnly(day.Year, day.Month, 1),
            completed && sla.Status is SlaStatus.Met or SlaStatus.Breached ? sla.Status : null,
            sla.TargetWorkingDays,
            completed ? sla.ElapsedDays : null,
            CompletedDays(timeline, RequestMilestones.Approved),
            CompletedDays(timeline, RequestMilestones.ResultsClearance),
            completed && facts.RequestedAt is { } submitted ? calendar.WorkingTimeInDays(submitted, completedAt!.Value) : null,
            steps);
    }

    private static decimal? CompletedDays(SlaStepTimeline timeline, string key) =>
        timeline.Steps.FirstOrDefault(s => s.Step.Step.Key == key && s.Step.Status == ProcessStepStatus.Completed)?.Days;

    private static DateTimeOffset? LastChangeTo(SlaOutcomeFacts facts, MedicalRequestStage stage) =>
        facts.History.Where(h => h.ToStatus == stage).Select(h => (DateTimeOffset?)h.ChangedAt).Max();
}

// ---- Company figures (S5, S9) ----

/// <summary>A month's completed requests and how many met the SLA.</summary>
public sealed record MonthCompliance(DateOnly Month, int Completed, int Met);

/// <summary>Completed requests in a period: Met, Breached, and the average SLA days (null without any).</summary>
public sealed record PeriodTotals(int Completed, int Met, int Breached, decimal? AverageSlaDays);

/// <summary>An average over <paramref name="Sample"/> completed requests; null without any.</summary>
public sealed record AverageFigure(decimal? AverageDays, int Sample);

/// <summary>
/// The company figures' reads (Infrastructure), over the outcome rows of the session's client only (S9). Months are
/// first days of months on the client's clock, both ends included. Completed requests only, except where stated.
/// </summary>
public interface ISlaPerformanceStore
{
    /// <summary>The client's settings; <see cref="SlaPerformanceSettings.Default"/> when it has none.</summary>
    Task<SlaPerformanceSettings> SettingsAsync(CancellationToken cancellationToken);

    /// <summary>Each step's median duration for the purpose, with its sample.</summary>
    Task<IReadOnlyList<StepMedian>> StepMediansAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);

    /// <summary>Each month that has completed requests of the purpose; months without any are left out.</summary>
    Task<IReadOnlyList<MonthCompliance>> MonthlyComplianceAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);

    Task<PeriodTotals> TotalsAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);

    /// <summary>The average Results &amp; Clearance duration (step 5) at the clinic, every purpose.</summary>
    Task<AverageFigure> ClinicAverageAsync(int clinicId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);

    /// <summary>The average Approval duration (step 2), every purpose.</summary>
    Task<AverageFigure> ApprovalAverageAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);

    /// <summary>The average working days from submission to completion, for the purpose.</summary>
    Task<AverageFigure> OverallCycleAverageAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken);
}

/// <param name="Added">Outcome rows written.</param>
/// <param name="Skipped">Ended requests without a known end time (no completion time and no history entry for it).</param>
public sealed record SlaBackfillResult(int Added, int Skipped);

/// <summary>
/// Gives every ended request without an SLA outcome its rows (C2), with the same calculation as the actions. Runs at
/// start-up for every client; only adds what is missing, so running it again changes nothing.
/// </summary>
public interface ISlaOutcomeBackfill
{
    Task<SlaBackfillResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>The periods the company figures cover, on the client's clock (S5).</summary>
public static class SlaPeriods
{
    public const int TrendMonths = 6;

    /// <summary>The window of completed requests the step medians come from: the last twelve months, the current one included.</summary>
    public const int MedianMonths = 12;

    public static DateOnly MonthOf(DateOnly day) => new(day.Year, day.Month, 1);

    /// <summary>The last <paramref name="count"/> months, oldest first, ending with the current one.</summary>
    public static IReadOnlyList<DateOnly> LastMonths(DateOnly today, int count)
    {
        var current = MonthOf(today);
        return Enumerable.Range(0, count).Select(i => current.AddMonths(i - count + 1)).ToList();
    }

    public static DateOnly YearStart(DateOnly today) => new(today.Year, 1, 1);
}

/// <summary>The minimum-sample and percent rules (S5): the one place they are applied.</summary>
public static class SlaFigures
{
    /// <summary>A whole percent; null without enough completed requests.</summary>
    public static int? Percent(int part, int whole, int minimumSample) =>
        whole <= 0 || whole < minimumSample ? null : (int)Math.Round(100m * part / whole, MidpointRounding.AwayFromZero);

    /// <summary>An average to one decimal; null without enough completed requests.</summary>
    public static decimal? Average(decimal? average, int sample, int minimumSample) =>
        average is { } value && sample > 0 && sample >= minimumSample ? Math.Round(value, 1, MidpointRounding.AwayFromZero) : null;

    public static bool NotEnoughData(int sample, int minimumSample) => sample <= 0 || sample < minimumSample;
}

/// <summary>Section B's figures as read (S9).</summary>
/// <param name="Months">The trend's months, oldest first, every month present (0 completed where none).</param>
/// <param name="Clinic">This request's clinic's average; null when it has no clinic.</param>
public sealed record SlaAnalyticsFacts(
    int Year,
    IReadOnlyList<MonthCompliance> Months,
    PeriodTotals YearToDate,
    AverageFigure? Clinic,
    AverageFigure Approval,
    AverageFigure OverallCycle);

/// <summary>Reads the company figures for one request's tab (S5, S9): the query service over <see cref="ISlaPerformanceStore"/>.</summary>
public static class SlaAnalyticsReader
{
    /// <summary>The step medians the projection may use (S3).</summary>
    public static Task<IReadOnlyList<StepMedian>> MediansAsync(
        ISlaPerformanceStore store, int purposeId, WorkingCalendar calendar, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var months = SlaPeriods.LastMonths(calendar.DateOf(now), SlaPeriods.MedianMonths);
        return store.StepMediansAsync(purposeId, months[0], months[^1], cancellationToken);
    }

    /// <summary>Section B: the trend (last six months), the year to date and the related averages (year to date).</summary>
    public static async Task<SlaAnalyticsFacts> ReadAsync(
        ISlaPerformanceStore store, int purposeId, int? clinicId, WorkingCalendar calendar, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var today = calendar.DateOf(now);
        var current = SlaPeriods.MonthOf(today);
        var trend = SlaPeriods.LastMonths(today, SlaPeriods.TrendMonths);
        var stored = await store.MonthlyComplianceAsync(purposeId, trend[0], current, cancellationToken);
        var months = trend.Select(m => stored.FirstOrDefault(s => s.Month == m) ?? new MonthCompliance(m, 0, 0)).ToList();

        var yearStart = SlaPeriods.YearStart(today);
        var totals = await store.TotalsAsync(purposeId, yearStart, current, cancellationToken);
        AverageFigure? clinic = clinicId is { } id ? await store.ClinicAverageAsync(id, yearStart, current, cancellationToken) : null;
        var approval = await store.ApprovalAverageAsync(yearStart, current, cancellationToken);
        var overall = await store.OverallCycleAverageAsync(purposeId, yearStart, current, cancellationToken);
        return new SlaAnalyticsFacts(today.Year, months, totals, clinic, approval, overall);
    }
}

// ---- Sections (S6) ----

public static class SlaTabSectionTypes
{
    public const string SlaSummary = "slaSummary";
    public const string SlaProgress = "slaProgress";
    public const string StepPerformance = "stepPerformance";
    public const string SlaInsights = "slaInsights";
    public const string SlaCountdown = "slaCountdown";
    public const string SlaRequestPerformance = "slaRequestPerformance";
    public const string SlaTrend = "slaTrend";
    public const string PerformanceMetricsYtd = "performanceMetricsYtd";
    public const string RelatedPerformance = "relatedPerformance";

    /// <summary>Section A: for everyone who can open the request. Main column, then side column.</summary>
    public static readonly IReadOnlyList<string> Request = [SlaSummary, SlaProgress, StepPerformance, SlaInsights, SlaCountdown, SlaRequestPerformance];

    /// <summary>Section B: only with <c>medical-requests.view-sla-analytics</c>; otherwise absent (S9).</summary>
    public static readonly IReadOnlyList<string> Company = [SlaTrend, PerformanceMetricsYtd, RelatedPerformance];
}

/// <summary>A section: its data, or <paramref name="Error"/> true when it couldn't be built (the others still are).</summary>
public sealed record SlaTabSection(
    string Type,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? Data,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Error = false);

/// <param name="CrewMemberId">For the access log only; not sent.</param>
public sealed record SlaTabView(string Layout, IReadOnlyList<SlaTabSection> Sections, [property: JsonIgnore] int CrewMemberId);

/// <summary><see cref="SlaCalculator"/>'s result, as the strip shows it.</summary>
public sealed record SlaSummarySection(
    SlaStatus Status,
    int TargetWorkingDays,
    DateTimeOffset? StartedAt,
    DateOnly? DueDate,
    decimal? ElapsedDays,
    SlaRemaining? Remaining,
    DateTimeOffset? StoppedAt);

/// <param name="DurationDays">Completed steps and the current one (so far); null otherwise.</param>
public sealed record SlaProgressStepView(string Key, string Name, MilestoneState State, decimal? DurationDays, decimal TargetDays);

/// <param name="Percent">Elapsed of the target, whole; above 100 once breached; null before the clock starts.</param>
public sealed record SlaProgressSection(decimal? ElapsedDays, int TargetWorkingDays, int? Percent, IReadOnlyList<SlaProgressStepView> Steps);

public static class SlaCountdownKinds
{
    public const string Running = "running";
    public const string Overdue = "overdue";
    public const string Closed = "closed";
    public const string NotStarted = "not-started";
    public const string NotApplicable = "not-applicable";
}

/// <param name="Days">Running: left; overdue: past the due time; closed: Time Elapsed; otherwise null.</param>
public sealed record SlaCountdownSection(string Kind, decimal? Days, DateOnly? DueDate, SlaStatus Status);

/// <param name="ProjectedCompletion">The projected stop's date on the client's clock; null unless open with a running SLA.</param>
public sealed record SlaRequestPerformanceSection(
    SlaStatus Status, decimal? ProjectedDelayDays, DateOnly? ProjectedCompletion, DelayRisk? Risk, bool UsesCompanyHistory);

/// <param name="ActualDays">So far for the step in progress; null when not reached or not recorded.</param>
/// <param name="NotRecorded">Reached, but a time predates the status history ("Not recorded" rather than "—").</param>
public sealed record StepPerformanceRowView(
    int Number,
    string Key,
    string Name,
    decimal TargetDays,
    decimal? ActualDays,
    decimal? VarianceDays,
    StepTimeliness? Timeliness,
    ProcessStepStatus Status,
    bool InProgress,
    bool NotRecorded)
{
    /// <summary>
    /// The Approval step only: how much of <see cref="ActualDays"/> it waited for clarifications, which doesn't count
    /// towards the approval's due time (medical-request-actions.md, Part 3, decision 7). Left out without one.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? PausedDays { get; init; }
}

public sealed record StepPerformanceSection(IReadOnlyList<StepPerformanceRowView> Rows);

public sealed record SlaInsightsSection(IReadOnlyList<SlaInsightView> Items);

/// <param name="Month"><c>yyyy-MM</c>.</param>
public sealed record SlaTrendMonthView(string Month, int Completed, int? CompliancePercent, bool NotEnoughData);

public sealed record SlaTrendSection(string Purpose, IReadOnlyList<SlaTrendMonthView> Months);

/// <param name="NotEnoughData">Fewer completed requests than the minimum: the rates and the average are null; counts are still sent.</param>
public sealed record PerformanceMetricsYtdSection(
    string Purpose,
    int Year,
    int TotalRequests,
    int? CompliancePercent,
    decimal? AverageCycleDays,
    int OnTime,
    int Delayed,
    int? DelayedPercent,
    bool NotEnoughData);

public sealed record AverageFigureView(decimal? AverageDays, int Sample, bool NotEnoughData);

public sealed record ClinicFigureView(string Name, decimal? AverageDays, int Sample, bool NotEnoughData);

public sealed record OverallCycleView(string Purpose, decimal? AverageDays, int Sample, bool NotEnoughData);

/// <param name="Clinic">This request's own clinic; null when it has none.</param>
public sealed record RelatedPerformanceSection(ClinicFigureView? Clinic, AverageFigureView Approval, OverallCycleView OverallCycle);

/// <summary>Everything the tab is built from.</summary>
/// <param name="Steps">The snapshot's steps; null uses <see cref="StandardProcessDefinition.Steps"/>.</param>
/// <param name="Medians">The company's step medians for the request's purpose (S3).</param>
/// <param name="Analytics">Section B's figures; read only for viewers with the permission. With the permission but null, Section B is sent as errors.</param>
public sealed record SlaTabFacts(
    RequestDetailData Data,
    RequestViewerContext Viewer,
    WorkingCalendar Calendar,
    DateTimeOffset Now,
    DateTimeOffset DraftCreatedAt,
    IReadOnlyList<ProcessStep>? Steps,
    SlaPerformanceSettings Settings,
    IReadOnlyList<StepMedian> Medians,
    SlaAnalyticsFacts? Analytics)
{
    /// <summary>The clarifications sent while the request waited for approval.</summary>
    public IReadOnlyList<Approvals.ClarificationTimeFact> Clarifications { get; init; } = [];
}

/// <summary>Builds the SLA &amp; Performance tab's sections (section 16.4). Each section is built on its own.</summary>
public static class SlaTabBuilder
{
    public const string DefaultLayout = "default";

    /// <summary>The section types the viewer gets: Section B only with the permission (S9).</summary>
    public static IReadOnlyList<string> Types(RequestViewerContext viewer) =>
        viewer.CanViewSlaAnalytics ? [.. SlaTabSectionTypes.Request, .. SlaTabSectionTypes.Company] : SlaTabSectionTypes.Request;

    public static SlaTabView Build(SlaTabFacts facts)
    {
        var c = new Context(facts);
        var sections = Types(facts.Viewer).Select(type => Section(type, () => type switch
        {
            SlaTabSectionTypes.SlaSummary => Summary(c),
            SlaTabSectionTypes.SlaProgress => Progress(c),
            SlaTabSectionTypes.StepPerformance => StepPerformance(c),
            SlaTabSectionTypes.SlaInsights => new SlaInsightsSection(SlaInsightRules.Evaluate(c.Data.Stage, c.Sla, c.Projection, c.Timeline, facts.Settings)),
            SlaTabSectionTypes.SlaCountdown => Countdown(c.Sla),
            SlaTabSectionTypes.SlaRequestPerformance => RequestPerformance(c),
            SlaTabSectionTypes.SlaTrend => Trend(c),
            SlaTabSectionTypes.PerformanceMetricsYtd => YearToDate(c),
            SlaTabSectionTypes.RelatedPerformance => Related(c),
            _ => throw new InvalidOperationException($"Unknown section {type}."),
        })).ToList();
        return new SlaTabView(DefaultLayout, sections, facts.Data.Crew.Id);
    }

    /// <summary>A section that throws is sent as an error; the others are unaffected.</summary>
    public static SlaTabSection Section(string type, Func<object> build)
    {
        try
        {
            return new SlaTabSection(type, build());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return new SlaTabSection(type, null, Error: true);
        }
    }

    public static SlaCountdownSection Countdown(SlaResult sla) => sla switch
    {
        { Status: SlaStatus.NotApplicable } => new(SlaCountdownKinds.NotApplicable, null, null, sla.Status),
        { Status: SlaStatus.NotStarted } => new(SlaCountdownKinds.NotStarted, null, null, sla.Status),
        { Remaining: { Overdue: true } r } => new(SlaCountdownKinds.Overdue, r.Days, sla.DueDate, sla.Status),
        { Remaining: { } r } => new(SlaCountdownKinds.Running, r.Days, sla.DueDate, sla.Status),
        _ => new(SlaCountdownKinds.Closed, sla.ElapsedDays, sla.DueDate, sla.Status),
    };

    private static SlaSummarySection Summary(Context c) =>
        new(c.Sla.Status, c.Sla.TargetWorkingDays, c.Sla.StartedAt, c.Sla.DueDate, c.Sla.ElapsedDays, c.Sla.Remaining, c.Sla.StoppedAt);

    private static SlaProgressSection Progress(Context c)
    {
        var sla = c.Sla;
        int? percent = sla.ElapsedDays is { } elapsed && sla.TargetWorkingDays > 0
            ? (int)Math.Round(100m * elapsed / sla.TargetWorkingDays, MidpointRounding.AwayFromZero)
            : null;
        var steps = c.Timeline.Steps
            .Select(s => new SlaProgressStepView(
                s.Step.Step.Key,
                s.Step.Step.Name,
                s.Step.Milestone.State,
                s.Step.Status is ProcessStepStatus.Completed or ProcessStepStatus.InProgress ? s.ShownDays : null,
                s.Step.Step.TargetWorkingDays))
            .ToList();
        return new SlaProgressSection(sla.ElapsedDays, sla.TargetWorkingDays, percent, steps);
    }

    private static StepPerformanceSection StepPerformance(Context c) => new(c.Timeline.Steps
        .Select(s => new StepPerformanceRowView(
            s.Step.Number,
            s.Step.Step.Key,
            s.Step.Step.Name,
            s.Step.Step.TargetWorkingDays,
            s.ShownDays,
            s.VarianceDays,
            s.Timeliness,
            s.Step.Status,
            s.Step.Status == ProcessStepStatus.InProgress,
            s.NotRecorded)
        {
            PausedDays = s.Step.Step.Key == RequestMilestones.Approved
                ? Approvals.ClarificationTimes.PausedDays(c.Facts.Clarifications, c.Facts.Calendar, c.Facts.Now)
                : null,
        })
        .ToList());

    private static SlaRequestPerformanceSection RequestPerformance(Context c) => c.Projection is { } p
        ? new(c.Sla.Status, p.DelayDays is { } delay ? SlaCalculator.RoundDown(delay) : null, c.Facts.Calendar.DateOf(p.ProjectedStop), p.Risk, p.UsesCompanyHistory)
        : new(c.Sla.Status, null, null, null, false);

    private static SlaTrendSection Trend(Context c)
    {
        var minimum = c.Facts.Settings.MinimumSampleSize;
        return new SlaTrendSection(c.Data.Purpose.Name, c.Analytics.Months
            .Select(m => new SlaTrendMonthView(
                m.Month.ToString("yyyy-MM", CultureInfo.InvariantCulture),
                m.Completed,
                SlaFigures.Percent(m.Met, m.Completed, minimum),
                SlaFigures.NotEnoughData(m.Completed, minimum)))
            .ToList());
    }

    private static PerformanceMetricsYtdSection YearToDate(Context c)
    {
        var minimum = c.Facts.Settings.MinimumSampleSize;
        var totals = c.Analytics.YearToDate;
        return new PerformanceMetricsYtdSection(
            c.Data.Purpose.Name,
            c.Analytics.Year,
            totals.Completed,
            SlaFigures.Percent(totals.Met, totals.Completed, minimum),
            SlaFigures.Average(totals.AverageSlaDays, totals.Completed, minimum),
            totals.Met,
            totals.Breached,
            SlaFigures.Percent(totals.Breached, totals.Completed, minimum),
            SlaFigures.NotEnoughData(totals.Completed, minimum));
    }

    private static RelatedPerformanceSection Related(Context c)
    {
        var minimum = c.Facts.Settings.MinimumSampleSize;
        var a = c.Analytics;
        var clinic = a.Clinic is { } figure && c.Data.ClinicName is { } name
            ? new ClinicFigureView(name, SlaFigures.Average(figure.AverageDays, figure.Sample, minimum), figure.Sample, SlaFigures.NotEnoughData(figure.Sample, minimum))
            : null;
        return new RelatedPerformanceSection(
            clinic,
            new AverageFigureView(SlaFigures.Average(a.Approval.AverageDays, a.Approval.Sample, minimum), a.Approval.Sample, SlaFigures.NotEnoughData(a.Approval.Sample, minimum)),
            new OverallCycleView(
                c.Data.Purpose.Name,
                SlaFigures.Average(a.OverallCycle.AverageDays, a.OverallCycle.Sample, minimum),
                a.OverallCycle.Sample,
                SlaFigures.NotEnoughData(a.OverallCycle.Sample, minimum)));
    }

    /// <summary>What every section works from, worked out once.</summary>
    private sealed class Context
    {
        public Context(SlaTabFacts facts)
        {
            Facts = facts;
            // The same calculation as the strip, the Overview and Request Details (S1).
            Sla = RequestDetailBuilder.Sla(facts.Data, facts.Calendar, facts.Now);
            Timeline = SlaStepTimeline.Build(facts.Data, facts.DraftCreatedAt, facts.Steps, facts.Calendar, facts.Now);
            Projection = SlaProjectionCalculator.Project(Sla, Timeline, facts.Medians, facts.Settings, facts.Calendar, facts.Now);
        }

        public SlaTabFacts Facts { get; }

        public RequestDetailData Data => Facts.Data;

        public SlaResult Sla { get; }

        public SlaStepTimeline Timeline { get; }

        public SlaProjection? Projection { get; }

        /// <summary>Section B's figures; throws (an error section) when the viewer has the permission but they weren't read.</summary>
        public SlaAnalyticsFacts Analytics => Facts.Analytics ?? throw new InvalidOperationException("The company figures weren't read.");
    }
}
