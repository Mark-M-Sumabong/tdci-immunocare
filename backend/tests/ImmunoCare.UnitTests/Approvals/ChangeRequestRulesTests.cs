using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using static ImmunoCare.Domain.Approvals.ChangeRequestStatus;

namespace ImmunoCare.UnitTests.Approvals;

public sealed class ChangeRequestRulesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(8));

    private static ChangeRequest NewDraft(ChangeRequestKind kind = ChangeRequestKind.Reschedule) =>
        ChangeRequest.Draft(1, 100, kind, 1, "{}", "crew-unavailable", "Crew is on leave", Guid.NewGuid());

    // The state machine: every allowed move, and nothing else.

    public static TheoryData<ChangeRequestStatus, ChangeRequestStatus> ApprovalMoves => new()
    {
        { Draft, PendingApproval }, { Draft, Withdrawn },
        { PendingApproval, Applied }, { PendingApproval, Rejected }, { PendingApproval, Withdrawn },
    };

    public static TheoryData<ChangeRequestStatus, ChangeRequestStatus> EscalationMoves => new()
    {
        { Draft, Open }, { Draft, Withdrawn },
        { Open, InReview }, { Open, Resolved }, { Open, Withdrawn }, { Open, Closed },
        { InReview, Open }, { InReview, Resolved }, { InReview, Withdrawn }, { InReview, Closed },
    };

    [Fact]
    public void ApprovalKinds_MoveOnlyAlongTheirPaths()
    {
        var allowed = ApprovalMoves.Select(row => ((ChangeRequestStatus)row[0], (ChangeRequestStatus)row[1])).ToHashSet();
        foreach (var kind in new[] { ChangeRequestKind.Edit, ChangeRequestKind.Reschedule, ChangeRequestKind.Cancellation, ChangeRequestKind.Reopen })
        {
            foreach (var from in Enum.GetValues<ChangeRequestStatus>())
            {
                foreach (var to in Enum.GetValues<ChangeRequestStatus>())
                {
                    Assert.Equal(allowed.Contains((from, to)), ChangeRequest.CanMove(kind, from, to));
                }
            }
        }
    }

    [Fact]
    public void Escalations_MoveOnlyAlongTheirPaths()
    {
        var allowed = EscalationMoves.Select(row => ((ChangeRequestStatus)row[0], (ChangeRequestStatus)row[1])).ToHashSet();
        foreach (var from in Enum.GetValues<ChangeRequestStatus>())
        {
            foreach (var to in Enum.GetValues<ChangeRequestStatus>())
            {
                Assert.Equal(allowed.Contains((from, to)), ChangeRequest.CanMove(ChangeRequestKind.Escalation, from, to));
            }
        }
    }

    [Fact]
    public void ADraft_IsSubmitted_ThenApplied_WithWhoAndWhen()
    {
        var changeRequest = NewDraft();
        changeRequest.CreatedBy = 10;
        var key = Guid.NewGuid();

        changeRequest.Submit(10, Now, key, approvalInstanceId: 5);

        Assert.Equal((PendingApproval, 10, Now, key, 5), (changeRequest.Status, changeRequest.SubmittedBy, changeRequest.SubmittedAt, changeRequest.SubmitIdempotencyKey, changeRequest.ApprovalInstanceId));
        Assert.True(changeRequest.IsOpen);

        changeRequest.Apply(20, Now.AddHours(2), "{\"before\":1}");

        Assert.Equal((Applied, 20, Now.AddHours(2), "{\"before\":1}"), (changeRequest.Status, changeRequest.FinishedBy, changeRequest.FinishedAt, changeRequest.Before));
        Assert.True(changeRequest.IsFinished);
        Assert.Equal(10, changeRequest.Requester);
    }

    [Fact]
    public void Rejected_AndWithdrawn_AreFinal()
    {
        var rejected = NewDraft();
        rejected.Submit(10, Now, null, 5);
        rejected.Reject(20, Now);
        var withdrawn = NewDraft();
        withdrawn.Submit(10, Now, null, 6);
        withdrawn.Withdraw(10, Now);

        foreach (var finished in new[] { rejected, withdrawn })
        {
            Assert.True(finished.IsFinished);
            Assert.Throws<InvalidOperationException>(() => finished.Apply(20, Now, null));
            Assert.Throws<InvalidOperationException>(() => finished.Withdraw(10, Now));
        }
    }

    [Fact]
    public void OnlyADraft_CanBeRevised_AndADraftCantBeApplied()
    {
        var changeRequest = NewDraft();

        changeRequest.Revise("{\"x\":1}", "other", "Changed");

        Assert.Equal(("{\"x\":1}", "other", "Changed"), (changeRequest.Payload, changeRequest.ReasonCode, changeRequest.ReasonText));
        Assert.Throws<InvalidOperationException>(() => changeRequest.Apply(20, Now, null));

        changeRequest.Submit(10, Now, null, 5);
        Assert.Throws<InvalidOperationException>(() => changeRequest.Revise("{}", null, null));
    }

    [Fact]
    public void AnEscalation_Opens_IsAcknowledged_MovesUp_AndIsResolved()
    {
        var escalation = NewDraft(ChangeRequestKind.Escalation);

        escalation.Submit(10, Now, null, escalationLevel: 2);
        Assert.Equal((Open, 2, (int?)null), (escalation.Status, escalation.EscalationLevel, escalation.ApprovalInstanceId));

        escalation.Acknowledge();
        Assert.Equal(InReview, escalation.Status);

        escalation.EscalateTo(3);
        Assert.Equal((Open, 3), (escalation.Status, escalation.EscalationLevel));
        Assert.Throws<InvalidOperationException>(() => escalation.EscalateTo(2));

        escalation.Resolve(30, Now);
        Assert.Equal(Resolved, escalation.Status);
        Assert.Throws<InvalidOperationException>(() => escalation.EscalateTo(4));
    }

    [Fact]
    public void AnOpenEscalation_IsClosedWhenTheRequestCloses()
    {
        var escalation = NewDraft(ChangeRequestKind.Escalation);
        escalation.Submit(10, Now, null, escalationLevel: 1);

        escalation.Close(1, Now);

        Assert.Equal(Closed, escalation.Status);
    }

    // What may be open at once (decision 3).

    [Theory]
    [InlineData(ChangeRequestKind.Edit, ChangeRequestKind.Reschedule)]
    [InlineData(ChangeRequestKind.Reschedule, ChangeRequestKind.Cancellation)]
    [InlineData(ChangeRequestKind.Cancellation, ChangeRequestKind.Edit)]
    [InlineData(ChangeRequestKind.Reschedule, ChangeRequestKind.Reschedule)]
    public void Edit_Reschedule_AndCancellation_ExcludeEachOther(ChangeRequestKind kind, ChangeRequestKind pending) =>
        Assert.Equal(ChangeRequestConflicts.ChangePending, ChangeRequestConflicts.Check(kind, [(pending, PendingApproval)]));

    [Theory]
    [InlineData(ChangeRequestKind.Edit)]
    [InlineData(ChangeRequestKind.Reschedule)]
    [InlineData(ChangeRequestKind.Cancellation)]
    public void AnEscalation_RunsAlongsideThem_InBothDirections(ChangeRequestKind other)
    {
        Assert.Null(ChangeRequestConflicts.Check(ChangeRequestKind.Escalation, [(other, PendingApproval)]));
        Assert.Null(ChangeRequestConflicts.Check(other, [(ChangeRequestKind.Escalation, Open)]));
        Assert.Null(ChangeRequestConflicts.Check(other, [(ChangeRequestKind.Escalation, InReview)]));
    }

    [Fact]
    public void OneOpenEscalation_AndOneReopen_AtATime()
    {
        Assert.Equal(ChangeRequestConflicts.EscalationOpen, ChangeRequestConflicts.Check(ChangeRequestKind.Escalation, [(ChangeRequestKind.Escalation, InReview)]));
        Assert.Equal(ChangeRequestConflicts.ChangePending, ChangeRequestConflicts.Check(ChangeRequestKind.Reopen, [(ChangeRequestKind.Reopen, PendingApproval)]));
    }

    [Fact]
    public void Drafts_AndFinishedOnes_NeverConflict()
    {
        Assert.Null(ChangeRequestConflicts.Check(ChangeRequestKind.Edit,
            [(ChangeRequestKind.Reschedule, Draft), (ChangeRequestKind.Cancellation, Rejected), (ChangeRequestKind.Edit, Applied), (ChangeRequestKind.Reschedule, Withdrawn)]));
        Assert.Null(ChangeRequestConflicts.Check(ChangeRequestKind.Escalation, [(ChangeRequestKind.Escalation, Resolved), (ChangeRequestKind.Escalation, Closed)]));
    }

    // The approvals queue (decision 4).

    [Fact]
    public void TheQueue_ListsOnlyActiveStepsTheUserFits_NeverTheirOwn_MostUrgentFirst()
    {
        var calendar = new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);
        ApprovalQueueFact Fact(int id, string role, int submitter, DateTimeOffset at, ChangeRequestStatus status = PendingApproval)
        {
            var changeRequest = NewDraft();
            changeRequest.Id = id;
            changeRequest.Submit(submitter, at, null, id);
            if (status == Withdrawn)
            {
                changeRequest.Withdraw(submitter, at);
            }

            var instance = ApprovalInstance.Start(1, 100, id, 1, [new ApprovalStepSpec(1, ApproverKind.Role, role, null, ApprovalStepMode.AnyOne, ApprovalStepKind.Approve, 8)], at);
            instance.Id = id;
            return new ApprovalQueueFact(instance, changeRequest, new ApprovalQueueSubject($"REQ-{id}", 7, "Juan Dela Cruz", "Ana Reyes", "Crew unavailable"));
        }

        var facts = new[]
        {
            Fact(1, "HR-MANAGER", submitter: 10, Now.AddDays(1)),
            Fact(2, "HR-MANAGER", submitter: 10, Now),
            Fact(3, "MANNING-MANAGER", submitter: 10, Now),
            Fact(4, "HR-MANAGER", submitter: 20, Now),
            Fact(5, "HR-MANAGER", submitter: 10, Now, Withdrawn),
        };

        var items = ApprovalQueue.Pending(new Approver(20, new HashSet<string> { "HR-MANAGER" }), facts, [], calendar, Now.AddHours(9));

        Assert.Equal([2, 1], items.Select(i => i.ChangeRequestId));
        Assert.True(items[0].Overdue); // due Monday 17:00, read at 18:00
        Assert.False(items[1].Overdue);
        Assert.Equal(("REQ-2", "crew-unavailable"), (items[0].RequestNumber, items[0].ReasonCode));
        Assert.Equal((ApprovalAsk.Approve, "Crew unavailable"), (items[0].Ask, items[0].ReasonName));
    }

    // Process Tracking sub-events (X-8).

    [Fact]
    public void SubEvents_ShowSubmittedChangeRequests_UnderTheirStep_WithoutDrafts()
    {
        var rows = ChangeRequestSubEvents.Rows(
        [
            new ChangeRequestFact(2, ChangeRequestKind.Escalation, InReview, "clinic-scheduled", Now.AddHours(1), null, "Ana Reyes", 2),
            new ChangeRequestFact(1, ChangeRequestKind.Reschedule, PendingApproval, "clinic-scheduled", Now, null, "Ana Reyes", null),
            new ChangeRequestFact(3, ChangeRequestKind.Edit, Draft, "approval", Now, null, "Ana Reyes", null),
            new ChangeRequestFact(4, ChangeRequestKind.Cancellation, Rejected, "approval", Now.AddHours(2), Now.AddHours(3), "Ana Reyes", null),
        ]);

        Assert.Equal(["change-request-1", "change-request-2", "change-request-4"], rows.Select(r => r.Key));
        Assert.All(rows, r => Assert.Equal("subEvent", r.Kind));
        Assert.Equal(("subEvents.reschedule", ProcessStepStatus.InProgress, "clinic-scheduled", "subEvents.status.in-process"),
            (rows[0].Name, rows[0].Status, rows[0].ParentKey, rows[0].Remark.Key));
        Assert.Equal("2", rows[1].Remark.Params!["level"]);
        Assert.Equal((ProcessStepStatus.Cancelled, Now.AddHours(3)), (rows[2].Status, rows[2].At));
    }
}
