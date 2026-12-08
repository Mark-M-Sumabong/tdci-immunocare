using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The approval decision in the Domain (medical-request-detail.md, section 9): its transitions and guarantees.</summary>
public sealed class ApprovalDomainTests
{
    private const int Submitter = 12;
    private const int Approver = 19;
    private static readonly DateTimeOffset DecidedAt = new(2026, 12, 9, 2, 15, 0, TimeSpan.Zero);
    private static readonly Guid Key = Guid.Parse("7d1c2b3a-4e5f-4a6b-8c7d-9e0f1a2b3c4d");

    private static MedicalRequest Pending()
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today);
        request.Id = 1924;
        request.ClientId = 3;
        request.Submit(new SubmissionDetails(
            "IMC-REQ-2026-000001", DecidedAt.AddDays(-2), Submitter, true, Guid.NewGuid(), "{\"ready\":true}"));
        return request;
    }

    [Fact]
    public void Approve_MovesToApproved_WithTheApproverNoteAndKeyInTheHistory()
    {
        var request = Pending();

        request.Approve(Approver, DecidedAt, "  Fit to proceed.  ", Key);

        Assert.Equal(MedicalRequestStage.Approved, request.Stage);
        var entry = request.StatusHistory.Last();
        Assert.Equal(
            (MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, DecidedAt, Approver, "Fit to proceed.", Key, 3, 1924),
            (entry.FromStatus!.Value, entry.ToStatus, entry.ChangedAt, entry.ChangedBy!.Value, entry.Note, entry.IdempotencyKey!.Value, entry.ClientId,
                entry.MedicalRequestId));
    }

    [Fact]
    public void Approve_WithoutANote_StoresNone()
    {
        var request = Pending();

        request.Approve(Approver, DecidedAt, "   ", Key);

        Assert.Null(request.StatusHistory.Last().Note);
    }

    [Fact]
    public void Reject_MovesToRejected_WithTheReason()
    {
        var request = Pending();

        request.Reject(Approver, DecidedAt, "Wrong purpose.", Key);

        Assert.Equal(MedicalRequestStage.Rejected, request.Stage);
        Assert.Equal(("Wrong purpose.", Key), (request.StatusHistory.Last().Note, request.StatusHistory.Last().IdempotencyKey!.Value));
    }

    [Fact]
    public void Reject_NeedsAReason()
    {
        var request = Pending();

        Assert.Throws<ArgumentException>(() => request.Reject(Approver, DecidedAt, "  ", Key));
        Assert.Equal(MedicalRequestStage.PendingApproval, request.Stage);
    }

    [Fact]
    public void TheSubmitter_CantDecide()
    {
        var request = Pending();

        Assert.Throws<InvalidOperationException>(() => request.Approve(Submitter, DecidedAt, null, Key));
        Assert.Throws<InvalidOperationException>(() => request.Reject(Submitter, DecidedAt, "No.", Key));
        Assert.Equal(MedicalRequestStage.PendingApproval, request.Stage);
    }

    [Fact]
    public void OlderDataWithoutASubmitter_TreatsTheCreatorAsTheSubmitter()
    {
        var request = Pending();
        request.SubmittedBy = null;
        request.CreatedBy = Submitter;

        Assert.Equal(Submitter, request.Submitter);
        Assert.Throws<InvalidOperationException>(() => request.Approve(Submitter, DecidedAt, null, Key));
    }

    [Fact]
    public void OnlyARequestPendingApproval_IsDecided()
    {
        var draft = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today);
        var approved = Pending();
        approved.Approve(Approver, DecidedAt, null, Key);

        Assert.Throws<InvalidOperationException>(() => draft.Approve(Approver, DecidedAt, null, Key));
        Assert.Throws<InvalidOperationException>(() => approved.Approve(Approver, DecidedAt, null, Guid.NewGuid()));
        Assert.Throws<InvalidOperationException>(() => approved.Reject(Approver, DecidedAt, "Late.", Guid.NewGuid()));
    }

    [Fact]
    public void ADecision_NeedsAKey_AndANoteOfAtMost500Characters()
    {
        Assert.Throws<ArgumentException>(() => Pending().Approve(Approver, DecidedAt, null, Guid.Empty));
        Assert.Throws<ArgumentException>(() => Pending().Approve(Approver, DecidedAt, new string('x', 501), Key));
        Pending().Approve(Approver, DecidedAt, new string('x', 500), Key);
    }
}
