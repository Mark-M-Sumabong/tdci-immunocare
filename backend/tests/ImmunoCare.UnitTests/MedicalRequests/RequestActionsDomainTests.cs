using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Cancel and Edit in the Domain (medical-request-actions.md, C1–C4 and E1–E5): their transitions and guarantees.</summary>
public sealed class RequestActionsDomainTests
{
    private const int Creator = 12;
    private const int Approver = 19;
    private static readonly DateTimeOffset At = new(2026, 12, 9, 2, 15, 0, TimeSpan.Zero);
    private static readonly Guid Key = Guid.Parse("5b2e8f1c-3d4a-4b6c-9e7f-0a1b2c3d4e5f");
    private static readonly DateOnly Today = MedicalRequestDraftTests.Today;

    /// <summary>Created and submitted by <see cref="Creator"/>: Urgent, target today + 10, unit 2, deployment 31, no remarks.</summary>
    private static MedicalRequest Pending()
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), Today);
        request.Id = 1924;
        request.ClientId = 3;
        request.CreatedBy = Creator;
        request.Submit(new SubmissionDetails("IMC-REQ-2026-000001", At.AddDays(-2), Creator, true, Guid.NewGuid(), "{\"ready\":true}"));
        return request;
    }

    private static MedicalRequest Approved()
    {
        var request = Pending();
        request.Approve(Approver, At.AddDays(-1), null, Guid.NewGuid());
        return request;
    }

    private static RequestCancellation Cancellation(string code = "duplicate-request", string? note = null, Guid? key = null, int by = Creator) =>
        new(by, At, code, note, key ?? Key);

    // ---- Cancel ----

    [Fact]
    public void Cancel_MovesToCancelled_WithWhoWhenAndWhy_AndTheNoteAndKeyInTheHistory()
    {
        var request = Pending();

        request.Cancel(Cancellation(note: "  Raised twice.  "));

        Assert.Equal(MedicalRequestStage.Cancelled, request.Stage);
        Assert.Equal((At, Creator, "duplicate-request"), (request.CancelledAt!.Value, request.CancelledBy!.Value, request.CancelReasonCode));
        var entry = request.StatusHistory.Last();
        Assert.Equal(
            (MedicalRequestStage.PendingApproval, MedicalRequestStage.Cancelled, At, Creator, "Raised twice.", Key),
            (entry.FromStatus!.Value, entry.ToStatus, entry.ChangedAt, entry.ChangedBy!.Value, entry.Note, entry.IdempotencyKey!.Value));
        Assert.False(MedicalRequest.HoldsSlot(request.Stage));
        Assert.True(MedicalRequest.IsClosed(request.Stage));
    }

    [Fact]
    public void AnApprovedRequest_IsCancelled_OnlyWithAnApproval()
    {
        var request = Approved();

        Assert.Throws<InvalidOperationException>(() => request.Cancel(Cancellation(by: Approver)));
        request.Cancel(Cancellation(by: Approver) with { Approved = true });

        Assert.Equal((MedicalRequestStage.Cancelled, Approver), (request.Stage, request.CancelledBy!.Value));
        Assert.Equal(MedicalRequestStage.Approved, request.StatusHistory.Last().FromStatus);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, true)]
    [InlineData(MedicalRequestStage.Approved, false)]
    [InlineData(MedicalRequestStage.Scheduled, false)]
    [InlineData(MedicalRequestStage.Draft, false)]
    [InlineData(MedicalRequestStage.InProgress, false)]
    [InlineData(MedicalRequestStage.ForReview, false)]
    [InlineData(MedicalRequestStage.Completed, false)]
    [InlineData(MedicalRequestStage.Rejected, false)]
    [InlineData(MedicalRequestStage.Cancelled, false)]
    public void OnlyARequestWaitingForApproval_IsCancelledAtOnce(MedicalRequestStage stage, bool cancellable)
    {
        Assert.Equal(cancellable, MedicalRequest.CanCancel(stage));
        // Every stage it allows is one the transitions allow.
        Assert.True(!cancellable || MedicalRequest.CanTransition(stage, MedicalRequestStage.Cancelled));
    }

    [Fact]
    public void ADraft_ARejectedOrACancelledRequest_IsntCancelled()
    {
        var draft = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), Today);
        var rejected = Pending();
        rejected.Reject(Approver, At, "Wrong purpose.", Guid.NewGuid());
        var cancelled = Pending();
        cancelled.Cancel(Cancellation());

        Assert.Throws<InvalidOperationException>(() => draft.Cancel(Cancellation()));
        Assert.Throws<InvalidOperationException>(() => rejected.Cancel(Cancellation()));
        Assert.Throws<InvalidOperationException>(() => cancelled.Cancel(Cancellation(key: Guid.NewGuid())));
    }

    [Fact]
    public void ACancellation_NeedsWhoAKeyAndAValidReasonCode()
    {
        Assert.Throws<ArgumentException>(() => Pending().Cancel(Cancellation(key: Guid.Empty)));
        Assert.Throws<ArgumentException>(() => Pending().Cancel(Cancellation(by: 0)));
        Assert.Throws<ArgumentException>(() => Pending().Cancel(Cancellation(code: "")));
        Assert.Throws<ArgumentException>(() => Pending().Cancel(Cancellation(code: "Duplicate Request")));
        Assert.Throws<ArgumentException>(() => Pending().Cancel(Cancellation(code: new string('a', CancelReason.CodeMaxLength + 1))));
    }

    [Fact]
    public void TheOtherReason_NeedsANote_AndANoteIsAtMost500Characters()
    {
        Assert.Throws<ArgumentException>(() => Pending().Cancel(Cancellation(code: CancelReason.OtherCode, note: "   ")));
        Pending().Cancel(Cancellation(code: CancelReason.OtherCode, note: "Vessel sold."));
        Assert.Throws<ArgumentException>(() => Pending().Cancel(Cancellation(note: new string('x', 501))));
        Pending().Cancel(Cancellation(note: new string('x', 500)));
    }

    // ---- With an approval, and reopening (Part 2, decisions 13 to 16) ----

    private static MedicalRequest At_(MedicalRequestStage stage)
    {
        var request = Pending();
        request.Stage = stage;
        return request;
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, false)]
    [InlineData(MedicalRequestStage.Approved, true)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    [InlineData(MedicalRequestStage.InProgress, true)]
    [InlineData(MedicalRequestStage.ForReview, false)]
    [InlineData(MedicalRequestStage.Completed, false)]
    [InlineData(MedicalRequestStage.Cancelled, false)]
    public void ACancellationWithAnApproval_IsFromTheApprovalUntilTheResults(MedicalRequestStage stage, bool allowed) =>
        Assert.Equal(allowed, MedicalRequest.CanCancelWithApproval(stage));

    [Fact]
    public void OnceTheExaminationStarted_OnlyAnApprovedCancellation_WithANote_EndsTheRequest()
    {
        Assert.Throws<InvalidOperationException>(() => At_(MedicalRequestStage.InProgress).Cancel(Cancellation(note: "Vessel sold.")));
        Assert.Throws<ArgumentException>(() => At_(MedicalRequestStage.InProgress).Cancel(Cancellation(note: null) with { Approved = true }));
        Assert.Throws<InvalidOperationException>(() => At_(MedicalRequestStage.ForReview).Cancel(Cancellation(note: "Vessel sold.") with { Approved = true }));

        var request = At_(MedicalRequestStage.InProgress);
        request.Cancel(Cancellation(note: "Vessel sold.") with { Approved = true });

        Assert.Equal((MedicalRequestStage.Cancelled, MedicalRequestStage.InProgress), (request.Stage, request.StatusHistory[^1].FromStatus));
    }

    [Fact]
    public void AMedicalReason_NeedsANote_ThatSaysNoMore()
    {
        Assert.Throws<ArgumentException>(() => Pending().Cancel(Cancellation(code: CancelReason.MedicalReasonCode, note: null)));
        Pending().Cancel(Cancellation(code: CancelReason.MedicalReasonCode, note: "The crew member asked to stop."));
    }

    [Fact]
    public void Reopening_CopiesTheDetails_ButNoAppointment_AndLeavesTheCancelledRequestAsItIs()
    {
        var cancelled = Pending();
        cancelled.Id = 231;
        cancelled.ClientId = 1;
        cancelled.Services.Add(new MedicalRequestService { ClientId = 1, ServiceTypeId = 4, OtherText = "Audiometry" });
        cancelled.PackageId = 6;
        (cancelled.CoverageType, cancelled.CompanySharePercent) = (CoverageType.PartiallyCovered, 60);
        cancelled.Cancel(Cancellation());
        var target = cancelled.TargetCompletionDate;

        var copy = MedicalRequest.Reopen("MR-2026-000300", cancelled, Today);

        Assert.Equal((MedicalRequestStage.Draft, 231, 1, "MR-2026-000300"), (copy.Stage, copy.ReopenedFromId, copy.ClientId, copy.RequestNumber));
        Assert.Equal(
            (cancelled.CrewMemberId, cancelled.PurposeId, cancelled.RequestType, cancelled.Priority, cancelled.RequestingUnitId, cancelled.DeploymentId, cancelled.Remarks, target),
            (copy.CrewMemberId, copy.PurposeId, copy.RequestType, copy.Priority, copy.RequestingUnitId, copy.DeploymentId, copy.Remarks, copy.TargetCompletionDate));
        Assert.Equal((cancelled.CoverageType, cancelled.PackageId, cancelled.CompanySharePercent), (copy.CoverageType, copy.PackageId, copy.CompanySharePercent));
        Assert.Equal([(4, "Audiometry")], copy.Services.Select(s => (s.ServiceTypeId, s.OtherText!)));
        Assert.Null(copy.ClinicId);
        Assert.Null(copy.AppointmentDate);
        Assert.Null(copy.CancelledAt);
        Assert.Empty(copy.StatusHistory);
        Assert.Equal(MedicalRequestStage.Cancelled, cancelled.Stage);

        // A target date that has passed becomes the day it is reopened.
        Assert.Equal(target.AddDays(4), MedicalRequest.Reopen("MR-2026-000301", cancelled, target.AddDays(4)).TargetCompletionDate);
        Assert.Throws<InvalidOperationException>(() => MedicalRequest.Reopen("MR-2026-000302", Pending(), Today));
    }

    // ---- Edit after submission (Part 2, decisions 5 and 6) ----

    private static RequestEdit Applied(MedicalRequest r, MedicalRequestPriority? priority = null, CoverageType? coverage = null, int? share = null, bool overridden = false, int by = Approver) =>
        new(by, At, priority ?? r.Priority, r.RequestingUnitId, r.DeploymentId, r.Remarks, coverage ?? r.CoverageType, coverage is null ? r.CompanySharePercent : share, overridden, Key);

    [Fact]
    public void ApplyEdit_ChangesTheValues_KeepsTheStatusAndTarget_AndRecordsTheFields()
    {
        var request = Approved();
        var target = request.TargetCompletionDate;

        var changed = request.ApplyEdit(Applied(request, MedicalRequestPriority.Critical, CoverageType.PartiallyCovered, 60, overridden: true));

        Assert.Equal(["priority", "coverageType", "companySharePercent"], changed);
        Assert.Equal((MedicalRequestStage.Approved, MedicalRequestPriority.Critical, target), (request.Stage, request.Priority, request.TargetCompletionDate));
        Assert.Equal((CoverageType.PartiallyCovered, 60, true), (request.CoverageType, request.CompanySharePercent, request.CoverageOverriddenFromPolicy));
        var row = Assert.Single(request.DetailEdits);
        Assert.Equal(("priority,coverageType,companySharePercent", Approver, At, Key), (row.ChangedFields, row.EditedBy, row.EditedAt, row.IdempotencyKey));
    }

    [Fact]
    public void ApplyEdit_WithTheSameValues_WritesNothing_AndNeverClearsMissingCoverage()
    {
        var request = Approved();
        Assert.Empty(request.ApplyEdit(Applied(request)));
        Assert.Empty(request.DetailEdits);

        // A request without coverage (from before Step 2 needed it) can still change its other fields.
        request.CoverageType = null;
        request.CompanySharePercent = null;
        Assert.Equal(["priority"], request.ApplyEdit(Applied(request, MedicalRequestPriority.Critical)));
        Assert.Null(request.CoverageType);
    }

    [Theory]
    [InlineData(CoverageType.PartiallyCovered, null)]
    [InlineData(CoverageType.PartiallyCovered, 0)]
    [InlineData(CoverageType.PartiallyCovered, 100)]
    [InlineData(CoverageType.SelfPay, 50)]
    public void ApplyEdit_RefusesACoverageThatDoesntHoldTogether(CoverageType coverage, int? share)
    {
        var request = Approved();
        request.CoverageType = CoverageType.CompanyCovered;
        Assert.Throws<ArgumentException>(() => request.ApplyEdit(Applied(request, coverage: coverage, share: share)));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Draft)]
    [InlineData(MedicalRequestStage.InProgress)]
    [InlineData(MedicalRequestStage.ForReview)]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public void CanEdit_EndsAtTheCheckIn(MedicalRequestStage stage) => Assert.False(MedicalRequest.CanEdit(stage));

    [Fact]
    public void ApplyEdit_OnACancelledRequest_IsRefused()
    {
        var request = Pending();
        request.Cancel(Cancellation());
        Assert.Throws<InvalidOperationException>(() => request.ApplyEdit(Applied(request, MedicalRequestPriority.Critical)));
    }
}
