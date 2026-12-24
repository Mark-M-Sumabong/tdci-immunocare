using System.Text.Json;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The Process Tracking tab (medical-request-process-tracking.md, D1 to D6; contract in medical-request-detail.md,
/// section 15): targets, statuses, owners, remarks and the four sections.
/// </summary>
public sealed class ProcessTrackingTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly TimeSpan Manila = TimeSpan.FromHours(8);

    // The draft was created an hour before it was submitted (Monday 7 December 2026, 08:30 Manila).
    private static readonly DateTimeOffset DraftCreated = Submitted.AddHours(-1);

    private static readonly IReadOnlyDictionary<int, IReadOnlyList<string>> Roles =
        new Dictionary<int, IReadOnlyList<string>> { [MedicalOfficer] = ["Administrator", "Medical Officer"] };

    // The way to completion: approved Monday 11:30, scheduled Monday 14:30, checked in Tuesday 09:00, results Tuesday
    // 15:00, completed Wednesday 10:00.
    private static readonly DateTimeOffset ScheduledAt = Approved.AddHours(3);
    private static readonly DateTimeOffset CheckedInAt = new(2026, 12, 8, 9, 0, 0, Manila);
    private static readonly DateTimeOffset ResultsAt = new(2026, 12, 8, 15, 0, 0, Manila);
    private static readonly DateTimeOffset CompletedAt = new(2026, 12, 9, 10, 0, 0, Manila);

    private static StatusChangeView To(MedicalRequestStage from, MedicalRequestStage to, DateTimeOffset at, int? by = MedicalOfficer, string? note = null) =>
        new(from, to, at, by, note);

    /// <summary>A request at <paramref name="stage"/>, with the status history of the way there.</summary>
    private static RequestDetailData At(MedicalRequestStage stage, string? note = null)
    {
        var path = new List<StatusChangeView>();
        var rank = RequestMilestones.Rank(stage);
        if (rank >= 1) path.Add(To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Approved, note: note));
        if (rank >= 2) path.Add(To(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, ScheduledAt, note: note));
        if (rank >= 3) path.Add(To(MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, CheckedInAt, note: note));
        if (rank >= 4) path.Add(To(MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, ResultsAt, note: note));
        if (rank >= 5) path.Add(To(MedicalRequestStage.ForReview, MedicalRequestStage.Completed, CompletedAt, note: note));
        return Data(stage, [.. path]);
    }

    private static RequestDetailData Rejected(string? note = null) => Data(
        MedicalRequestStage.Rejected, To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected, Approved, note: note));

    /// <summary>Cancelled after it was scheduled, with Cancel's reason.</summary>
    private static RequestDetailData CancelledAfterScheduling(string? note = null) => At(MedicalRequestStage.Scheduled, note) with
    {
        Stage = MedicalRequestStage.Cancelled,
        History = [.. At(MedicalRequestStage.Scheduled, note).History, To(MedicalRequestStage.Scheduled, MedicalRequestStage.Cancelled, CheckedInAt, Requester, note)],
        Cancellation = new CancellationData(CheckedInAt, Requester, "crew-unavailable", "Crew member unavailable"),
    };

    private static RequestDetailData CompletedWith(MedicalClearance clearance, string? secret = null) => At(MedicalRequestStage.Completed, secret) with
    {
        Results = new ResultsData(
            clearance == MedicalClearance.NotCleared ? MedicalResult.Unfit : MedicalResult.FitToWork, clearance, secret, ResultsAt, null, ResultsAt,
            MedicalOfficer, [], null),
        Finalization = new FinalizationData(CompletedAt, MedicalOfficer, secret, secret, "Crewing"),
    };

    private static ProcessTrackingView Tab(
        RequestDetailData data,
        RequestViewerContext? viewer = null,
        DateTimeOffset? now = null,
        IReadOnlyList<ProcessStep>? steps = null) =>
        ProcessTrackingBuilder.Build(new ProcessTrackingFacts(
            new OverviewFacts(data, viewer ?? AsApprover, Calendar, now ?? Now, [], Names, ApproverRoles, []), DraftCreated, steps, Roles));

    private static T Section<T>(ProcessTrackingView tab, string type) => (T)tab.Sections.Single(s => s.Type == type).Data!;

    private static IReadOnlyList<ProcessTrackingRowView> Rows(RequestDetailData data, RequestViewerContext? viewer = null) =>
        Section<ProcessTrackingDetailsSection>(Tab(data, viewer), ProcessTrackingSectionTypes.ProcessTrackingDetails).Rows;

    private static IReadOnlyList<KeyMilestoneRowView> Milestones(RequestDetailData data, DateTimeOffset? now = null, IReadOnlyList<ProcessStep>? steps = null) =>
        Section<KeyMilestonesSection>(Tab(data, now: now, steps: steps), ProcessTrackingSectionTypes.KeyMilestones).Rows;

    private static CurrentStepDetailsSection Current(RequestDetailData data, RequestViewerContext? viewer = null) =>
        Section<CurrentStepDetailsSection>(Tab(data, viewer), ProcessTrackingSectionTypes.CurrentStepDetails);

    private static DateOnly Day(int month, int day) => new(2026, month, day);

    // ---- Targets (D2) ----

    [Fact]
    public void TheTargets_CountFromCreation_ThenFromApproval_RoundingHalfDaysUp()
    {
        // Created Monday 7 Dec: +1 and +2 working days (0.5 and 1.5 rounded up). Approved Monday: +1, +2, +3 and +4 (3.5).
        var targets = MilestoneTargetCalculator.Targets(StandardProcessDefinition.Steps, DraftCreated, Approved, Calendar);

        Assert.Equal([Day(12, 8), Day(12, 9), Day(12, 8), Day(12, 9), Day(12, 10), Day(12, 11)], targets);
    }

    [Fact]
    public void TheTargets_SkipTheWeekend()
    {
        // Created Friday 4 Dec: Monday 7 and Tuesday 8. Approved Friday 11 Dec: Monday 14 to Thursday 17.
        var friday = new DateTimeOffset(2026, 12, 4, 16, 0, 0, Manila);
        var approvedFriday = new DateTimeOffset(2026, 12, 11, 16, 0, 0, Manila);

        var targets = MilestoneTargetCalculator.Targets(StandardProcessDefinition.Steps, friday, approvedFriday, Calendar);

        Assert.Equal([Day(12, 7), Day(12, 8), Day(12, 14), Day(12, 15), Day(12, 16), Day(12, 17)], targets);
    }

    [Fact]
    public void TheTargets_SkipHolidays()
    {
        // Approved Wednesday 23 Dec: Thursday 24; then Christmas and the weekend: Monday 28, Tuesday 29; Rizal Day (30): Thursday 31.
        var approvedBeforeChristmas = new DateTimeOffset(2026, 12, 23, 10, 0, 0, Manila);

        var targets = MilestoneTargetCalculator.Targets(StandardProcessDefinition.Steps, DraftCreated, approvedBeforeChristmas, Calendar);

        Assert.Equal([Day(12, 24), Day(12, 28), Day(12, 29), Day(12, 31)], targets.Skip(2));
    }

    [Fact]
    public void TheApprovalDay_IsTheClientsDay_NotUtcs()
    {
        // 23:59 Monday Manila is still Monday; 00:30 Tuesday Manila (Monday 16:30 UTC) is Tuesday.
        var lateMonday = new DateTimeOffset(2026, 12, 7, 23, 59, 0, Manila);
        var earlyTuesday = new DateTimeOffset(2026, 12, 7, 16, 30, 0, TimeSpan.Zero);

        Assert.Equal(Day(12, 8), MilestoneTargetCalculator.Targets(StandardProcessDefinition.Steps, DraftCreated, lateMonday, Calendar)[2]);
        Assert.Equal(Day(12, 9), MilestoneTargetCalculator.Targets(StandardProcessDefinition.Steps, DraftCreated, earlyTuesday, Calendar)[2]);
    }

    [Fact]
    public void BeforeApproval_TheLaterTargets_AreUnknown()
    {
        var targets = MilestoneTargetCalculator.Targets(StandardProcessDefinition.Steps, DraftCreated, null, Calendar);

        Assert.Equal([Day(12, 8), Day(12, 9), null, null, null, null], targets);
        Assert.Equal([null, null, null, null], Milestones(Data(MedicalRequestStage.PendingApproval)).Skip(2).Select(m => m.TargetDate));
    }

    [Fact]
    public void ARequestPastApprovalWithoutAnApprovalTime_CountsFromItsSubmission_AsTheSlaDoes()
    {
        // Older data: Approved, with no history entry for it.
        var older = Data(MedicalRequestStage.Approved);

        Assert.Equal(Day(12, 8), Milestones(older)[2].TargetDate);
    }

    [Fact]
    public void ZeroDayTargets_FallOnTheStartDayItself()
    {
        var zero = StandardProcessDefinition.Steps.Select(s => s with { TargetWorkingDays = 0m }).ToList();

        Assert.Equal([Day(12, 7), Day(12, 7), Day(12, 7), Day(12, 7), Day(12, 7), Day(12, 7)],
            MilestoneTargetCalculator.Targets(zero, DraftCreated, Approved, Calendar));
    }

    // ---- The snapshot (D1) ----

    [Fact]
    public void TheTab_UsesTheRequestsSnapshot_NotTheCurrentDefinition()
    {
        var snapshot = StandardProcessDefinition.Steps
            .Select(s => s.Key == RequestMilestones.ClinicScheduled ? s with { Name = "Clinic Booking", TargetWorkingDays = 3m } : s)
            .ToList();
        var read = ProcessSnapshotJson.Read(ProcessSnapshotJson.Write(snapshot));

        var rows = Milestones(At(MedicalRequestStage.Approved), steps: read);

        Assert.Equal(("Clinic Booking", Day(12, 10)), (rows[2].Name, rows[2].TargetDate));
        Assert.Equal(Day(12, 11), rows[3].TargetDate);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("[{\"key\":\"created\",\"name\":\"x\",\"responsibleRole\":\"x\",\"targetWorkingDays\":1,\"description\":\"x\",\"startsWhen\":\"x\"}]")]
    public void AMissingOrBrokenSnapshot_ReadsAsNone_AndTheTabUsesTheStandardSteps(string? json)
    {
        Assert.Null(ProcessSnapshotJson.Read(json));
        Assert.Equal(StandardProcessDefinition.Steps.Select(s => s.Name), Milestones(At(MedicalRequestStage.Approved)).Select(m => m.Name));
    }

    [Fact]
    public void TheSnapshot_RoundTrips()
    {
        Assert.Equal(StandardProcessDefinition.Steps, ProcessSnapshotJson.Read(ProcessSnapshotJson.Write(StandardProcessDefinition.Steps)));
    }

    // ---- The definition's rules (D1, D2) ----

    [Fact]
    public void TheStandardDefinition_IsValid_AgainstTheDefaultSla()
    {
        Assert.Empty(ProcessDefinitionRules.Validate(StandardProcessDefinition.Steps, SlaCalculator.DefaultTargetWorkingDays));
    }

    [Fact]
    public void ADefinition_KeepsTheSixStepsInOrder()
    {
        var reordered = StandardProcessDefinition.Steps.Reverse().ToList();
        var shorter = StandardProcessDefinition.Steps.Take(5).ToList();

        Assert.Single(ProcessDefinitionRules.Validate(reordered, 5));
        Assert.Single(ProcessDefinitionRules.Validate(shorter, 5));
    }

    [Fact]
    public void ADefinition_RefusesBadTargetsAndTexts_AndAPlanLongerThanTheSla()
    {
        var steps = StandardProcessDefinition.Steps.ToList();
        steps[0] = steps[0] with { TargetWorkingDays = 0.3m };
        steps[1] = steps[1] with { Name = " " };
        steps[2] = steps[2] with { TargetWorkingDays = 31m };

        var errors = ProcessDefinitionRules.Validate(steps, 5);

        Assert.Contains(errors, e => e.StartsWith("created: the target", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.StartsWith("approved: the name", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.StartsWith("clinic-scheduled: the target", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.StartsWith("The steps after approval", StringComparison.Ordinal));
        Assert.Single(ProcessDefinitionRules.Validate(StandardProcessDefinition.Steps, 3));
    }

    // ---- Step statuses (D3) ----

    public static TheoryData<string, RequestDetailData, ProcessStepStatus[]> Statuses()
    {
        const ProcessStepStatus C = ProcessStepStatus.Completed, I = ProcessStepStatus.InProgress, P = ProcessStepStatus.Pending,
            S = ProcessStepStatus.Skipped, X = ProcessStepStatus.Cancelled;
        return new()
        {
            { "PendingApproval", Data(MedicalRequestStage.PendingApproval), [C, I, P, P, P, P] },
            { "Approved", At(MedicalRequestStage.Approved), [C, C, I, P, P, P] },
            { "Scheduled", At(MedicalRequestStage.Scheduled), [C, C, C, I, P, P] },
            { "InProgress", At(MedicalRequestStage.InProgress), [C, C, C, C, I, P] },
            { "ForReview", At(MedicalRequestStage.ForReview), [C, C, C, C, C, I] },
            { "Completed", At(MedicalRequestStage.Completed), [C, C, C, C, C, C] },
            { "NotCleared", CompletedWith(MedicalClearance.NotCleared), [C, C, C, C, C, C] },
            { "Rejected", Rejected(), [C, X, S, S, S, S] },
            { "CancelledBeforeApproval", Data(MedicalRequestStage.Cancelled,
                To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Cancelled, Approved, Requester)), [C, X, S, S, S, S] },
            { "CancelledAfterScheduling", CancelledAfterScheduling(), [C, C, C, X, S, S] },
        };
    }

    [Theory]
    [MemberData(nameof(Statuses))]
    public void EachStatus_MapsToItsStepStatuses(string name, RequestDetailData data, ProcessStepStatus[] expected)
    {
        Assert.True(Enum.IsDefined(data.Stage), name);
        Assert.Equal(expected, Rows(data).Select(r => r.Status));
    }

    [Theory]
    [MemberData(nameof(Statuses))]
    public void EachStatus_BuildsEverySection_WithoutErrors(string name, RequestDetailData data, ProcessStepStatus[] expected)
    {
        var tab = Tab(data);

        Assert.Equal(ProcessTrackingSectionTypes.Default, tab.Sections.Select(s => s.Type));
        Assert.All(tab.Sections, s => Assert.False(s.Error, name));
        Assert.Equal(expected.Length, Rows(data).Count);
        Assert.All(Rows(data), r => Assert.Equal("step", r.Kind));
    }

    [Fact]
    public void AReopening_FollowsTheStepTheRequestStoppedAt()
    {
        Application.Approvals.ChangeRequestFact[] changes =
        [
            new(1, Domain.Approvals.ChangeRequestKind.Cancellation, Domain.Approvals.ChangeRequestStatus.Applied, RequestMilestones.MedicalExamination, ScheduledAt, CheckedInAt, "Ana", null),
            new(2, Domain.Approvals.ChangeRequestKind.Reopen, Domain.Approvals.ChangeRequestStatus.PendingApproval, null, CheckedInAt, null, "Ana", null),
        ];
        var tab = ProcessTrackingBuilder.Build(new ProcessTrackingFacts(
            new OverviewFacts(CancelledAfterScheduling(), AsApprover, Calendar, Now, [], Names, ApproverRoles, []), DraftCreated, null, Roles, changes));

        var rows = Section<ProcessTrackingDetailsSection>(tab, ProcessTrackingSectionTypes.ProcessTrackingDetails).Rows;

        Assert.Equal((ProcessStepStatus.Cancelled, RequestMilestones.MedicalExamination), (rows[3].Status, rows[3].Key));
        Assert.Equal(["change-request-1", "change-request-2"], rows.Skip(4).Take(2).Select(r => r.Key));
        Assert.Equal(RequestMilestones.MedicalExamination, rows[5].ParentKey);
    }

    [Fact]
    public void TheStepInProgress_StartsWhenThePreviousOneWasCompleted()
    {
        var rows = Rows(At(MedicalRequestStage.Scheduled));

        Assert.Equal(ScheduledAt, rows[3].At);
        Assert.Equal(ScheduledAt, rows[2].At);
        Assert.Null(rows[4].At);
    }

    [Fact]
    public void AnEndedRow_HasTheTimeItEnded_AndLaterRowsHaveNone()
    {
        var rows = Rows(CancelledAfterScheduling());

        Assert.Equal(CheckedInAt, rows[3].At);
        Assert.Null(rows[4].At);
    }

    // ---- Milestone statuses (D3) ----

    [Fact]
    public void AMilestone_IsDueToday_OnItsTargetDate_AndOverdue_FromTheNextDay()
    {
        var target = Day(12, 9);

        Assert.Equal(ProcessMilestoneStatus.Pending, StepStatusResolver.Open(target, Calendar, new DateTimeOffset(2026, 12, 8, 23, 59, 59, Manila)));
        Assert.Equal(ProcessMilestoneStatus.DueToday, StepStatusResolver.Open(target, Calendar, new DateTimeOffset(2026, 12, 9, 0, 0, 0, Manila)));
        Assert.Equal(ProcessMilestoneStatus.DueToday, StepStatusResolver.Open(target, Calendar, new DateTimeOffset(2026, 12, 9, 23, 59, 59, Manila)));
        Assert.Equal(ProcessMilestoneStatus.Overdue, StepStatusResolver.Open(target, Calendar, new DateTimeOffset(2026, 12, 10, 0, 0, 0, Manila)));
        Assert.Equal(ProcessMilestoneStatus.Pending, StepStatusResolver.Open(null, Calendar, Now));
    }

    [Fact]
    public void AnOpenRequest_ShowsOverdueAndDueToday_AgainstItsTargets()
    {
        // Approved Monday, viewed Wednesday noon: Clinic Scheduling was due Tuesday, Medical Examination is due today.
        var rows = Milestones(At(MedicalRequestStage.Approved));

        Assert.Equal(
            [ProcessMilestoneStatus.Completed, ProcessMilestoneStatus.Completed, ProcessMilestoneStatus.Overdue,
             ProcessMilestoneStatus.DueToday, ProcessMilestoneStatus.Pending, ProcessMilestoneStatus.Pending],
            rows.Select(r => r.Status));
    }

    [Fact]
    public void AnEndedRequest_IsNeverOverdue()
    {
        var rows = Milestones(Rejected(), now: new DateTimeOffset(2027, 1, 30, 12, 0, 0, Manila));

        Assert.Equal(
            [ProcessMilestoneStatus.Completed, ProcessMilestoneStatus.Cancelled, ProcessMilestoneStatus.Skipped,
             ProcessMilestoneStatus.Skipped, ProcessMilestoneStatus.Skipped, ProcessMilestoneStatus.Skipped],
            rows.Select(r => r.Status));
    }

    [Fact]
    public void ACompletedMilestone_IsOnTime_UntilTheEndOfItsTargetDate_ThenLate()
    {
        var target = Day(12, 9);

        Assert.Equal(MilestoneTimings.OnTime, StepStatusResolver.Timing(new DateTimeOffset(2026, 12, 9, 23, 59, 59, Manila), target, Calendar));
        Assert.Equal(MilestoneTimings.Late, StepStatusResolver.Timing(new DateTimeOffset(2026, 12, 10, 0, 0, 0, Manila), target, Calendar));
        Assert.Null(StepStatusResolver.Timing(null, target, Calendar));
        Assert.Null(StepStatusResolver.Timing(Now, null, Calendar));
    }

    [Fact]
    public void AllOnTime_ThenALateCompletion()
    {
        Assert.All(Milestones(At(MedicalRequestStage.Completed)), m => Assert.Equal(MilestoneTimings.OnTime, m.Timing));

        var late = At(MedicalRequestStage.Completed) with
        {
            History = [.. At(MedicalRequestStage.ForReview).History,
                To(MedicalRequestStage.ForReview, MedicalRequestStage.Completed, new DateTimeOffset(2026, 12, 14, 9, 0, 0, Manila))],
        };
        Assert.Equal(MilestoneTimings.Late, Milestones(late)[5].Timing);
    }

    [Fact]
    public void AMilestoneWithoutATime_HasNoTiming()
    {
        // Older data: Approved without a history entry for it.
        Assert.Null(Milestones(Data(MedicalRequestStage.Scheduled))[1].Timing);
    }

    // ---- Owners (D4) ----

    [Fact]
    public void ACompletedStep_ShowsWhoDidIt_WithTheirCurrentRoles()
    {
        var rows = Rows(At(MedicalRequestStage.Approved));

        Assert.Equal(new ProcessOwnerView(OwnerKinds.Person, "Ana Reyes", "Crewing Department"), rows[0].Owner);
        Assert.Equal(new ProcessOwnerView(OwnerKinds.Person, "Dr. Cruz", "Administrator, Medical Officer"), rows[1].Owner);
    }

    [Fact]
    public void TheStepInProgress_AndLaterSteps_ShowTheResponsibleRole()
    {
        var rows = Rows(At(MedicalRequestStage.Approved));

        Assert.Equal(new ProcessOwnerView(OwnerKinds.Responsible, null, "Clinic / Medical Provider"), rows[2].Owner);
        Assert.Equal(new ProcessOwnerView(OwnerKinds.Responsible, null, "HR – Planning & Deployment"), rows[5].Owner);
    }

    [Fact]
    public void APersonWithoutRoles_HasOnlyTheirName_AndSystemOrUnknownChanges_SaySo()
    {
        var byRequester = Data(MedicalRequestStage.Approved, To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Approved, Requester));
        var bySystem = Data(MedicalRequestStage.Approved, To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Approved, by: null));
        var byGoneUser = Data(MedicalRequestStage.Approved, To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Approved, by: 999));

        Assert.Equal(new ProcessOwnerView(OwnerKinds.Person, "Ana Reyes", null), Rows(byRequester)[1].Owner);
        Assert.Equal(new ProcessOwnerView(OwnerKinds.System, null, null), Rows(bySystem)[1].Owner);
        Assert.Equal(new ProcessOwnerView(OwnerKinds.Unknown, null, null), Rows(byGoneUser)[1].Owner);
        Assert.Equal(new ProcessOwnerView(OwnerKinds.Unknown, null, null), Rows(Data(MedicalRequestStage.Scheduled))[1].Owner);
    }

    [Fact]
    public void TheEndedRow_ShowsWhoEndedIt()
    {
        Assert.Equal(new ProcessOwnerView(OwnerKinds.Person, "Dr. Cruz", "Administrator, Medical Officer"), Rows(Rejected())[1].Owner);
        Assert.Equal(new ProcessOwnerView(OwnerKinds.Person, "Ana Reyes", null), Rows(CancelledAfterScheduling())[3].Owner);
    }

    // ---- Remarks (D5) ----

    [Fact]
    public void CompletedSteps_HaveTheirEventSummaries()
    {
        var remarks = Rows(At(MedicalRequestStage.Completed)).Select(r => r.Remark).ToList();

        Assert.Equal(("events.created", "PEME"), (remarks[0].Key, remarks[0].Params!["services"]));
        Assert.Equal("events.approved", remarks[1].Key);
        Assert.Equal(("events.clinic-scheduled", "HealthFirst Medical Center", "2026-12-15"),
            (remarks[2].Key, remarks[2].Params!["clinic"], remarks[2].Params!["date"]));
        Assert.Equal(("events.medical-examination", "HealthFirst Medical Center"), (remarks[3].Key, remarks[3].Params!["clinic"]));
        Assert.Equal("events.results-clearance", remarks[4].Key);
        Assert.Equal("events.fit-to-work", remarks[5].Key);
    }

    [Fact]
    public void WithoutServices_TheCreatedEvent_UsesItsPlainKey()
    {
        var remark = Rows(At(MedicalRequestStage.Approved) with { Services = [] })[0].Remark;

        Assert.Equal("events.created-plain", remark.Key);
        Assert.Empty(remark.Params!);
    }

    [Fact]
    public void ASubmissionBeforeTheDraftsCreation_StartsTheFirstTwoTargets()
    {
        // Seeded data: the draft row is newer than its submission. The targets start from the earlier of the two.
        var submitted = DraftCreated.AddDays(-14);
        var targets = Milestones(At(MedicalRequestStage.Approved) with { RequestedAt = submitted }).Select(m => m.TargetDate).ToList();

        Assert.Equal(Calendar.AddWorkingDays(Calendar.DateOf(submitted), 1), targets[0]);
        Assert.Equal(Calendar.AddWorkingDays(Calendar.DateOf(submitted), 2), targets[1]);
        Assert.Equal(submitted, MilestoneTargetCalculator.CreationStart(DraftCreated, submitted));
        Assert.Equal(DraftCreated, MilestoneTargetCalculator.CreationStart(DraftCreated, DraftCreated.AddHours(1)));
        Assert.Equal(DraftCreated, MilestoneTargetCalculator.CreationStart(DraftCreated, null));
    }

    [Fact]
    public void WithoutAClinic_TheSchedulingAndExaminationEvents_UseTheirPlainKeys()
    {
        var remarks = Rows(At(MedicalRequestStage.InProgress) with { ClinicName = null }).Select(r => r.Remark.Key).ToList();

        Assert.Equal(["events.clinic-scheduled-plain", "events.medical-examination-plain"], remarks.Skip(2).Take(2));
    }

    [Fact]
    public void TheStepInProgress_SaysWhatItWaitsFor()
    {
        Assert.Equal(("waiting.approved", "Medical Officer"),
            (Rows(Data(MedicalRequestStage.PendingApproval))[1].Remark.Key, Rows(Data(MedicalRequestStage.PendingApproval))[1].Remark.Params!["approverRoles"]));
        Assert.Equal("waiting.clinic-scheduled", Rows(At(MedicalRequestStage.Approved))[2].Remark.Key);
        var exam = Rows(At(MedicalRequestStage.Scheduled))[3].Remark;
        Assert.Equal(("waiting.medical-examination", "2026-12-15", "HealthFirst Medical Center"), (exam.Key, exam.Params!["date"], exam.Params!["clinic"]));
        Assert.Equal("waiting.results-clearance", Rows(At(MedicalRequestStage.InProgress))[4].Remark.Key);
        Assert.Equal("waiting.fit-to-work", Rows(At(MedicalRequestStage.ForReview))[5].Remark.Key);
    }

    [Fact]
    public void PendingSteps_ShowTheirDescription()
    {
        var pending = Rows(Data(MedicalRequestStage.PendingApproval))[2].Remark;

        Assert.Equal(new ProcessRemarkView(Text: "The clinic confirms the appointment date, time and facility."), pending);
        Assert.Equal(new ProcessRemarkView(Text: StandardProcessDefinition.Steps[4].Description), Rows(Rejected())[4].Remark);
    }

    [Fact]
    public void TheEndedRow_SaysWhy_WithTheCancelReasonsName_ButNeverTheRejectionsText()
    {
        Assert.Equal("events.rejected", Rows(Rejected("Crew failed a drug test"))[1].Remark.Key);
        Assert.Null(Rows(Rejected("Crew failed a drug test"))[1].Remark.Params!.Values.FirstOrDefault());
        var cancelled = Rows(CancelledAfterScheduling())[3].Remark;
        Assert.Equal(("events.cancelled", "Crew member unavailable"), (cancelled.Key, cancelled.Params!["reason"]));
        var older = Data(MedicalRequestStage.Cancelled, To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Cancelled, Approved));
        Assert.Equal("events.cancelled-plain", Rows(older)[1].Remark.Key);
    }

    [Fact]
    public void TheClearanceOutcome_IsShownOnlyWithViewClearance()
    {
        var notCleared = CompletedWith(MedicalClearance.NotCleared);

        Assert.Equal("events.fit-to-work", Rows(notCleared, AsApprover)[5].Remark.Key);
        var withClearance = Rows(notCleared, AsApprover with { CanViewClearance = true })[5].Remark;
        Assert.Equal(("events.fit-to-work-outcome", "not-cleared"), (withClearance.Key, withClearance.Params!["outcome"]));
    }

    public static TheoryData<string, RequestDetailData> ClinicalCases() => new()
    {
        { "Scheduled", At(MedicalRequestStage.Scheduled, Secret) },
        { "ForReview", At(MedicalRequestStage.ForReview, Secret) with { Results = CompletedWith(MedicalClearance.NotCleared, Secret).Results } },
        { "Completed, Not Cleared", CompletedWith(MedicalClearance.NotCleared, Secret) },
        { "Completed, restrictions", CompletedWith(MedicalClearance.ConditionallyCleared, Secret) },
        { "Rejected", Rejected(Secret) },
        { "Cancelled", CancelledAfterScheduling(Secret) },
    };

    private const string Secret = "SECRET-CLINICAL-TEXT";

    [Theory]
    [MemberData(nameof(ClinicalCases))]
    public void NoNoteOrClinicalField_EverReachesTheTab(string name, RequestDetailData data)
    {
        foreach (var viewer in new[] { AsRequester, AsApprover with { CanViewClinicalDocuments = true, CanViewClearance = true } })
        {
            var json = JsonSerializer.Serialize(Tab(data, viewer), Web);

            Assert.DoesNotContain(Secret, json, StringComparison.Ordinal);
            Assert.DoesNotContain("Unfit", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("FitWithRestrictions", json, StringComparison.OrdinalIgnoreCase);
            if (!viewer.CanViewClearance)
            {
                Assert.DoesNotContain("outcome", json, StringComparison.OrdinalIgnoreCase);
            }
        }

        Assert.NotNull(name);
    }

    // ---- Sections ----

    [Fact]
    public void WorkflowProgress_CountsTheCompletedSteps()
    {
        var progress = Section<WorkflowProgressSection>(Tab(At(MedicalRequestStage.Approved)), ProcessTrackingSectionTypes.WorkflowProgress);

        Assert.Equal((2, 6, 33), (progress.Completed, progress.Total, progress.Percent));
        Assert.Equal(
            [MilestoneState.Completed, MilestoneState.Completed, MilestoneState.Current, MilestoneState.Upcoming, MilestoneState.Upcoming, MilestoneState.Upcoming],
            progress.Steps.Select(s => s.State));
        Assert.Equal("Request Created", progress.Steps[0].Name);
        Assert.Equal(50, Section<WorkflowProgressSection>(Tab(At(MedicalRequestStage.Scheduled)), ProcessTrackingSectionTypes.WorkflowProgress).Percent);
        Assert.Equal(MilestoneState.Stopped,
            Section<WorkflowProgressSection>(Tab(Rejected()), ProcessTrackingSectionTypes.WorkflowProgress).Steps[1].State);
    }

    [Fact]
    public void CurrentStepDetails_WhileApproved_NamesTheClinic_ButNoScheduledDate()
    {
        var current = Current(At(MedicalRequestStage.Approved));

        Assert.Equal(new CurrentStepView(RequestMilestones.ClinicScheduled, "Clinic Scheduling", ProcessStepStatus.InProgress), current.Step);
        Assert.Null(current.ScheduledDate);
        Assert.Equal("HealthFirst Medical Center", current.Clinic);
        Assert.Equal("Clinic / Medical Provider", current.Owner);
        Assert.Equal(new NextStepView("Medical Examination", "At the scheduled clinic visit"), current.Next);
        Assert.Null(current.Closed);
    }

    [Fact]
    public void CurrentStepDetails_OnceScheduled_HasTheConfirmedAppointment()
    {
        var data = At(MedicalRequestStage.Scheduled) with { Schedule = new RequestedScheduleData(null, null, new TimeOnly(8, 0), "Asia/Manila", null) };

        var current = Current(data);

        Assert.Equal(new ScheduledDateView(Day(12, 15), "08:00"), current.ScheduledDate);
        Assert.Equal("HealthFirst Medical Center", current.Clinic);
    }

    [Fact]
    public void CurrentStepDetails_OnTheLastStep_HasNoNext()
    {
        var current = Current(At(MedicalRequestStage.ForReview));

        Assert.Equal(RequestMilestones.FitToWork, current.Step!.Key);
        Assert.Null(current.Next);
        Assert.Null(current.Clinic);
    }

    [Fact]
    public void CurrentStepDetails_OfAClosedRequest_SaysHowItClosed()
    {
        Assert.Equal(new ClosedView("completed", CompletedAt, null), Current(At(MedicalRequestStage.Completed)).Closed);
        var completedWithOutcome = Current(CompletedWith(MedicalClearance.Cleared), AsApprover with { CanViewClearance = true }).Closed!;
        Assert.Equal("cleared", completedWithOutcome.Reason!.Params!["outcome"]);

        var rejected = Current(Rejected());
        Assert.Null(rejected.Step);
        Assert.Equal(("ended", (DateTimeOffset?)Approved, "events.rejected"), (rejected.Closed!.Kind, rejected.Closed.At, rejected.Closed.Reason!.Key));
    }

    [Fact]
    public void KeyMilestones_HaveTheirNamesTargetsAndStatuses()
    {
        var rows = Milestones(At(MedicalRequestStage.Completed));

        Assert.Equal(StandardProcessDefinition.Steps.Select(s => s.Key), rows.Select(r => r.Key));
        Assert.Equal([Day(12, 8), Day(12, 9), Day(12, 8), Day(12, 9), Day(12, 10), Day(12, 11)], rows.Select(r => r.TargetDate));
        Assert.All(rows, r => Assert.Equal(ProcessMilestoneStatus.Completed, r.Status));
    }

    [Fact]
    public void ASectionThatFails_IsSentAsAnError_AndTheOthersAreNot()
    {
        var failed = ProcessTrackingBuilder.Section("keyMilestones", () => throw new InvalidOperationException("boom"));

        Assert.Equal(new ProcessTrackingSection("keyMilestones", null, Error: true), failed);
        Assert.Equal("{\"type\":\"keyMilestones\",\"error\":true}", JsonSerializer.Serialize(failed, Web));
    }

    [Fact]
    public void TheTab_SerializesAsTheContractSays()
    {
        var json = JsonSerializer.Serialize(Tab(At(MedicalRequestStage.Approved)), Web);

        Assert.StartsWith("{\"layout\":\"default\",\"sections\":[{\"type\":\"workflowProgress\",\"data\":{\"completed\":2,\"total\":6,\"percent\":33,", json, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"InProgress\"", json, StringComparison.Ordinal);
        Assert.Contains("\"status\":\"Overdue\"", json, StringComparison.Ordinal);
        Assert.Contains("\"remark\":{\"text\":\"The crew member attends the clinic for the examination and tests.\"}", json, StringComparison.Ordinal);
        Assert.DoesNotContain("crewMemberId", json, StringComparison.OrdinalIgnoreCase);
    }
}
