using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Step 5 in the Domain (section 14.3): the transition rules, Submit's guarantees and the final number format.</summary>
public sealed class SubmissionDomainTests
{
    private static readonly DateTimeOffset SubmittedAt = new(2026, 12, 7, 9, 30, 12, TimeSpan.Zero);
    private static readonly Guid Key = Guid.Parse("3f0c8a52-9d1e-4b7a-a2f4-5c6d7e8f9a01");

    private static MedicalRequest Draft()
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today);
        request.Id = 1924;
        request.ClientId = 3;
        return request;
    }

    private static SubmissionDetails Details(
        string number = "IMC-REQ-2026-000001", bool attested = true, Guid? key = null, int submittedBy = 12, string snapshot = "{\"ready\":true}") =>
        new(number, SubmittedAt, submittedBy, attested, key ?? Key, snapshot);

    [Fact]
    public void Submit_MovesADraftToRequested_WithEverythingItRecords()
    {
        var request = Draft();

        request.Submit(Details());

        Assert.Equal(MedicalRequestStage.PendingApproval, request.Stage);
        Assert.Equal("IMC-REQ-2026-000001", request.SubmissionNumber);
        Assert.Equal("MR-2026-000231", request.RequestNumber);
        Assert.Equal(SubmittedAt, request.RequestedAt);
        Assert.Equal(12, request.SubmittedBy);
        Assert.True(request.SubmissionAttested);
        Assert.Equal(Key, request.SubmissionIdempotencyKey);
        Assert.Equal("{\"ready\":true}", request.ReadinessSnapshot);
    }

    [Fact]
    public void Submit_WritesOneStatusHistoryEntry()
    {
        var request = Draft();

        request.Submit(Details());

        var entry = Assert.Single(request.StatusHistory);
        Assert.Equal(MedicalRequestStage.Draft, entry.FromStatus);
        Assert.Equal(MedicalRequestStage.PendingApproval, entry.ToStatus);
        Assert.Equal(SubmittedAt, entry.ChangedAt);
        Assert.Equal(12, entry.ChangedBy);
        Assert.Equal(3, entry.ClientId);
        Assert.Equal(1924, entry.MedicalRequestId);
        Assert.Null(entry.Note);
    }

    [Fact]
    public void ASubmittedRequest_CantBeSubmittedAgain()
    {
        var request = Draft();
        request.Submit(Details());

        Assert.Throws<InvalidOperationException>(() => request.Submit(Details(number: "IMC-REQ-2026-000002")));
        Assert.Equal("IMC-REQ-2026-000001", request.SubmissionNumber);
        Assert.Single(request.StatusHistory);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public void OnlyADraft_CanBeSubmitted(MedicalRequestStage stage)
    {
        var request = Draft();
        request.Stage = stage;

        Assert.Throws<InvalidOperationException>(() => request.Submit(Details()));
        Assert.Empty(request.StatusHistory);
    }

    [Fact]
    public void Submit_NeedsTheAttestation()
    {
        var request = Draft();

        Assert.Throws<ArgumentException>(() => request.Submit(Details(attested: false)));
        Assert.Equal(MedicalRequestStage.Draft, request.Stage);
        Assert.Null(request.SubmissionNumber);
        Assert.Empty(request.StatusHistory);
    }

    [Theory]
    [InlineData("MR-2026-000001")]
    [InlineData("IMC-REQ-26-000001")]
    [InlineData("IMC-REQ-2026-1")]
    [InlineData("")]
    public void Submit_RefusesAMalformedNumber(string number)
    {
        var request = Draft();

        Assert.Throws<ArgumentException>(() => request.Submit(Details(number: number)));
        Assert.Equal(MedicalRequestStage.Draft, request.Stage);
    }

    [Fact]
    public void Submit_NeedsTheKey_TheSubmitterAndTheSnapshot()
    {
        Assert.Throws<ArgumentException>(() => Draft().Submit(Details(key: Guid.Empty)));
        Assert.Throws<ArgumentException>(() => Draft().Submit(Details(submittedBy: 0)));
        Assert.Throws<ArgumentException>(() => Draft().Submit(Details(snapshot: " ")));
    }

    [Fact]
    public void AfterSubmission_EveryDraftChangeIsRefused()
    {
        var request = Draft();
        request.Submit(Details());

        Assert.Throws<InvalidOperationException>(() => request.UpdateDraft(MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today));
        Assert.Throws<InvalidOperationException>(() =>
            request.UpdateServiceCoverage(new ServiceCoverageDetails([new SelectedService(1, null)], null, CoverageType.CompanyCovered, null, false)));
        Assert.Throws<InvalidOperationException>(() =>
            request.UpdateClinicSchedule(new ClinicScheduleDetails(7, null, null, null, false)));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Draft, MedicalRequestStage.Cancelled)]
    [InlineData(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved)]
    [InlineData(MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.PendingApproval, MedicalRequestStage.Cancelled)]
    [InlineData(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.Approved, MedicalRequestStage.Cancelled)]
    [InlineData(MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress)]
    [InlineData(MedicalRequestStage.Scheduled, MedicalRequestStage.Cancelled)]
    [InlineData(MedicalRequestStage.InProgress, MedicalRequestStage.ForReview)]
    [InlineData(MedicalRequestStage.ForReview, MedicalRequestStage.Completed)]
    public void TheLifecycle_MovesForward(MedicalRequestStage from, MedicalRequestStage to) =>
        Assert.True(MedicalRequest.CanTransition(from, to));

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, MedicalRequestStage.Draft)]
    [InlineData(MedicalRequestStage.PendingApproval, MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.Draft, MedicalRequestStage.Approved)]
    [InlineData(MedicalRequestStage.Draft, MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.Draft, MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Approved, MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.PendingApproval, MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.InProgress, MedicalRequestStage.Cancelled)]
    [InlineData(MedicalRequestStage.Completed, MedicalRequestStage.Cancelled)]
    [InlineData(MedicalRequestStage.Rejected, MedicalRequestStage.Approved)]
    [InlineData(MedicalRequestStage.Cancelled, MedicalRequestStage.PendingApproval)]
    [InlineData(MedicalRequestStage.Completed, MedicalRequestStage.PendingApproval)]
    public void TheLifecycle_RefusesBackwardsSkippedAndFinalMoves(MedicalRequestStage from, MedicalRequestStage to) =>
        Assert.False(MedicalRequest.CanTransition(from, to));

    [Theory]
    [InlineData(MedicalRequestStage.Draft, false)]
    [InlineData(MedicalRequestStage.PendingApproval, true)]
    [InlineData(MedicalRequestStage.Approved, true)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    [InlineData(MedicalRequestStage.Completed, true)]
    [InlineData(MedicalRequestStage.Rejected, false)]
    [InlineData(MedicalRequestStage.Cancelled, false)]
    public void ASlot_IsHeldUntilTheRequestEnds(MedicalRequestStage stage, bool holds) =>
        Assert.Equal(holds, MedicalRequest.HoldsSlot(stage));

    [Fact]
    public void SubmissionNumbers_AreFormattedAndRecognised()
    {
        Assert.Equal("IMC-REQ-2026-004728", SubmissionNumber.Format(2026, 4728));
        Assert.Equal("IMC-REQ-2027-1234567", SubmissionNumber.Format(2027, 1_234_567));
        Assert.True(SubmissionNumber.IsValid("IMC-REQ-2026-000001"));
        Assert.False(SubmissionNumber.IsValid("MR-2026-000001"));
        Assert.False(SubmissionNumber.IsValid(null));
        Assert.True(SubmissionNumber.Format(2026, 999_999_999_999L).Length <= SubmissionNumber.MaxLength);
        Assert.Throws<ArgumentOutOfRangeException>(() => SubmissionNumber.Format(2026, 0));
    }
}
