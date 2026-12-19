using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The SLA &amp; Performance tab (medical-request-sla-tab.md, S1 to S13; contract in medical-request-detail.md,
/// section 16): durations and variance, the projection and the risk, the insights, the outcome rows, the minimum
/// sample, Section B, and that no other tab's SLA changes.
/// </summary>
public sealed class SlaPerformanceTests
{
    private static readonly TimeSpan Manila = TimeSpan.FromHours(8);

    private static DateTimeOffset At(int month, int day, int hour, int minute = 0) => new(2026, month, day, hour, minute, 0, Manila);

    // The draft was created an hour before it was submitted (Monday 7 December 2026, 08:30 Manila).
    private static readonly DateTimeOffset DraftCreated = Submitted.AddHours(-1);

    // The way to completion: approved Monday 11:30, scheduled Monday 14:30, checked in Tuesday 09:00, results Tuesday
    // 15:00, completed Wednesday 10:00.
    private static readonly DateTimeOffset ScheduledAt = Approved.AddHours(3);
    private static readonly DateTimeOffset CheckedInAt = At(12, 8, 9);
    private static readonly DateTimeOffset ResultsAt = At(12, 8, 15);
    private static readonly DateTimeOffset CompletedAt = At(12, 9, 10);

    private static readonly RequestViewerContext WithAnalytics = AsApprover with { CanViewSlaAnalytics = true };

    private static StatusChangeView To(MedicalRequestStage from, MedicalRequestStage to, DateTimeOffset at) => new(from, to, at, MedicalOfficer);

    /// <summary>A request at <paramref name="stage"/> on the usual way there; <paramref name="approvedAt"/> moves the approval and what follows it.</summary>
    private static RequestDetailData Request(MedicalRequestStage stage, DateTimeOffset? approvedAt = null)
    {
        var shift = (approvedAt ?? Approved) - Approved;
        var path = new List<StatusChangeView>();
        var rank = RequestMilestones.Rank(stage);
        if (rank >= 1) path.Add(To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Approved + shift));
        if (rank >= 2) path.Add(To(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, ScheduledAt + shift));
        if (rank >= 3) path.Add(To(MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, CheckedInAt + shift));
        if (rank >= 4) path.Add(To(MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, ResultsAt + shift));
        if (rank >= 5) path.Add(To(MedicalRequestStage.ForReview, MedicalRequestStage.Completed, CompletedAt + shift));
        var data = Data(stage, [.. path]);
        return stage == MedicalRequestStage.Completed ? data with { CompletedAt = CompletedAt + shift } : data;
    }

    private static RequestDetailData Rejected() =>
        Data(MedicalRequestStage.Rejected, To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected, Approved));

    private static RequestDetailData CancelledAfterScheduling() => Request(MedicalRequestStage.Scheduled) with
    {
        Stage = MedicalRequestStage.Cancelled,
        History = [.. Request(MedicalRequestStage.Scheduled).History, To(MedicalRequestStage.Scheduled, MedicalRequestStage.Cancelled, CheckedInAt)],
    };

    private static SlaStepTimeline Timeline(RequestDetailData data, DateTimeOffset? now = null) =>
        SlaStepTimeline.Build(data, DraftCreated, null, Calendar, now ?? Now);

    private static StepDuration Step(SlaStepTimeline timeline, string key) => timeline.Steps.Single(s => s.Step.Step.Key == key);

    private static SlaTabView Tab(
        RequestDetailData data,
        RequestViewerContext? viewer = null,
        DateTimeOffset? now = null,
        IReadOnlyList<StepMedian>? medians = null,
        SlaPerformanceSettings? settings = null,
        SlaAnalyticsFacts? analytics = null) =>
        SlaTabBuilder.Build(new SlaTabFacts(
            data, viewer ?? AsApprover, Calendar, now ?? Now, DraftCreated, null, settings ?? SlaPerformanceSettings.Default, medians ?? [], analytics));

    private static T Section<T>(SlaTabView tab, string type) => (T)tab.Sections.Single(s => s.Type == type).Data!;

    private static IReadOnlyList<string> Insights(SlaTabView tab) =>
        Section<SlaInsightsSection>(tab, SlaTabSectionTypes.SlaInsights).Items.Select(i => i.Key).ToList();

    private static StepMedian Median(string key, decimal days, int sample = 10) => new(key, days, sample);

    // ---- AddWorkingTime (C6) ----

    [Fact]
    public void AddWorkingTime_WithinADay()
    {
        Assert.Equal(At(12, 7, 18), Calendar.AddWorkingTime(At(12, 7, 12), 0.25m));
        Assert.Equal(At(12, 7, 12), Calendar.AddWorkingTime(At(12, 7, 12), 0m));
    }

    [Fact]
    public void AddWorkingTime_SkipsTheWeekend()
    {
        // Friday 11 Dec 12:00 + 1 working day: half of Friday, then half of Monday.
        Assert.Equal(At(12, 14, 12), Calendar.AddWorkingTime(At(12, 11, 12), 1m));

        // From Saturday, the time starts on Monday.
        Assert.Equal(At(12, 14, 6), Calendar.AddWorkingTime(At(12, 12, 10), 0.25m));
    }

    [Fact]
    public void AddWorkingTime_SkipsHolidays()
    {
        // Wednesday 23 Dec 12:00 + 2: half of Wednesday, Thursday 24, then Christmas and the weekend, half of Monday 28.
        Assert.Equal(At(12, 28, 12), Calendar.AddWorkingTime(At(12, 23, 12), 2m));
    }

    [Fact]
    public void AddWorkingTime_IsTheInverseOfWorkingTimeInDays()
    {
        var from = At(12, 22, 16, 45);
        foreach (var days in new[] { 0.1m, 0.75m, 1.5m, 3m, 7.25m })
        {
            var to = Calendar.AddWorkingTime(from, days);
            Assert.Equal(days, Math.Round(Calendar.WorkingTimeInDays(from, to), 6));
        }
    }

    // ---- Durations and variance (S2) ----

    [Fact]
    public void Durations_OfACompletedRequest_AreTheWorkingTimeBetweenMilestones()
    {
        var timeline = Timeline(Request(MedicalRequestStage.Completed));

        // Created 08:30 → submitted 09:30 (1 h); → approved 11:30 (2 h); → scheduled 14:30 (3 h); → checked in Tuesday
        // 09:00 (18.5 h); → results 15:00 (6 h); → completed Wednesday 10:00 (19 h). Each day counts 24 hours.
        Assert.Equal([0.0m, 0.0m, 0.1m, 0.7m, 0.2m, 0.7m], timeline.Steps.Select(s => s.ShownDays!.Value));
        Assert.Equal(0.25m, Step(timeline, RequestMilestones.ResultsClearance).Days);
        Assert.All(timeline.Steps, s => Assert.Equal(StepTimeliness.OnTime, s.Timeliness));
        Assert.All(timeline.Steps, s => Assert.False(s.NotRecorded));
    }

    [Fact]
    public void Variance_IsTheShownDurationMinusTheTarget_WithItsSign()
    {
        // Faster: clinic scheduling took 0.1 against 1.
        Assert.Equal(-0.9m, Step(Timeline(Request(MedicalRequestStage.Completed)), RequestMilestones.ClinicScheduled).VarianceDays);

        // On target: submitted Monday 09:30, approved Tuesday 09:30.
        var onTarget = Timeline(Request(MedicalRequestStage.Approved, At(12, 8, 9, 30)), At(12, 8, 12));
        Assert.Equal(0.0m, Step(onTarget, RequestMilestones.Approved).VarianceDays);

        // Slower: approved Wednesday 16:30, 2.2 working days for a 1-day target.
        var slower = Timeline(Request(MedicalRequestStage.Approved, At(12, 9, 16, 30)), At(12, 10, 9));
        Assert.Equal(2.2m, Step(slower, RequestMilestones.Approved).ShownDays);
        Assert.Equal(1.2m, Step(slower, RequestMilestones.Approved).VarianceDays);
    }

    [Fact]
    public void Durations_SkipWeekendsAndHolidays()
    {
        // Approved Friday 11 Dec 16:00, scheduled Monday 14 Dec 10:00: 8 h on Friday + 10 h on Monday.
        var friday = Data(MedicalRequestStage.Scheduled,
            To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, At(12, 11, 16)),
            To(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, At(12, 14, 10)));
        Assert.Equal(0.75m, Step(Timeline(friday, At(12, 14, 12)), RequestMilestones.ClinicScheduled).Days);

        // Approved Wednesday 23 Dec 12:00, scheduled Monday 28 Dec 12:00: half, Thursday 24, (Christmas, weekend), half.
        var christmas = Data(MedicalRequestStage.Scheduled,
            To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, At(12, 23, 12)),
            To(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, At(12, 28, 12)));
        Assert.Equal(2m, Step(Timeline(christmas, At(12, 28, 13)), RequestMilestones.ClinicScheduled).Days);
    }

    [Fact]
    public void TheStepInProgress_HasItsTimeSoFar_WithoutVariance()
    {
        // Approved Monday 11:30, viewed Wednesday 12:00: Clinic Scheduling has run 2 days and 30 minutes.
        var timeline = Timeline(Request(MedicalRequestStage.Approved));
        var current = Step(timeline, RequestMilestones.ClinicScheduled);

        Assert.Equal(ProcessStepStatus.InProgress, current.Step.Status);
        Assert.Equal(2.0m, current.ShownDays);
        Assert.Null(current.VarianceDays);
        Assert.Equal(StepTimeliness.InProgress, current.Timeliness);
        Assert.All(timeline.Steps.Skip(3), s => Assert.Equal((null, StepTimeliness.NotStarted), (s.Days, s.Timeliness)));
    }

    [Fact]
    public void TheStepWhereTheRequestEnded_RunsToTheEnd_WithoutVarianceOrTimeliness()
    {
        var timeline = Timeline(CancelledAfterScheduling());
        var ended = Step(timeline, RequestMilestones.MedicalExamination);

        Assert.Equal(ProcessStepStatus.Cancelled, ended.Step.Status);
        Assert.Equal(CheckedInAt, ended.EndedAt);
        Assert.Equal(0.7m, ended.ShownDays);
        Assert.Null(ended.VarianceDays);
        Assert.Null(ended.Timeliness);
        Assert.All(timeline.Steps.Skip(4), s => Assert.Equal((null, null), (s.Days, s.Timeliness)));
        Assert.Equal(CheckedInAt, timeline.EndedAt);
    }

    [Fact]
    public void AMissingTime_IsNotRecorded()
    {
        // Scheduled with no Approved entry (older data): the approval time is unknown.
        var older = Data(MedicalRequestStage.Scheduled, To(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, ScheduledAt));
        var timeline = Timeline(older);

        Assert.True(Step(timeline, RequestMilestones.Approved).NotRecorded);
        Assert.True(Step(timeline, RequestMilestones.ClinicScheduled).NotRecorded);
        Assert.Null(Step(timeline, RequestMilestones.Approved).Days);
        Assert.False(Step(timeline, RequestMilestones.Created).NotRecorded);
    }

    [Fact]
    public void Timeliness_IsProcessTrackingsMilestoneTiming()
    {
        // Approved Friday 11 Dec: Approval was due Wednesday 9 Dec (creation + 2), so it is Late though the SLA runs.
        var late = Timeline(Request(MedicalRequestStage.Approved, At(12, 11, 10)), At(12, 11, 12));

        Assert.Equal(StepTimeliness.Late, Step(late, RequestMilestones.Approved).Timeliness);
        Assert.Equal(StepTimeliness.OnTime, Step(late, RequestMilestones.Created).Timeliness);
    }

    // ---- Projection and risk (S3) ----

    // Approved Monday 7 Dec 12:00; due Monday 14 Dec (the SLA ends Tuesday 15 Dec 00:00). Viewed Tuesday 8 Dec 12:00,
    // so Clinic Scheduling has run exactly 1 day and 4.5 working days are left before the due time.
    private static readonly DateTimeOffset NoonApproval = At(12, 7, 12);
    private static readonly DateTimeOffset TuesdayNoon = At(12, 8, 12);

    private static SlaRequestPerformanceSection Performance(
        RequestDetailData data, DateTimeOffset now, IReadOnlyList<StepMedian>? medians = null, SlaPerformanceSettings? settings = null) =>
        Section<SlaRequestPerformanceSection>(Tab(data, now: now, medians: medians, settings: settings), SlaTabSectionTypes.SlaRequestPerformance);

    private static SlaProjection? Projection(RequestDetailData data, DateTimeOffset now, IReadOnlyList<StepMedian>? medians = null, SlaPerformanceSettings? settings = null)
    {
        var sla = RequestDetailBuilder.Sla(data, Calendar, now);
        return SlaProjectionCalculator.Project(sla, Timeline(data, now), medians ?? [], settings ?? SlaPerformanceSettings.Default, Calendar, now);
    }

    [Fact]
    public void WithoutHistory_TheProjectionUsesTheTargets()
    {
        // Clinic Scheduling's target is used up; Medical Examination and Results & Clearance take 1 day each.
        var projection = Projection(Request(MedicalRequestStage.Approved, NoonApproval), TuesdayNoon)!;

        Assert.Equal(2m, projection.LeftDays);
        Assert.Equal(At(12, 10, 12), projection.ProjectedStop);
        Assert.Null(projection.DelayDays);
        Assert.Equal(DelayRisk.Low, projection.Risk);
        Assert.False(projection.UsesCompanyHistory);
    }

    [Fact]
    public void WithHistory_TheProjectionUsesTheCompanyMedians_FromTheMinimumSample()
    {
        var data = Request(MedicalRequestStage.Approved, NoonApproval);
        IReadOnlyList<StepMedian> medians = [Median(RequestMilestones.MedicalExamination, 2.5m), Median(RequestMilestones.ResultsClearance, 2.1m)];

        var projection = Projection(data, TuesdayNoon, medians)!;
        Assert.Equal(4.6m, projection.LeftDays);
        Assert.True(projection.UsesCompanyHistory);
        Assert.Equal(0.1m, Math.Round(projection.DelayDays!.Value, 6));
        Assert.Equal(DelayRisk.High, projection.Risk);

        // The badge doesn't follow the projection (S4).
        Assert.Equal(SlaStatus.OnTrack, Performance(data, TuesdayNoon, medians).Status);

        // One sample short of N: the targets again.
        var tooFew = Projection(data, TuesdayNoon, medians.Select(m => m with { Sample = 9 }).ToList())!;
        Assert.Equal(2m, tooFew.LeftDays);
        Assert.False(tooFew.UsesCompanyHistory);
    }

    [Fact]
    public void ProjectedExactlyAtTheDueTime_IsNoDelay_ButNoSlack()
    {
        IReadOnlyList<StepMedian> medians = [Median(RequestMilestones.MedicalExamination, 2.5m), Median(RequestMilestones.ResultsClearance, 2m)];

        var projection = Projection(Request(MedicalRequestStage.Approved, NoonApproval), TuesdayNoon, medians)!;

        Assert.Equal(At(12, 15, 0), projection.ProjectedStop);
        Assert.Null(projection.DelayDays);
        Assert.Equal(0m, projection.SlackDays);
        Assert.Equal(DelayRisk.Medium, projection.Risk);
    }

    [Theory]
    [InlineData(1.5, DelayRisk.Low)] // slack exactly X = 1
    [InlineData(1.6, DelayRisk.Medium)] // slack 0.9
    public void RiskIsMedium_WhenTheSlackIsBelowX(double examinationMedian, DelayRisk risk)
    {
        IReadOnlyList<StepMedian> medians = [Median(RequestMilestones.MedicalExamination, (decimal)examinationMedian), Median(RequestMilestones.ResultsClearance, 2m)];

        var projection = Projection(Request(MedicalRequestStage.Approved, NoonApproval), TuesdayNoon, medians)!;

        Assert.Equal(risk, projection.Risk);
    }

    [Fact]
    public void RiskIsMedium_WhenAtRisk_EvenWithSlack()
    {
        // Monday 14 Dec 08:00: 16 hours left, At Risk. Fast medians put the stop at 12:48, 0.46 before the due time.
        IReadOnlyList<StepMedian> medians = [Median(RequestMilestones.MedicalExamination, 0.1m), Median(RequestMilestones.ResultsClearance, 0.1m)];
        var now = At(12, 14, 8);

        var projection = Projection(Request(MedicalRequestStage.Approved, NoonApproval), now, medians, SlaPerformanceSettings.Default with { RiskSlackDays = 0.1m })!;

        Assert.Equal(SlaStatus.AtRisk, RequestDetailBuilder.Sla(Request(MedicalRequestStage.Approved, NoonApproval), Calendar, now).Status);
        Assert.Null(projection.DelayDays);
        Assert.Equal(DelayRisk.Medium, projection.Risk);
    }

    [Fact]
    public void RiskIsHigh_WhenBreached()
    {
        var performance = Performance(Request(MedicalRequestStage.Approved, NoonApproval), At(12, 16, 9));

        Assert.Equal(SlaStatus.Breached, performance.Status);
        Assert.Equal(DelayRisk.High, performance.Risk);
        Assert.NotNull(performance.ProjectedDelayDays);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public void ThereIsNoProjection_UnlessTheSlaIsRunning(MedicalRequestStage stage)
    {
        var data = stage switch
        {
            MedicalRequestStage.Rejected => Rejected(),
            MedicalRequestStage.Cancelled => CancelledAfterScheduling(),
            _ => Request(stage),
        };

        var performance = Performance(data, Now);

        Assert.Null(performance.Risk);
        Assert.Null(performance.ProjectedCompletion);
        Assert.Null(performance.ProjectedDelayDays);
    }

    [Fact]
    public void ResultsRecorded_StopsTheSla_SoThereIsNoProjection()
    {
        var data = Request(MedicalRequestStage.ForReview) with
        {
            Results = new ResultsData(MedicalResult.FitToWork, MedicalClearance.Cleared, null, ResultsAt, null, ResultsAt, MedicalOfficer, [], null),
        };

        Assert.Null(Performance(data, Now).Risk);
        Assert.Equal(SlaCountdownKinds.Closed, Section<SlaCountdownSection>(Tab(data), SlaTabSectionTypes.SlaCountdown).Kind);
    }

    // ---- Insights (S7) ----

    [Fact]
    public void Insights_PendingApproval_SayTheSlaStartsAtApproval()
    {
        var items = Section<SlaInsightsSection>(Tab(Data(MedicalRequestStage.PendingApproval)), SlaTabSectionTypes.SlaInsights).Items;

        Assert.Equal(SlaInsightKeys.NotStarted, items[0].Key);
        Assert.Equal("5", items[0].Params["target"]);
    }

    [Fact]
    public void Insights_RejectedOrCancelled_SayNoSlaApplies()
    {
        Assert.Equal([SlaInsightKeys.NotApplicable], Insights(Tab(Rejected())));
        Assert.Equal(SlaInsightKeys.NotApplicable, Insights(Tab(CancelledAfterScheduling()))[0]);
    }

    [Fact]
    public void Insights_Closed_SayMetOrBreachedWithTheDays()
    {
        var met = Section<SlaInsightsSection>(Tab(Request(MedicalRequestStage.Completed)), SlaTabSectionTypes.SlaInsights).Items[0];
        Assert.Equal((SlaInsightKeys.ClosedMet, "1.4"), (met.Key, met.Params["days"]));

        // Completed two weeks late: Time Elapsed 15.4 against 5.
        var late = Request(MedicalRequestStage.Completed);
        late = late with { CompletedAt = At(12, 22, 10), History = [.. late.History.SkipLast(1), To(MedicalRequestStage.ForReview, MedicalRequestStage.Completed, At(12, 22, 10))] };
        var breached = Section<SlaInsightsSection>(Tab(late, now: At(12, 23, 9)), SlaTabSectionTypes.SlaInsights).Items[0];
        Assert.Equal(SlaInsightKeys.ClosedBreached, breached.Key);
        Assert.Equal(("10.4", "5.4"), (breached.Params["days"], breached.Params["over"]));
    }

    [Fact]
    public void Insights_OnTrack_WithLowRisk()
    {
        var tab = Tab(Request(MedicalRequestStage.Approved, NoonApproval), now: TuesdayNoon);

        Assert.Equal([SlaInsightKeys.OnTrack, SlaInsightKeys.NextCriticalSteps, SlaInsightKeys.NoRisk], Insights(tab));
        var next = Section<SlaInsightsSection>(tab, SlaTabSectionTypes.SlaInsights).Items[1];
        Assert.Equal("Clinic Scheduling", next.Params["step"]);
        Assert.Equal("Medical Examination", next.Params["next"]);
    }

    [Fact]
    public void Insights_ProjectedDelay_UsingCompanyHistory()
    {
        IReadOnlyList<StepMedian> medians = [Median(RequestMilestones.MedicalExamination, 2.5m), Median(RequestMilestones.ResultsClearance, 2.1m)];
        var tab = Tab(Request(MedicalRequestStage.Approved, NoonApproval), now: TuesdayNoon, medians: medians);

        Assert.Equal([SlaInsightKeys.ProjectedDelay, SlaInsightKeys.NextCriticalSteps, SlaInsightKeys.UsesCompanyHistory], Insights(tab));
        Assert.Equal("10", Section<SlaInsightsSection>(tab, SlaTabSectionTypes.SlaInsights).Items[2].Params["samples"]);
    }

    [Fact]
    public void Insights_AtRisk()
    {
        var keys = Insights(Tab(Request(MedicalRequestStage.Approved, NoonApproval), now: At(12, 14, 8)));

        Assert.Contains(SlaInsightKeys.AtRisk, keys);
        Assert.DoesNotContain(SlaInsightKeys.OnTrack, keys);
    }

    [Fact]
    public void Insights_BreachedOpen_WithTheDaysOverdue()
    {
        var item = Section<SlaInsightsSection>(Tab(Request(MedicalRequestStage.Approved, NoonApproval), now: At(12, 16, 12)), SlaTabSectionTypes.SlaInsights).Items[0];

        Assert.Equal((SlaInsightKeys.BreachedOpen, "1.5"), (item.Key, item.Params["days"]));
    }

    [Fact]
    public void Insights_NameTheSlowestStep_AndKeepAtMostFour()
    {
        // Approved Wednesday 9 Dec 09:30: Approval took 2 days against 1, but by its target date (On Time). Fast
        // medians keep the risk Low, so five rules apply; the last (no-risk) is dropped.
        IReadOnlyList<StepMedian> medians =
            [Median(RequestMilestones.ClinicScheduled, 0.5m), Median(RequestMilestones.MedicalExamination, 0.5m), Median(RequestMilestones.ResultsClearance, 0.5m)];
        var tab = Tab(Request(MedicalRequestStage.Approved, At(12, 9, 9, 30)), now: At(12, 9, 12), medians: medians);

        Assert.Equal([SlaInsightKeys.OnTrack, SlaInsightKeys.StepSlower, SlaInsightKeys.NextCriticalSteps, SlaInsightKeys.UsesCompanyHistory], Insights(tab));
        var slower = Section<SlaInsightsSection>(tab, SlaTabSectionTypes.SlaInsights).Items[1];
        Assert.Equal(("Approval", "1.0"), (slower.Params["step"], slower.Params["days"]));
    }

    [Fact]
    public void Insights_NoRisk_IsLeftOut_WhenAStepWasLate()
    {
        // Approved Friday 11 Dec: Approval was Late.
        var keys = Insights(Tab(Request(MedicalRequestStage.Approved, At(12, 11, 10)), now: At(12, 11, 12)));

        Assert.DoesNotContain(SlaInsightKeys.NoRisk, keys);
    }

    [Fact]
    public void Insights_OnlyCarryNumbersDatesAndStepNames()
    {
        var stepNames = StandardProcessDefinition.Steps.Select(s => s.Name).ToHashSet();
        IReadOnlyList<StepMedian> medians = [Median(RequestMilestones.MedicalExamination, 2.5m), Median(RequestMilestones.ResultsClearance, 2.1m)];
        var tabs = new[]
        {
            Tab(Request(MedicalRequestStage.Approved, NoonApproval), now: TuesdayNoon, medians: medians),
            Tab(Request(MedicalRequestStage.Approved, At(12, 9, 9, 30)), now: At(12, 9, 12)),
            Tab(Request(MedicalRequestStage.Completed)),
            Tab(CancelledAfterScheduling()),
        };

        var values = tabs.SelectMany(t => Section<SlaInsightsSection>(t, SlaTabSectionTypes.SlaInsights).Items).SelectMany(i => i.Params.Values);

        Assert.All(values, v => Assert.True(decimal.TryParse(v, System.Globalization.CultureInfo.InvariantCulture, out _) || stepNames.Contains(v), v));
    }

    // ---- Outcome rows (S5) ----

    private static SlaOutcomeFacts Outcome(RequestDetailData data, DateTimeOffset? resultsAt = null) => new(
        data.Id, data.Purpose.Id, 4, data.Stage, data.RequestedAt, DraftCreated, data.CompletedAt, resultsAt,
        data.PurposeSlaTargetWorkingDays, data.History, null);

    [Fact]
    public void ACompletedRequest_HasItsSlaOutcome_AndEachStepsDuration()
    {
        var data = Request(MedicalRequestStage.Completed);
        var facts = Outcome(data, ResultsAt);

        var row = SlaOutcomeBuilder.Build(facts, Calendar, SlaOutcomeBuilder.EndedAt(facts)!.Value)!;

        Assert.Equal((RequestSlaOutcome.Completed, CompletedAt, new DateOnly(2026, 12, 1)), (row.Outcome, row.EndedAt, row.EndedMonth));
        Assert.Equal((data.Id, 1, (int?)4), (row.RequestId, row.PurposeId, row.ClinicId));
        Assert.Equal(SlaStatus.Met, row.SlaStatus);
        Assert.Equal(5, row.TargetWorkingDays);

        // The SLA's own Time Elapsed, as the Overview shows it (stopped at the results).
        var overview = RequestDetailBuilder.Sla(data with { Results = new ResultsData(MedicalResult.FitToWork, MedicalClearance.Cleared, null, ResultsAt, null, ResultsAt, MedicalOfficer, [], null) }, Calendar, CompletedAt);
        Assert.Equal(overview.ElapsedDays, row.SlaDays);
        Assert.Equal(0.6m, row.SlaDays);

        Assert.Equal(2m / 24m, row.ApprovalDays);
        Assert.Equal(0.25m, row.ClinicDays);
        Assert.Equal(Calendar.WorkingTimeInDays(Submitted, CompletedAt), row.OverallDays);
        Assert.Equal(StandardProcessDefinition.Steps.Select(s => s.Key), row.Steps.Select(s => s.StepKey));
        Assert.Equal(0.25m, row.Steps.Single(s => s.StepKey == RequestMilestones.ResultsClearance).Days);
    }

    [Fact]
    public void ACompletedRequest_FinishedLate_IsBreached()
    {
        var data = Request(MedicalRequestStage.Completed, At(12, 7, 11, 30));
        data = data with { CompletedAt = At(12, 22, 10) };

        var row = SlaOutcomeBuilder.Build(Outcome(data), Calendar, At(12, 22, 10))!;

        Assert.Equal(SlaStatus.Breached, row.SlaStatus);
    }

    [Fact]
    public void CancelledAndRejected_HaveNoSlaStatus_SoTheyAreNeverInARate()
    {
        var cancelled = Outcome(CancelledAfterScheduling());
        var cancelledRow = SlaOutcomeBuilder.Build(cancelled, Calendar, SlaOutcomeBuilder.EndedAt(cancelled)!.Value)!;

        Assert.Equal((RequestSlaOutcome.Cancelled, CheckedInAt), (cancelledRow.Outcome, cancelledRow.EndedAt));
        Assert.Null(cancelledRow.SlaStatus);
        Assert.Null(cancelledRow.SlaDays);
        Assert.Null(cancelledRow.OverallDays);
        Assert.Empty(cancelledRow.Steps);
        Assert.Equal(2m / 24m, cancelledRow.ApprovalDays);

        var rejected = Outcome(Rejected());
        var rejectedRow = SlaOutcomeBuilder.Build(rejected, Calendar, SlaOutcomeBuilder.EndedAt(rejected)!.Value)!;
        Assert.Equal(RequestSlaOutcome.Rejected, rejectedRow.Outcome);
        Assert.Null(rejectedRow.SlaStatus);
        Assert.Null(rejectedRow.ApprovalDays);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.ForReview)]
    public void AnOpenRequest_HasNoOutcome(MedicalRequestStage stage)
    {
        var facts = Outcome(Request(stage));

        Assert.Null(SlaOutcomeBuilder.EndedAt(facts));
        Assert.Null(SlaOutcomeBuilder.Build(facts, Calendar, Now));
    }

    [Fact]
    public void TheMonth_IsTheClientsMonth()
    {
        // 31 Dec 2026 17:00 UTC is 1 Jan 2027 01:00 in Manila.
        var data = CancelledAfterScheduling();
        var row = SlaOutcomeBuilder.Build(Outcome(data), Calendar, new DateTimeOffset(2026, 12, 31, 17, 0, 0, TimeSpan.Zero))!;

        Assert.Equal(new DateOnly(2027, 1, 1), row.EndedMonth);
    }

    [Fact]
    public void AnOlderCompletedRequestWithoutTimes_HasNoStepRows()
    {
        // Completed with no history beyond the submission: every later time is unknown.
        var data = Data(MedicalRequestStage.Completed) with { CompletedAt = CompletedAt };

        var row = SlaOutcomeBuilder.Build(Outcome(data), Calendar, CompletedAt)!;

        Assert.Empty(row.Steps);
        Assert.Null(row.ApprovalDays);
        Assert.NotNull(row.SlaStatus);
    }

    // ---- Minimum sample and percents (S5) ----

    [Theory]
    [InlineData(4, 4, null)]
    [InlineData(5, 5, 100)]
    [InlineData(4, 5, 80)]
    [InlineData(2, 3, null)]
    [InlineData(0, 0, null)]
    [InlineData(5, 6, 83)]
    public void APercent_NeedsTheMinimumSample(int part, int whole, int? percent) =>
        Assert.Equal(percent, SlaFigures.Percent(part, whole, 5));

    [Fact]
    public void AnAverage_NeedsTheMinimumSample()
    {
        Assert.Null(SlaFigures.Average(3.84m, 4, 5));
        Assert.Equal(3.8m, SlaFigures.Average(3.84m, 5, 5));
        Assert.Equal(3.9m, SlaFigures.Average(3.85m, 5, 5));
        Assert.True(SlaFigures.NotEnoughData(4, 5));
        Assert.False(SlaFigures.NotEnoughData(5, 5));
    }

    // ---- Section B (S9) ----

    private static readonly SlaAnalyticsFacts Company = new(
        2026,
        [
            new MonthCompliance(new DateOnly(2026, 7, 1), 12, 11),
            new MonthCompliance(new DateOnly(2026, 8, 1), 0, 0),
            new MonthCompliance(new DateOnly(2026, 9, 1), 5, 4),
            new MonthCompliance(new DateOnly(2026, 10, 1), 7, 7),
            new MonthCompliance(new DateOnly(2026, 11, 1), 9, 8),
            new MonthCompliance(new DateOnly(2026, 12, 1), 4, 4),
        ],
        new PeriodTotals(140, 127, 13, 3.84m),
        new AverageFigure(1.23m, 34),
        new AverageFigure(0.8m, 140),
        new AverageFigure(4.6m, 4));

    [Fact]
    public void SectionB_IsAbsent_WithoutThePermission()
    {
        var tab = Tab(Request(MedicalRequestStage.Approved), AsApprover, analytics: Company);

        Assert.Equal(SlaTabSectionTypes.Request, tab.Sections.Select(s => s.Type));
        Assert.DoesNotContain(tab.Sections, s => SlaTabSectionTypes.Company.Contains(s.Type));
    }

    [Fact]
    public void SectionB_IsSent_WithThePermission()
    {
        var tab = Tab(Request(MedicalRequestStage.Approved), WithAnalytics, analytics: Company);

        Assert.Equal([.. SlaTabSectionTypes.Request, .. SlaTabSectionTypes.Company], tab.Sections.Select(s => s.Type));
        Assert.All(tab.Sections, s => Assert.False(s.Error));
    }

    [Fact]
    public void SectionB_WithThePermissionButNoFigures_IsSentAsErrors()
    {
        var tab = Tab(Request(MedicalRequestStage.Approved), WithAnalytics);

        Assert.All(tab.Sections.Where(s => SlaTabSectionTypes.Company.Contains(s.Type)), s => Assert.True(s.Error));
        Assert.All(tab.Sections.Where(s => SlaTabSectionTypes.Request.Contains(s.Type)), s => Assert.False(s.Error));
    }

    [Fact]
    public void TheTrend_LeavesGaps_BelowTheMinimumSample()
    {
        var trend = Section<SlaTrendSection>(Tab(Request(MedicalRequestStage.Approved), WithAnalytics, analytics: Company), SlaTabSectionTypes.SlaTrend);

        Assert.Equal(["2026-07", "2026-08", "2026-09", "2026-10", "2026-11", "2026-12"], trend.Months.Select(m => m.Month));
        Assert.Equal([92, null, 80, 100, 89, null], trend.Months.Select(m => m.CompliancePercent));
        Assert.Equal([false, true, false, false, false, true], trend.Months.Select(m => m.NotEnoughData));
        Assert.Equal(4, trend.Months[^1].Completed);
        Assert.Equal("PEME (Pre-Employment Medical Examination)", trend.Purpose);
    }

    [Fact]
    public void TheYearToDate_AndTheRelatedAverages()
    {
        var tab = Tab(Request(MedicalRequestStage.Approved), WithAnalytics, analytics: Company);

        var ytd = Section<PerformanceMetricsYtdSection>(tab, SlaTabSectionTypes.PerformanceMetricsYtd);
        Assert.Equal((2026, 140, (int?)91, (decimal?)3.8m, 127, 13, (int?)9, false),
            (ytd.Year, ytd.TotalRequests, ytd.CompliancePercent, ytd.AverageCycleDays, ytd.OnTime, ytd.Delayed, ytd.DelayedPercent, ytd.NotEnoughData));

        var related = Section<RelatedPerformanceSection>(tab, SlaTabSectionTypes.RelatedPerformance);
        Assert.Equal(new ClinicFigureView("HealthFirst Medical Center", 1.2m, 34, false), related.Clinic);
        Assert.Equal(new AverageFigureView(0.8m, 140, false), related.Approval);
        Assert.Equal((null, 4, true), (related.OverallCycle.AverageDays, related.OverallCycle.Sample, related.OverallCycle.NotEnoughData));
    }

    [Fact]
    public void TheYearToDate_BelowTheMinimumSample_StillSendsTheCounts()
    {
        var few = Company with { YearToDate = new PeriodTotals(4, 3, 1, 4.1m) };

        var ytd = Section<PerformanceMetricsYtdSection>(Tab(Request(MedicalRequestStage.Approved), WithAnalytics, analytics: few), SlaTabSectionTypes.PerformanceMetricsYtd);

        Assert.Equal((4, 3, 1, true), (ytd.TotalRequests, ytd.OnTime, ytd.Delayed, ytd.NotEnoughData));
        Assert.Null(ytd.CompliancePercent);
        Assert.Null(ytd.DelayedPercent);
        Assert.Null(ytd.AverageCycleDays);
    }

    [Fact]
    public void WithoutAClinic_RelatedPerformanceHasNoClinic()
    {
        var tab = Tab(Request(MedicalRequestStage.Approved) with { ClinicName = null }, WithAnalytics, analytics: Company with { Clinic = null });

        Assert.Null(Section<RelatedPerformanceSection>(tab, SlaTabSectionTypes.RelatedPerformance).Clinic);
    }

    [Fact]
    public async Task TheReader_FillsTheTrendsMonths_AndReadsTheYearToDate()
    {
        var store = new FakeStore();

        var facts = await SlaAnalyticsReader.ReadAsync(store, 1, 4, Calendar, Now, CancellationToken.None);

        Assert.Equal(Enumerable.Range(7, 6).Select(m => new DateOnly(2026, m, 1)), facts.Months.Select(m => m.Month));
        Assert.Equal([0, 0, 5, 0, 0, 2], facts.Months.Select(m => m.Completed));
        Assert.Equal((new DateOnly(2026, 7, 1), new DateOnly(2026, 12, 1)), store.TrendRange);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 1)), store.YearRange);
        Assert.Equal(4, store.ClinicId);
        Assert.Equal(2026, facts.Year);

        var withoutClinic = await SlaAnalyticsReader.ReadAsync(store, 1, null, Calendar, Now, CancellationToken.None);
        Assert.Null(withoutClinic.Clinic);

        await SlaAnalyticsReader.MediansAsync(store, 1, Calendar, Now, CancellationToken.None);
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 1)), store.MedianRange);
    }

    private sealed class FakeStore : ISlaPerformanceStore
    {
        public (DateOnly, DateOnly) TrendRange { get; private set; }

        public (DateOnly, DateOnly) YearRange { get; private set; }

        public (DateOnly, DateOnly) MedianRange { get; private set; }

        public int? ClinicId { get; private set; }

        public Task<SlaPerformanceSettings> SettingsAsync(CancellationToken cancellationToken) => Task.FromResult(SlaPerformanceSettings.Default);

        public Task<IReadOnlyList<StepMedian>> StepMediansAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
        {
            MedianRange = (fromMonth, toMonth);
            return Task.FromResult<IReadOnlyList<StepMedian>>([]);
        }

        public Task<IReadOnlyList<MonthCompliance>> MonthlyComplianceAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
        {
            TrendRange = (fromMonth, toMonth);
            return Task.FromResult<IReadOnlyList<MonthCompliance>>(
                [new MonthCompliance(new DateOnly(2026, 9, 1), 5, 5), new MonthCompliance(new DateOnly(2026, 12, 1), 2, 1)]);
        }

        public Task<PeriodTotals> TotalsAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
        {
            YearRange = (fromMonth, toMonth);
            return Task.FromResult(new PeriodTotals(7, 6, 1, 3m));
        }

        public Task<AverageFigure> ClinicAverageAsync(int clinicId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
        {
            ClinicId = clinicId;
            return Task.FromResult(new AverageFigure(1m, 7));
        }

        public Task<AverageFigure> ApprovalAverageAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(new AverageFigure(0.5m, 7));

        public Task<AverageFigure> OverallCycleAverageAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(new AverageFigure(4m, 7));
    }

    // ---- Sections (S6, S13) ----

    [Fact]
    public void ThePendingApprovalTab_StartsAtApproval()
    {
        var tab = Tab(Data(MedicalRequestStage.PendingApproval));

        Assert.Equal(new SlaCountdownSection(SlaCountdownKinds.NotStarted, null, null, SlaStatus.NotStarted), Section<SlaCountdownSection>(tab, SlaTabSectionTypes.SlaCountdown));
        var rows = Section<StepPerformanceSection>(tab, SlaTabSectionTypes.StepPerformance).Rows;
        Assert.Equal([ProcessStepStatus.Completed, ProcessStepStatus.InProgress], rows.Take(2).Select(r => r.Status));
        Assert.All(rows.Skip(2), r => Assert.Equal(StepTimeliness.NotStarted, r.Timeliness));
        Assert.Null(Section<SlaProgressSection>(tab, SlaTabSectionTypes.SlaProgress).Percent);
    }

    [Fact]
    public void TheCountdown_RunsThenGoesOverdueThenCloses()
    {
        var open = Request(MedicalRequestStage.Approved, NoonApproval);

        Assert.Equal(SlaCountdownKinds.Running, Section<SlaCountdownSection>(Tab(open, now: TuesdayNoon), SlaTabSectionTypes.SlaCountdown).Kind);
        var overdue = Section<SlaCountdownSection>(Tab(open, now: At(12, 16, 12)), SlaTabSectionTypes.SlaCountdown);
        Assert.Equal((SlaCountdownKinds.Overdue, (decimal?)1.5m, SlaStatus.Breached), (overdue.Kind, overdue.Days, overdue.Status));
        var closed = Section<SlaCountdownSection>(Tab(Request(MedicalRequestStage.Completed)), SlaTabSectionTypes.SlaCountdown);
        Assert.Equal((SlaCountdownKinds.Closed, (decimal?)1.4m, SlaStatus.Met), (closed.Kind, closed.Days, closed.Status));
        Assert.Equal(SlaCountdownKinds.NotApplicable, Section<SlaCountdownSection>(Tab(Rejected()), SlaTabSectionTypes.SlaCountdown).Kind);
    }

    [Fact]
    public void TheProgress_IsTheElapsedShareOfTheTarget_WithTheStepsSoFar()
    {
        // Approved Monday 11:30, viewed Wednesday 12:00: 1.5 of 5 days used.
        var progress = Section<SlaProgressSection>(Tab(Request(MedicalRequestStage.Approved)), SlaTabSectionTypes.SlaProgress);

        Assert.Equal((1.5m, 5, 30), (progress.ElapsedDays!.Value, progress.TargetWorkingDays, progress.Percent!.Value));
        Assert.Equal([MilestoneState.Completed, MilestoneState.Completed, MilestoneState.Current, MilestoneState.Upcoming], progress.Steps.Take(4).Select(s => s.State));
        Assert.Equal([0.0m, 0.0m, 2.0m, null], progress.Steps.Take(4).Select(s => s.DurationDays));
    }

    [Fact]
    public void TheStepTable_HasSixRowsWithTargetsAndVariance()
    {
        var rows = Section<StepPerformanceSection>(Tab(Request(MedicalRequestStage.Completed)), SlaTabSectionTypes.StepPerformance).Rows;

        Assert.Equal([1, 2, 3, 4, 5, 6], rows.Select(r => r.Number));
        Assert.Equal(StandardProcessDefinition.Steps.Select(s => s.TargetWorkingDays), rows.Select(r => r.TargetDays));
        Assert.Equal([-0.5m, -1.0m, -0.9m, -0.3m, -0.8m, 0.2m], rows.Select(r => r.VarianceDays!.Value));
        Assert.All(rows, r => Assert.False(r.InProgress));
    }

    [Fact]
    public void ASectionThatFails_IsSentAsAnError()
    {
        var section = SlaTabBuilder.Section(SlaTabSectionTypes.SlaTrend, () => throw new InvalidOperationException("boom"));

        Assert.Equal(new SlaTabSection(SlaTabSectionTypes.SlaTrend, null, Error: true), section);
    }

    // ---- One SLA calculation (S1): no other tab's SLA changes ----

    private static IEnumerable<RequestDetailData> EveryStatus()
    {
        foreach (var (_, data, _) in Cases())
        {
            yield return data;
        }

        foreach (var stage in new[] { MedicalRequestStage.Approved, MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, MedicalRequestStage.Completed })
        {
            yield return Request(stage);
            yield return Request(stage, At(12, 1, 10));
        }

        yield return CancelledAfterScheduling();
    }

    [Fact]
    public void TheSharedFacts_GiveTheSameSlaAsBefore()
    {
        foreach (var data in EveryStatus())
        {
            // The facts as RequestDetailBuilder.Sla read them before they were shared.
            var approvedAt = data.History.Where(h => h.ToStatus == MedicalRequestStage.Approved).Select(h => (DateTimeOffset?)h.ChangedAt).Min();
            var before = SlaCalculator.Calculate(
                new SlaFacts(data.Stage, approvedAt, data.RequestedAt, data.CompletedAt, data.PurposeSlaTargetWorkingDays ?? 5, data.Results?.RecordedAt),
                Calendar,
                Now);

            Assert.Equal(before, RequestDetailBuilder.Sla(data, Calendar, Now));
            Assert.Equal(SlaView.From(before), RequestDetailBuilder.Detail(data, AsApprover, Calendar, Now).Sla);
        }
    }

    [Fact]
    public void TheTab_ShowsTheSameSlaAsTheStrip()
    {
        foreach (var data in EveryStatus())
        {
            var strip = RequestDetailBuilder.Detail(data, AsApprover, Calendar, Now).Sla;
            var tab = Tab(data);
            var summary = Section<SlaSummarySection>(tab, SlaTabSectionTypes.SlaSummary);
            var countdown = Section<SlaCountdownSection>(tab, SlaTabSectionTypes.SlaCountdown);

            Assert.Equal((strip.Status, strip.TargetWorkingDays, strip.StartedAt, strip.DueDate, strip.Remaining),
                (summary.Status, summary.TargetWorkingDays, summary.StartedAt, summary.DueDate, summary.Remaining));
            Assert.Equal(strip.Status, countdown.Status);
            Assert.Equal(strip.Status, Section<SlaRequestPerformanceSection>(tab, SlaTabSectionTypes.SlaRequestPerformance).Status);
        }
    }

    // ---- The permission (S9) ----

    [Fact]
    public void ThePermission_IsInTheCatalog()
    {
        var info = Permissions.All.Single(p => p.Code == Permissions.MedicalRequestsViewSlaAnalytics);

        Assert.Equal("medical-requests.view-sla-analytics", info.Code);
        Assert.Equal(("Medical Requests", "View company SLA performance"), (info.Module, info.Description));
    }
}
