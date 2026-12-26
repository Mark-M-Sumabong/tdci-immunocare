using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.Tracking;

/// <summary>Progress, issues, tiles and presets (medical-request-tracking.md, decisions 4 and 5).</summary>
public sealed class TrackingRulesTests
{
    // ---- Progress ----

    private static readonly MedicalRequestStage[] Path =
    [
        MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, MedicalRequestStage.Scheduled,
        MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, MedicalRequestStage.Completed,
    ];

    /// <summary>The status history of the way to <paramref name="stage"/>, a day per step.</summary>
    private static List<StatusChangeView> WayTo(MedicalRequestStage stage) =>
        Path.Take(Array.IndexOf(Path, stage) + 1)
            .Select((to, i) => new StatusChangeView(i == 0 ? MedicalRequestStage.Draft : Path[i - 1], to, Submitted.AddDays(i)))
            .ToList();

    private static readonly IReadOnlyList<ProcessStep> Vaccination =
        [.. StandardProcessDefinition.Steps.Select(s => s with { Name = $"Vaccination: {s.Name}", ResponsibleRole = "Clinic nurse", TargetWorkingDays = 2m })];

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, 1, 17, RequestMilestones.Approved)]
    [InlineData(MedicalRequestStage.Approved, 2, 33, RequestMilestones.ClinicScheduled)]
    [InlineData(MedicalRequestStage.Scheduled, 3, 50, RequestMilestones.MedicalExamination)]
    [InlineData(MedicalRequestStage.InProgress, 4, 67, RequestMilestones.ResultsClearance)]
    [InlineData(MedicalRequestStage.ForReview, 5, 83, RequestMilestones.FitToWork)]
    [InlineData(MedicalRequestStage.Completed, 6, 100, null)]
    public void Progress_IsCompletedOverTotal_ForPemeAndVaccinationAlike(MedicalRequestStage stage, int completed, int percent, string? current)
    {
        var peme = RequestStepProgress.Of(stage, Submitted, WayTo(stage), steps: null);
        var vaccination = RequestStepProgress.Of(stage, Submitted, WayTo(stage), Vaccination);

        Assert.Equal((completed, 6, percent, current), (peme.Completed, peme.Total, peme.Percent, peme.Current?.Key));
        Assert.Equal((completed, 6, percent, current), (vaccination.Completed, vaccination.Total, vaccination.Percent, vaccination.Current?.Key));
        if (current is not null)
        {
            Assert.Equal("Clinic nurse", vaccination.Current!.ResponsibleRole);
            Assert.StartsWith("Vaccination: ", vaccination.Current.Name);
            Assert.NotEqual(peme.Current!.ResponsibleRole, vaccination.Current.ResponsibleRole);
        }
    }

    [Fact]
    public void Progress_CountsTheSnapshotsOwnSteps()
    {
        // The rules don't assume six: a shorter definition divides by its own number of steps.
        IReadOnlyList<ProcessStep> four = [.. Vaccination.Where(s => s.Key is not (RequestMilestones.ResultsClearance or RequestMilestones.MedicalExamination))];

        var progress = RequestStepProgress.Of(MedicalRequestStage.Scheduled, Submitted, WayTo(MedicalRequestStage.Scheduled), four);

        Assert.Equal((3, 4, 75), (progress.Completed, progress.Total, progress.Percent));
        Assert.Equal(0, RequestStepProgress.PercentOf(0, 0));
    }

    [Fact]
    public void ACancelledRequest_KeepsItsProgress_AndHasNoCurrentStep()
    {
        List<StatusChangeView> history = [.. WayTo(MedicalRequestStage.Scheduled), new(MedicalRequestStage.Scheduled, MedicalRequestStage.Cancelled, Submitted.AddDays(5))];

        var progress = RequestStepProgress.Of(MedicalRequestStage.Cancelled, Submitted, history, null);

        Assert.Equal((3, 50), (progress.Completed, progress.Percent));
        Assert.Null(progress.Current);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.Completed)]
    public void TheListsProgress_IsProcessTrackings(MedicalRequestStage stage)
    {
        var data = Data(stage, [.. WayTo(stage).Skip(1)]);
        var tab = ProcessTrackingBuilder.Build(new ProcessTrackingFacts(
            new OverviewFacts(data, AsApprover, Calendar, Now, [], Names, ApproverRoles, []), Submitted, Vaccination, new Dictionary<int, IReadOnlyList<string>>()));
        var section = (WorkflowProgressSection)tab.Sections.Single(s => s.Type == ProcessTrackingSectionTypes.WorkflowProgress).Data!;

        var progress = RequestStepProgress.Of(stage, data.RequestedAt, data.History, Vaccination);

        Assert.Equal((section.Completed, section.Total, section.Percent), (progress.Completed, progress.Total, progress.Percent));
    }

    // ---- Process Tracking's rows ----

    [Fact]
    public void AssignmentsAndReminders_AreSubEventsUnderTheStepThatWasActive()
    {
        var data = Data(MedicalRequestStage.Scheduled, [.. WayTo(MedicalRequestStage.Scheduled).Skip(1)]);
        var facts = new ProcessTrackingFacts(
            new OverviewFacts(data, AsApprover, Calendar, Now, [], Names, ApproverRoles, []), Submitted, null, new Dictionary<int, IReadOnlyList<string>>())
        {
            Activities =
            [
                new(TrackingActivityKind.ReminderQueued, 4, Submitted.AddDays(3), "Ana Reyes"),
                new(TrackingActivityKind.Assigned, 4, Submitted.AddHours(1), "Ana Reyes", "Ben Cruz"),
            ],
        };

        var rows = ((ProcessTrackingDetailsSection)ProcessTrackingBuilder.Build(facts).Sections
            .Single(s => s.Type == ProcessTrackingSectionTypes.ProcessTrackingDetails).Data!).Rows.Where(r => r.Kind == "subEvent").ToList();

        Assert.Equal(["assigned-4", "crew-reminder-4"], rows.Select(r => r.Key));
        Assert.Equal([RequestMilestones.Approved, RequestMilestones.MedicalExamination], rows.Select(r => r.ParentKey));
        Assert.Equal(["subEvents.activity.assigned", "subEvents.activity.queued"], rows.Select(r => r.Remark.Key));
        Assert.Equal("Ben Cruz", rows[0].Remark.Params!["name"]);
    }

    // ---- With Issues ----

    // Wednesday 9 December 2026, noon in Manila (Now). Submitted Monday 09:30.
    private static RequestIssueFacts Healthy(MedicalRequestStage stage = MedicalRequestStage.Approved) => new(
        new SlaFacts(stage, stage == MedicalRequestStage.PendingApproval ? null : Now.AddHours(-3), Now.AddHours(-4), null, 5),
        new DateOnly(2026, 12, 15), "Asia/Manila", EscalationOpen: false, Steps: null, [Passport], [Upload(1)]);

    private static readonly RequirementData Passport = new(
        1, 31, "Passport", DocumentSensitivity.Standard, RequirementLevel.Required, null, RequirementApplicability.Applies, null, null, null, null, 1, 1);

    private static ReviewDocumentData Upload(int id, DocumentVerificationStatus? status = DocumentVerificationStatus.Verified, int? replaces = null) => new(
        id, "passport.pdf", 31, "Passport", "application/pdf", 1, DocumentStage.RequestCreation, DocumentSensitivity.Standard, Requester, Submitted,
        status, null, null, null, null, null, replaces, false, 1);

    private static IReadOnlyList<string> Issues(RequestIssueFacts facts) => RequestIssueRules.Evaluate(facts, Calendar, Now);

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Approved)]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.InProgress)]
    public void AHealthyRequest_HasNoIssue(MedicalRequestStage stage) => Assert.Empty(Issues(Healthy(stage)));

    [Fact]
    public void TheSla_GivesBreachedOrAtRisk()
    {
        var breached = Healthy() with { Sla = Healthy().Sla with { ApprovedAt = new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(8)), TargetWorkingDays = 3 } };
        var atRisk = Healthy() with { Sla = Healthy().Sla with { ApprovedAt = Submitted, TargetWorkingDays = 2 } };

        Assert.Equal([RequestIssueCodes.SlaBreached], Issues(breached));
        Assert.Equal([RequestIssueCodes.SlaAtRisk], Issues(atRisk));
    }

    [Fact]
    public void AnOpenEscalation_IsAnIssue() =>
        Assert.Equal([RequestIssueCodes.EscalationOpen], Issues(Healthy() with { EscalationOpen = true }));

    [Fact]
    public void ARejectedDocument_IsAnIssue_UntilItIsReplaced()
    {
        var rejected = Healthy() with { Documents = [Upload(1, DocumentVerificationStatus.Rejected)] };
        var replaced = rejected with { Documents = [Upload(1, DocumentVerificationStatus.Rejected), Upload(2, DocumentVerificationStatus.PendingReview, replaces: 1)] };

        Assert.Equal([RequestIssueCodes.DocumentRejected], Issues(rejected));
        Assert.Empty(Issues(replaced));
    }

    [Fact]
    public void AMissingDocument_IsAnIssue_OnlyWhenItIsNeeded()
    {
        var missing = Healthy() with { Documents = [] };

        Assert.Equal([RequestIssueCodes.DocumentMissing], Issues(missing));
        Assert.Empty(Issues(missing with { Requirements = [Passport with { Level = RequirementLevel.Optional }] }));
        Assert.Empty(Issues(missing with { Requirements = [Passport with { Level = RequirementLevel.Conditional, Evaluation = RequirementApplicability.Unknown }] }));
        Assert.Equal(
            [RequestIssueCodes.DocumentMissing],
            Issues(missing with { Requirements = [Passport with { Level = RequirementLevel.Conditional, Evaluation = RequirementApplicability.Applies }] }));
        // A document that isn't reviewed (an older request's) still counts.
        Assert.Empty(Issues(missing with { Documents = [Upload(1, status: null)] }));
    }

    [Fact]
    public void WaitingLongerThanTheApprovalStepsTarget_IsAnIssue()
    {
        var waiting = Healthy(MedicalRequestStage.PendingApproval) with { Sla = Healthy(MedicalRequestStage.PendingApproval).Sla with { RequestedAt = Submitted } };

        // Two days and a few hours: over the standard target of 1 day, under Vaccination's own 2.5.
        Assert.Equal([RequestIssueCodes.ApprovalOverdue], Issues(waiting));
        Assert.Empty(Issues(waiting with { Steps = [.. Vaccination.Select(s => s with { TargetWorkingDays = 2.5m })] }));
        Assert.Empty(Issues(waiting with { Sla = waiting.Sla with { Stage = MedicalRequestStage.Approved, ApprovedAt = Now.AddHours(-1) } }));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Approved, 8, true)]
    [InlineData(MedicalRequestStage.Scheduled, 8, true)]
    [InlineData(MedicalRequestStage.Scheduled, 9, false)]
    [InlineData(MedicalRequestStage.InProgress, 8, false)]
    [InlineData(MedicalRequestStage.PendingApproval, 8, false)]
    public void APassedAppointmentWithoutACheckIn_IsAnIssue(MedicalRequestStage stage, int day, bool expected) =>
        Assert.Equal(expected ? [RequestIssueCodes.AppointmentPassed] : [], Issues(Healthy(stage) with { AppointmentDate = new DateOnly(2026, 12, day) }));

    [Fact]
    public void TheAppointmentDay_EndsOnTheClinicsClock()
    {
        // Noon on the 9th in Manila is still the 8th in Honolulu.
        var honolulu = Healthy(MedicalRequestStage.Scheduled) with { AppointmentDate = new DateOnly(2026, 12, 8), AppointmentTimeZoneId = "Pacific/Honolulu" };

        Assert.Empty(Issues(honolulu));
        Assert.Equal([RequestIssueCodes.AppointmentPassed], Issues(honolulu with { AppointmentTimeZoneId = null }));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    [InlineData(MedicalRequestStage.Draft)]
    public void AClosedRequest_NeverHasIssues(MedicalRequestStage stage) =>
        Assert.Empty(Issues(Healthy() with { Sla = Healthy().Sla with { Stage = stage }, EscalationOpen = true, Documents = [] }));

    [Fact]
    public void SeveralIssues_AreAllListed_InAFixedOrder() =>
        Assert.Equal(
            [RequestIssueCodes.EscalationOpen, RequestIssueCodes.DocumentMissing, RequestIssueCodes.AppointmentPassed],
            Issues(Healthy() with { EscalationOpen = true, Documents = [], AppointmentDate = new DateOnly(2026, 12, 1) }));

    // ---- Tiles ----

    private static readonly DateOnly Today = new(2026, 12, 9);

    [Fact]
    public void TheTiles_AddUpToTheTotal()
    {
        // One request in PendingApproval, two in Approved, and so on; drafts are never counted.
        var stages = new Dictionary<MedicalRequestStage, int>
        {
            [MedicalRequestStage.Draft] = 50, [MedicalRequestStage.PendingApproval] = 1, [MedicalRequestStage.Approved] = 2, [MedicalRequestStage.Scheduled] = 4,
            [MedicalRequestStage.InProgress] = 8, [MedicalRequestStage.ForReview] = 16, [MedicalRequestStage.Completed] = 32,
            [MedicalRequestStage.Rejected] = 3, [MedicalRequestStage.Cancelled] = 6,
        };

        var tiles = RequestDashboardBuilder.Build(new DashboardRange(Today, Today), stages, previousTotal: 64, withIssues: 5, [4m, 5.25m, 4.6m], Now);

        Assert.Equal((4, 27, 32, 9), (tiles.Scheduled, tiles.InProgress, tiles.Completed, tiles.Closed));
        Assert.Equal(new DashboardTotalView(72, 64, 12.5m), tiles.Total);
        Assert.Equal(new DashboardTurnaroundView(4.6m, 3), tiles.Turnaround);
        Assert.Equal(5, tiles.WithIssues);
    }

    [Fact]
    public void WithoutAnythingToCompare_TheChangeAndTheAverageAreUnknown_NotZero()
    {
        var tiles = RequestDashboardBuilder.Build(new DashboardRange(Today, Today), new Dictionary<MedicalRequestStage, int>(), 0, 0, [], Now);

        Assert.Equal(new DashboardTotalView(0, 0, null), tiles.Total);
        Assert.Equal(new DashboardTurnaroundView(null, 0), tiles.Turnaround);
        Assert.Equal(-100m, RequestDashboardBuilder.Change(0, 8));
    }

    [Fact]
    public void TheDefaultRange_IsTheLast30Days_AndItsPreviousTheOneJustBefore()
    {
        var range = DashboardRange.Create(null, null, Today, new FieldErrors())!;

        Assert.Equal(new DashboardRange(new DateOnly(2026, 11, 10), Today), range);
        Assert.Equal(30, range.Days);
        Assert.Equal(new DashboardRange(new DateOnly(2026, 10, 11), new DateOnly(2026, 11, 9)), range.Previous);
        Assert.Equal(range.Days, range.Previous.Days);
    }

    [Fact]
    public void AnInvalidRange_IsRefused()
    {
        foreach (var (from, to) in new (DateOnly?, DateOnly?)[] { (Today, Today.AddDays(-1)), (Today.AddYears(-3), Today), (DateOnly.MinValue, null), (null, DateOnly.MinValue) })
        {
            var errors = new FieldErrors();
            Assert.Null(DashboardRange.Create(from, to, Today, errors));
            Assert.False(errors.IsEmpty);
        }
    }

    // ---- Presets ----

    [Fact]
    public void ThePresets_HaveTheirDefinitions()
    {
        var byKey = QuickTrackPresets.All.ToDictionary(p => p.Key);

        Assert.Equal(["my-recent", "in-progress", "pending-results", "for-clearance", "ready-for-deployment"], QuickTrackPresets.All.Select(p => p.Key));
        Assert.Equal(RequestScope.My, byKey["my-recent"].Scope);
        Assert.Equal(new DateOnly(2026, 12, 3), byKey["my-recent"].SubmittedFrom(Today));
        Assert.Equal(RequestStatusGroups.InProgress, byKey["in-progress"].Stages);
        Assert.Equal([MedicalRequestStage.InProgress], byKey["pending-results"].Stages);
        Assert.Equal([MedicalRequestStage.ForReview], byKey["for-clearance"].Stages);
        Assert.Equal([MedicalRequestStage.Completed], byKey["ready-for-deployment"].Stages);
        Assert.All(QuickTrackPresets.All.Skip(1), p => Assert.Null(p.SubmittedFrom(Today)));
    }

    [Fact]
    public void ReadyForDeployment_IsHiddenWithoutTheOutcome_LikeAnUnknownPreset()
    {
        Assert.DoesNotContain(QuickTrackPresets.Visible(canSeeOutcome: false), p => p.ReadyForDeployment);
        Assert.Null(QuickTrackPresets.Find(QuickTrackPresets.ReadyForDeployment, canSeeOutcome: false));
        Assert.Null(QuickTrackPresets.Find("something-else", canSeeOutcome: true));
        Assert.NotNull(QuickTrackPresets.Find(QuickTrackPresets.ReadyForDeployment, canSeeOutcome: true));
    }

    private static RecordedOutcome Outcome(
        MedicalClearance clearance = MedicalClearance.Cleared, int id = 1, int recordedDaysAgo = 5, DateOnly? validUntil = null, MedicalRequestStage stage = MedicalRequestStage.Completed) =>
        new(id, stage, clearance, validUntil, Now.AddDays(-recordedDaysAgo));

    [Fact]
    public void ReadyForDeployment_NeedsACompletedClearedAndValidRequest()
    {
        Assert.True(Ready(Outcome()));
        Assert.True(Ready(Outcome(validUntil: Today)));
        Assert.False(Ready(Outcome(validUntil: Today.AddDays(-1))));
        Assert.False(Ready(Outcome(stage: MedicalRequestStage.ForReview)));
        Assert.False(Ready(Outcome(MedicalClearance.ConditionallyCleared)));
        Assert.False(Ready(Outcome(MedicalClearance.NotCleared)));
        Assert.False(Ready(Outcome(MedicalClearance.Pending)));
    }

    [Fact]
    public void ReadyForDeployment_EndsWithANewerOutcomeOtherThanCleared()
    {
        Assert.False(Ready(Outcome(), Outcome(MedicalClearance.NotCleared, id: 2, recordedDaysAgo: 1, stage: MedicalRequestStage.ForReview)));
        Assert.False(Ready(Outcome(), Outcome(MedicalClearance.Pending, id: 2, recordedDaysAgo: 1, stage: MedicalRequestStage.ForReview)));
        Assert.True(Ready(Outcome(), Outcome(MedicalClearance.NotCleared, id: 2, recordedDaysAgo: 9)));
        Assert.True(Ready(Outcome(), Outcome(id: 2, recordedDaysAgo: 1)));
    }

    private static bool Ready(RecordedOutcome outcome, params RecordedOutcome[] others) =>
        QuickTrackPresets.IsReadyForDeployment(outcome, [outcome, .. others], Today);
}
