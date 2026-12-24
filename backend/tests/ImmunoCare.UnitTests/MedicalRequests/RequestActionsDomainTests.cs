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

    private static RequestDetailsEdit Edit(
        MedicalRequestPriority priority = MedicalRequestPriority.Urgent,
        DateOnly? target = null,
        int unitId = 2,
        int? deploymentId = 31,
        string? remarks = null,
        int by = Creator,
        Guid? key = null) =>
        new(by, At, priority, target ?? Today.AddDays(10), unitId, deploymentId, remarks, key ?? Key);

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
    public void AnApprovedRequest_CanBeCancelled_ByAnApprover()
    {
        var request = Approved();

        request.Cancel(Cancellation(by: Approver));

        Assert.Equal((MedicalRequestStage.Cancelled, Approver), (request.Stage, request.CancelledBy!.Value));
        Assert.Equal(MedicalRequestStage.Approved, request.StatusHistory.Last().FromStatus);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, true)]
    [InlineData(MedicalRequestStage.Approved, true)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    [InlineData(MedicalRequestStage.Draft, false)]
    [InlineData(MedicalRequestStage.InProgress, false)]
    [InlineData(MedicalRequestStage.ForReview, false)]
    [InlineData(MedicalRequestStage.Completed, false)]
    [InlineData(MedicalRequestStage.Rejected, false)]
    [InlineData(MedicalRequestStage.Cancelled, false)]
    public void OnlyARequestBeforeTheExamination_CanBeCancelled(MedicalRequestStage stage, bool cancellable)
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

    // ---- Edit ----

    [Fact]
    public void Edit_ChangesTheFiveDetails_KeepsTheSubmission_AndRecordsWhichChanged()
    {
        var request = Pending();
        var submitted = (request.SubmissionNumber, request.RequestedAt, request.SubmittedBy, request.StatusHistory.Count);

        var changed = request.EditDetails(Edit(MedicalRequestPriority.Critical, Today.AddDays(5), unitId: 4, deploymentId: null, remarks: "  Join on the 20th.  "), Today);

        Assert.Equal(["priority", "targetCompletionDate", "requestingUnitId", "deploymentId", "remarks"], changed);
        Assert.Equal(
            (MedicalRequestPriority.Critical, Today.AddDays(5), 4, (int?)null, "Join on the 20th."),
            (request.Priority, request.TargetCompletionDate, request.RequestingUnitId, request.DeploymentId, request.Remarks));
        Assert.Equal(MedicalRequestStage.PendingApproval, request.Stage);
        Assert.Equal(submitted, (request.SubmissionNumber, request.RequestedAt, request.SubmittedBy, request.StatusHistory.Count));
        var edit = Assert.Single(request.DetailEdits);
        Assert.Equal(
            ("priority,targetCompletionDate,requestingUnitId,deploymentId,remarks", Creator, At, Key, 3, 1924),
            (edit.ChangedFields, edit.EditedBy, edit.EditedAt, edit.IdempotencyKey, edit.ClientId, edit.MedicalRequestId));
    }

    [Fact]
    public void AnEditOfOneField_RecordsOnlyThatField()
    {
        var request = Pending();

        Assert.Equal(["priority"], request.EditDetails(Edit(MedicalRequestPriority.Standard), Today));
        Assert.Equal("priority", Assert.Single(request.DetailEdits).ChangedFields);
    }

    [Fact]
    public void AnEditThatChangesNothing_WritesNothing()
    {
        var request = Pending();

        Assert.Empty(request.EditDetails(Edit(remarks: "   "), Today));
        Assert.Empty(request.DetailEdits);
    }

    [Fact]
    public void OnlyTheCreator_EditsARequestWaitingForApproval()
    {
        var approved = Approved();
        var draft = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), Today);
        draft.CreatedBy = Creator;

        Assert.Throws<InvalidOperationException>(() => Pending().EditDetails(Edit(by: Approver), Today));
        Assert.Throws<InvalidOperationException>(() => approved.EditDetails(Edit(MedicalRequestPriority.Critical), Today));
        Assert.Throws<InvalidOperationException>(() => draft.EditDetails(Edit(MedicalRequestPriority.Critical), Today));
    }

    [Fact]
    public void AnEdit_IsChecked_AsTheStep1FormIs()
    {
        Assert.Throws<ArgumentException>(() => Pending().EditDetails(Edit(target: Today.AddDays(-1)), Today));
        Assert.Throws<ArgumentException>(() => Pending().EditDetails(Edit((MedicalRequestPriority)9), Today));
        Assert.Throws<ArgumentException>(() => Pending().EditDetails(Edit(unitId: 0), Today));
        Assert.Throws<ArgumentException>(() => Pending().EditDetails(Edit(deploymentId: 0), Today));
        Assert.Throws<ArgumentException>(() => Pending().EditDetails(Edit(remarks: new string('x', MedicalRequest.RemarksMaxLength + 1)), Today));
        Assert.Throws<ArgumentException>(() => Pending().EditDetails(Edit(key: Guid.Empty), Today));
        Assert.Empty(Pending().EditDetails(Edit(target: Today.AddDays(10)), Today));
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
