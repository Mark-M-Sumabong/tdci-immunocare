using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The request detail page's rules (medical-request-detail.md, decisions 3 and 9, sections 3.2 and 4).</summary>
public sealed class RequestDetailRulesTests
{
    private static readonly DateTimeOffset Submitted = new(2026, 12, 7, 1, 30, 0, TimeSpan.Zero);

    private static readonly RequestViewerContext Creator = new(IsCreator: true, IsSubmitter: true, CanCreate: true, CanApprove: false, CanViewAuditTrail: false);
    private static readonly RequestViewerContext Approver = new(IsCreator: false, IsSubmitter: false, CanCreate: true, CanApprove: true, CanViewAuditTrail: true);
    private static readonly RequestViewerContext CreatorWhoApproves = new(IsCreator: true, IsSubmitter: true, CanCreate: true, CanApprove: true, CanViewAuditTrail: false);
    private static readonly RequestViewerContext CreatorWithoutCreate = new(IsCreator: true, IsSubmitter: true, CanCreate: false, CanApprove: false, CanViewAuditTrail: false);

    private static StatusChangeView Change(MedicalRequestStage from, MedicalRequestStage to, DateTimeOffset at, int? by = null) => new(from, to, at, by);

    // ---- Actions ----

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, "edit,cancel")]
    [InlineData(MedicalRequestStage.Approved, "")]
    [InlineData(MedicalRequestStage.Scheduled, "")]
    [InlineData(MedicalRequestStage.InProgress, "")]
    [InlineData(MedicalRequestStage.ForReview, "")]
    [InlineData(MedicalRequestStage.Completed, "")]
    [InlineData(MedicalRequestStage.Rejected, "")]
    [InlineData(MedicalRequestStage.Cancelled, "")]
    [InlineData(MedicalRequestStage.Draft, "")]
    public void TheCreator_MayAct_WhileTheRequestIsOpen(MedicalRequestStage stage, string expected) =>
        Assert.Equal(expected, Names(RequestActionPolicy.Allowed(stage, Creator)));

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, "approve,reject,cancel")]
    [InlineData(MedicalRequestStage.Approved, "")]
    [InlineData(MedicalRequestStage.Scheduled, "")]
    [InlineData(MedicalRequestStage.ForReview, "")]
    [InlineData(MedicalRequestStage.Completed, "")]
    [InlineData(MedicalRequestStage.Rejected, "")]
    [InlineData(MedicalRequestStage.Cancelled, "")]
    public void AnApprover_MayDecideOrCancelWhilePending_ButNeverEditsSomeoneElsesRequest(MedicalRequestStage stage, string expected) =>
        Assert.Equal(expected, Names(RequestActionPolicy.Allowed(stage, Approver)));

    /// <summary>Request actions, Part 2, decision 5: the edit permission counts from the approval to the check-in, whoever created it.</summary>
    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, false)]
    [InlineData(MedicalRequestStage.Approved, true)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    [InlineData(MedicalRequestStage.InProgress, false)]
    [InlineData(MedicalRequestStage.ForReview, false)]
    [InlineData(MedicalRequestStage.Completed, false)]
    [InlineData(MedicalRequestStage.Rejected, false)]
    [InlineData(MedicalRequestStage.Cancelled, false)]
    public void TheEditPermission_OffersEdit_OnceApproved_UntilTheCheckIn(MedicalRequestStage stage, bool offered)
    {
        var editor = Approver with { CanEdit = true };
        Assert.Equal(offered, RequestActionPolicy.Allowed(stage, editor).Contains(RequestAction.Edit));
        Assert.Equal(offered, RequestActionPolicy.CanEdit(stage, editor, RequestSchedulingFacts.None));
    }

    [Fact]
    public void Edit_IsNotOffered_WhileAnotherChangeWaits()
    {
        var waiting = RequestSchedulingFacts.None with { ChangePending = true };
        Assert.DoesNotContain(RequestAction.Edit, RequestActionPolicy.Allowed(MedicalRequestStage.PendingApproval, Creator, waiting));
        Assert.DoesNotContain(RequestAction.Edit, RequestActionPolicy.Allowed(MedicalRequestStage.Approved, Creator with { CanEdit = true }, waiting));
    }

    [Fact]
    public void TheSubmitter_NeverDecidesTheirOwnRequest_EvenAsAnApprover() =>
        Assert.Equal("edit,cancel", Names(RequestActionPolicy.Allowed(MedicalRequestStage.PendingApproval, CreatorWhoApproves)));

    [Fact]
    public void ACreatorWhoLostTheCreatePermission_MayDoNothing() =>
        Assert.Empty(RequestActionPolicy.Allowed(MedicalRequestStage.PendingApproval, CreatorWithoutCreate));

    [Fact]
    public void AViewerWhoIsNeitherCreatorNorApprover_MayDoNothing() =>
        Assert.Empty(RequestActionPolicy.Allowed(
            MedicalRequestStage.PendingApproval, new RequestViewerContext(false, false, true, false, true)));

    [Fact]
    public void Escalate_NeedsItsPermission_AnOpenRequest_AndNoOpenEscalation_ButNotAFreeChange()
    {
        var escalator = Creator with { CanEscalate = true };
        foreach (var stage in Enum.GetValues<MedicalRequestStage>())
        {
            Assert.DoesNotContain(RequestAction.Escalate, RequestActionPolicy.Allowed(stage, CreatorWhoApproves));
            Assert.Equal(RequestActionPolicy.IsOpen(stage), RequestActionPolicy.Allowed(stage, escalator).Contains(RequestAction.Escalate));
            Assert.DoesNotContain(RequestAction.Escalate, RequestActionPolicy.Allowed(stage, escalator, RequestSchedulingFacts.None with { EscalationOpen = true }));
        }

        // X-5: beside a reschedule that waits for approval.
        Assert.Contains(RequestAction.Escalate, RequestActionPolicy.Allowed(
            MedicalRequestStage.Scheduled, escalator, RequestSchedulingFacts.None with { ChangePending = true, ReschedulePending = true }));
    }

    [Fact]
    public void Cancel_IsOfferedExactlyWhereTheCommandAllowsIt()
    {
        foreach (var stage in Enum.GetValues<MedicalRequestStage>())
        {
            Assert.Equal(MedicalRequest.CanCancel(stage), RequestActionPolicy.Allowed(stage, Approver).Contains(RequestAction.Cancel));
        }

        // Once approved it is asked for, with its own permission and nothing else waiting (Part 2, decision 13).
        var requester = CreatorWithoutCreate with { CanCancel = true };
        foreach (var stage in Enum.GetValues<MedicalRequestStage>())
        {
            Assert.Equal(MedicalRequest.CanCancelWithApproval(stage), RequestActionPolicy.Allowed(stage, requester).Contains(RequestAction.Cancel));
            Assert.DoesNotContain(RequestAction.Cancel, RequestActionPolicy.Allowed(stage, requester, RequestSchedulingFacts.None with { ChangePending = true }));
        }
    }

    private static string Names(IEnumerable<RequestAction> actions) => string.Join(',', actions.Select(a => a.ToString().ToLowerInvariant()));

    // ---- Tabs ----

    [Fact]
    public void EveryTabButAuditTrailCostAndNotes_IsVisibleToEveryone()
    {
        Assert.Equal(
            [RequestDetailTabs.Overview, RequestDetailTabs.RequestDetails, RequestDetailTabs.Documents, RequestDetailTabs.ProcessTracking, RequestDetailTabs.Sla],
            RequestDetailTabs.Visible(Creator));
        Assert.Equal(RequestDetailTabs.All.Where(tab => tab is not RequestDetailTabs.CostCoverage and not RequestDetailTabs.Notes), RequestDetailTabs.Visible(Approver));
    }

    [Fact]
    public void TheNotesTab_NeedsViewCommunication_AndChangesNoOtherTab()
    {
        Assert.Equal(
            RequestDetailTabs.Visible(Creator).Append(RequestDetailTabs.Notes).Order(),
            RequestDetailTabs.Visible(Creator with { CanViewCommunication = true }).Order());
        Assert.Equal(
            RequestDetailTabs.Visible(Approver).Append(RequestDetailTabs.Notes).Order(),
            RequestDetailTabs.Visible(Approver with { CanViewCommunication = true }).Order());
    }

    [Fact]
    public void TheCostTab_NeedsViewCost_AndChangesNoOtherTab()
    {
        Assert.Equal(RequestDetailTabs.All, RequestDetailTabs.Visible(Approver with { CanViewCost = true, CanViewCommunication = true }));
        Assert.Equal(
            RequestDetailTabs.Visible(Creator).Append(RequestDetailTabs.CostCoverage).Order(),
            RequestDetailTabs.Visible(Creator with { CanViewCost = true }).Order());
    }

    // ---- Next action ----

    [Fact]
    public void PendingApproval_IsTheApproversTurn_ButNeverTheSubmitters()
    {
        string[] roles = ["Medical Officer"];

        var forApprover = NextActionResolver.Resolve(MedicalRequestStage.PendingApproval, Approver, roles, null, null);
        var forSubmitter = NextActionResolver.Resolve(MedicalRequestStage.PendingApproval, CreatorWhoApproves, roles, null, null);

        Assert.Equal(NextActionResolver.ApprovalRequired, forApprover.Key);
        Assert.Equal(roles, forApprover.Params.ApproverRoles);
        Assert.True(forApprover.YourTurn);
        Assert.False(forSubmitter.YourTurn);
    }

    [Fact]
    public void AScheduledRequest_NamesTheAppointment()
    {
        var next = NextActionResolver.Resolve(MedicalRequestStage.Scheduled, Creator, [], new DateOnly(2027, 2, 19), "HealthFirst Medical Center");

        Assert.Equal(NextActionResolver.ExaminationScheduled, next.Key);
        Assert.Equal(new DateOnly(2027, 2, 19), next.Params.AppointmentDate);
        Assert.Equal("HealthFirst Medical Center", next.Params.ClinicName);
        Assert.False(next.YourTurn);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Approved, NextActionResolver.AwaitingClinicScheduling)]
    [InlineData(MedicalRequestStage.InProgress, NextActionResolver.AwaitingResults)]
    [InlineData(MedicalRequestStage.ForReview, NextActionResolver.ClearanceReview)]
    [InlineData(MedicalRequestStage.Completed, NextActionResolver.None)]
    [InlineData(MedicalRequestStage.Rejected, NextActionResolver.RequestRejected)]
    [InlineData(MedicalRequestStage.Cancelled, NextActionResolver.RequestCancelled)]
    public void EachStatus_HasItsNextAction(MedicalRequestStage stage, string key) =>
        Assert.Equal(key, NextActionResolver.Resolve(stage, Creator, [], null, null).Key);

    [Fact]
    public void AnApprovedRequest_WaitsForTheClinic_AtTheRequestedClinicAndDate()
    {
        var next = NextActionResolver.Resolve(MedicalRequestStage.Approved, Approver, ["Medical Officer"], new DateOnly(2026, 12, 15), "WellCare Medical Clinic");

        Assert.Equal(
            new NextActionView(
                NextActionResolver.AwaitingClinicScheduling,
                new NextActionParams(AppointmentDate: new DateOnly(2026, 12, 15), ClinicName: "WellCare Medical Clinic"),
                false),
            next);
    }

    [Fact]
    public void ClearanceReview_IsAnyApproversTurn() =>
        Assert.True(NextActionResolver.Resolve(MedicalRequestStage.ForReview, CreatorWhoApproves, [], null, null).YourTurn);

    // ---- Workflow milestones ----

    [Fact]
    public void APendingRequest_HasCreatedCompleted_AndApprovalCurrent()
    {
        var milestones = RequestWorkflow.Build(MedicalRequestStage.PendingApproval, Submitted,
            [Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, by: 7)], new DateOnly(2027, 2, 19));

        Assert.Equal(
            [MilestoneState.Completed, MilestoneState.Current, MilestoneState.Upcoming, MilestoneState.Upcoming, MilestoneState.Upcoming, MilestoneState.Upcoming],
            milestones.Select(m => m.State));
        Assert.Equal(Submitted, milestones[0].ActualAt);
        Assert.Equal(7, milestones[0].ActorUserId);
    }

    [Fact]
    public void OnlyTheExamination_ExpectsTheAppointmentDate_UntilItStarts()
    {
        var appointment = new DateOnly(2027, 2, 19);

        var scheduled = RequestWorkflow.Build(MedicalRequestStage.Scheduled, Submitted, [], appointment);
        var examined = RequestWorkflow.Build(MedicalRequestStage.InProgress, Submitted, [], appointment);

        Assert.Equal(
            [null, null, null, appointment, null, null],
            scheduled.Select(m => m.ExpectedOn));
        Assert.Null(scheduled[2].ActualAt); // reached without history: completed, no time
        Assert.All(examined, m => Assert.Null(m.ExpectedOn));
    }

    [Fact]
    public void ARejectedRequest_KeepsWhatItReached_AndStopsAtApproval()
    {
        var rejected = Submitted.AddDays(1);
        var milestones = RequestWorkflow.Build(MedicalRequestStage.Rejected, Submitted,
        [
            Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted),
            Change(MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected, rejected),
        ], new DateOnly(2027, 2, 19));

        Assert.Equal(
            [MilestoneState.Completed, MilestoneState.Stopped, MilestoneState.Upcoming, MilestoneState.Upcoming, MilestoneState.Upcoming, MilestoneState.Upcoming],
            milestones.Select(m => m.State));
        Assert.All(milestones, m => Assert.Null(m.ExpectedOn));
    }

    [Fact]
    public void ACancelledScheduledRequest_StopsAtTheExamination()
    {
        var milestones = RequestWorkflow.Build(MedicalRequestStage.Cancelled, Submitted,
        [
            Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted),
            Change(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Submitted.AddHours(1), by: 3),
            Change(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, Submitted.AddHours(2)),
            Change(MedicalRequestStage.Scheduled, MedicalRequestStage.Cancelled, Submitted.AddHours(3)),
        ]);

        Assert.Equal(MilestoneState.Completed, milestones[2].State);
        Assert.Equal(MilestoneState.Stopped, milestones[3].State);
        Assert.Equal(Submitted.AddHours(1), milestones[1].ActualAt);
        Assert.Equal(3, milestones[1].ActorUserId);
    }

    [Fact]
    public void ACompletedRequest_HasEveryMilestoneCompleted() =>
        Assert.All(RequestWorkflow.Build(MedicalRequestStage.Completed, Submitted, []), m => Assert.Equal(MilestoneState.Completed, m.State));

    [Theory]
    [InlineData(MedicalRequestStage.Draft, -1)]
    [InlineData(MedicalRequestStage.PendingApproval, 0)]
    [InlineData(MedicalRequestStage.Completed, 5)]
    [InlineData(MedicalRequestStage.Rejected, -1)]
    [InlineData(MedicalRequestStage.Cancelled, -1)]
    public void EachStage_HasItsRank(MedicalRequestStage stage, int rank) => Assert.Equal(rank, RequestMilestones.Rank(stage));

    // ---- Initiation summary ----

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, "pending-approval")]
    [InlineData(MedicalRequestStage.Approved, "approved")]
    [InlineData(MedicalRequestStage.Scheduled, "scheduled")]
    [InlineData(MedicalRequestStage.InProgress, "in-examination")]
    [InlineData(MedicalRequestStage.ForReview, "results-review")]
    [InlineData(MedicalRequestStage.Completed, "completed")]
    [InlineData(MedicalRequestStage.Rejected, "rejected")]
    [InlineData(MedicalRequestStage.Cancelled, "cancelled")]
    public void TheCallout_FollowsTheStatus(MedicalRequestStage stage, string key)
    {
        var callout = InitiationSummary.Callout(stage, "PEME", ["Medical Officer"]);

        Assert.Equal(key, callout.Key);
        Assert.Equal("PEME", callout.Params.Purpose);
        Assert.Equal(["Medical Officer"], callout.Params.ApproverRoles);
    }

    [Fact]
    public void TheChecklist_ComesFromTheSubmissionSnapshot()
    {
        var snapshot = SubmissionReadinessSnapshot.From(new ReadinessResult(true,
        [
            ReadinessRuleResult.Pass(ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails),
            ReadinessRuleResult.Pass(ReadinessRuleKeys.ServiceCoverage, ReadinessSteps.ServiceCoverage),
            ReadinessRuleResult.Pass(ReadinessRuleKeys.RequiredDocuments, ReadinessSteps.ReviewAttach),
        ]), Submitted);

        var checklist = InitiationSummary.Checklist(snapshot, MedicalRequestStage.PendingApproval,
            [Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted)]);

        Assert.Equal(
            [
                new ChecklistItem(InitiationSummary.InformationCaptured, true),
                new ChecklistItem(InitiationSummary.PriorityAndTargetSet, true),
                new ChecklistItem(InitiationSummary.DocumentsListed, true),
                new ChecklistItem(InitiationSummary.SubmittedToApproval, true),
            ],
            checklist);
    }

    [Fact]
    public void WithoutASnapshot_OnlyTheSubmissionIsChecked()
    {
        var checklist = InitiationSummary.Checklist(null, MedicalRequestStage.Scheduled, []);

        Assert.Equal([false, false, false, true], checklist.Select(c => c.Done));
    }

    [Fact]
    public void ACancelledRequest_WasStillSubmitted_IfItsHistorySaysSo()
    {
        var submitted = InitiationSummary.Checklist(null, MedicalRequestStage.Cancelled,
            [Change(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted)]);
        var neverSubmitted = InitiationSummary.Checklist(null, MedicalRequestStage.Cancelled,
            [Change(MedicalRequestStage.Draft, MedicalRequestStage.Cancelled, Submitted)]);

        Assert.True(submitted[3].Done);
        Assert.False(neverSubmitted[3].Done);
    }
}
