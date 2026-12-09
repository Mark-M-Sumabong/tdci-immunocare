using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Finalize &amp; Release in the Domain (medical-request-detail.md, section 13, F1, F3, F9): rules and guarantees.</summary>
public sealed class FinalizationDomainTests
{
    private const int Tracker = 31;
    private const int Clinician = 44;
    private const int Hr = 52;
    private const string Manila = "Asia/Manila";
    private static readonly DateTimeOffset ConfirmedAt = new(2026, 12, 9, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Arrived = new(2026, 12, 15, 2, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Released = Arrived.AddHours(5);
    private static readonly DateTimeOffset RecordedAt = Arrived.AddHours(6);
    private static readonly DateTimeOffset FinalizedAt = Arrived.AddDays(1);
    private static readonly Guid Key = Guid.Parse("5d6e7f80-9a1b-4c2d-8e3f-4a5b6c7d8e9f");
    private static readonly DateOnly OneYear = new(2027, 12, 15);

    private const int PhysicalExam = 101;
    private const int DrugTest = 102;
    private const int Evaluation = 103;
    private const int Report = 501;
    private const int Certificate = 502;

    private static readonly ProcedureTemplate[] Peme =
    [
        new("Medical History & Physical Exam", ProcedureKind.Examination, false, 10),
        new("Drug & Alcohol Test", ProcedureKind.DrugTest, true, 20),
        new("Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, 30),
    ];

    /// <summary>Through the whole workflow to Results &amp; Clearance with the given outcome.</summary>
    private static MedicalRequest WithResults(MedicalResult result, MedicalClearance clearance)
    {
        var request = MedicalRequest.CreateDraft("MR-2026-000231", MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today);
        request.Id = 1924;
        request.ClientId = 3;
        request.ClinicId = 4;
        request.AppointmentDate = new DateOnly(2026, 12, 15);
        request.AppointmentStartTime = new TimeOnly(10, 15);
        request.AppointmentTimeZoneId = Manila;
        request.Submit(new SubmissionDetails("IMC-REQ-2026-000001", ConfirmedAt.AddDays(-2), 12, true, Guid.NewGuid(), "{\"ready\":true}"));
        request.Approve(19, ConfirmedAt.AddDays(-1), null, Guid.NewGuid());
        request.ConfirmSchedule(new ScheduleConfirmation(
            request.AppointmentDate.Value, request.AppointmentStartTime.Value, Manila, "WC-PEME-2026-10402", null, Peme, 23, ConfirmedAt, Guid.NewGuid()));
        int[] ids = [PhysicalExam, DrugTest, Evaluation];
        for (var i = 0; i < ids.Length; i++)
        {
            request.Procedures[i].Id = ids[i];
        }

        request.CheckIn(new CheckInDetails(Arrived, Tracker, Arrived.AddMinutes(5), Guid.NewGuid()));
        request.UpdateProgress(new ProgressUpdate(
            [
                new ProcedureProgress(PhysicalExam, ProcedureStatus.Completed, Arrived.AddHours(1), null),
                new ProcedureProgress(DrugTest, ProcedureStatus.NotRequired, null, null),
            ],
            Tracker, Arrived.AddHours(3), Guid.NewGuid()));
        request.RecordResults(new ResultsRecord(
            [new ProcedureResult(PhysicalExam, "normal", ResultStatus.Cleared)],
            result, clearance,
            ClearanceRules.NeedsRestrictionSummary(result) ? "No work at heights." : null,
            Released,
            ClearanceRules.NeedsValidity(clearance) ? OneYear : null,
            ClearanceRules.NeedsCertificate(clearance) ? [Report, Certificate] : [Report],
            Clinician, RecordedAt, Guid.NewGuid()));
        return request;
    }

    private static MedicalRequest Cleared() => WithResults(MedicalResult.FitToWork, MedicalClearance.Cleared);

    private static FinalizationRecord Record(string? note = null, string? disposition = null) => new(Hr, FinalizedAt, note, disposition, Key);

    [Fact]
    public void Finalize_MovesToCompleted_WithWhoWhenAndTheKey()
    {
        var request = Cleared();

        request.Finalize(Record(note: "  Released.  "));

        Assert.Equal(MedicalRequestStage.Completed, request.Stage);
        Assert.Equal((FinalizedAt, (int?)Hr, "Released.", (string?)null), (request.CompletedAt!.Value, request.FinalizedBy, request.ClosingNote, request.DispositionCode));
        Assert.True(request.IsFinalized);
        var change = request.StatusHistory[^1];
        Assert.Equal((MedicalRequestStage.ForReview, MedicalRequestStage.Completed, FinalizedAt, (int?)Hr, (Guid?)Key, (string?)null),
            (change.FromStatus, change.ToStatus, change.ChangedAt, change.ChangedBy, change.IdempotencyKey, change.Note));
    }

    [Theory]
    [InlineData(MedicalResult.FitToWork, MedicalClearance.Cleared, ClearanceReadiness.ReadyForOnboarding, null)]
    [InlineData(MedicalResult.FitWithRestrictions, MedicalClearance.ConditionallyCleared, ClearanceReadiness.ReadyWithRestrictions, null)]
    [InlineData(MedicalResult.Unfit, MedicalClearance.NotCleared, ClearanceReadiness.NotReady, "replacement-requested")]
    public void Finalize_ReturnsTheCrewClearance_OfIdsCodesAndDates(
        MedicalResult result, MedicalClearance clearance, ClearanceReadiness readiness, string? disposition)
    {
        var request = WithResults(result, clearance);

        var row = request.Finalize(Record(disposition: disposition));

        Assert.Equal(
            (3, request.CrewMemberId, 1924, request.PurposeId, result, clearance, Released, ClearanceRules.NeedsValidity(clearance) ? OneYear : (DateOnly?)null, readiness, FinalizedAt, Hr, false),
            (row.ClientId, row.CrewMemberId, row.MedicalRequestId, row.PurposeId, row.MedicalResult, row.Clearance, row.ClearedOn, row.ValidUntil, row.Readiness, row.RecordedAt, row.RecordedBy, row.Superseded));
        Assert.Equal(disposition, request.DispositionCode);
    }

    [Fact]
    public void Finalize_APendingClearance_IsImpossible()
    {
        var request = WithResults(MedicalResult.PendingFurtherEvaluation, MedicalClearance.Pending);

        Assert.Throws<InvalidOperationException>(() => request.Finalize(Record()));
        Assert.Equal(MedicalRequestStage.ForReview, request.Stage);
    }

    [Fact]
    public void Finalize_Twice_IsImpossible()
    {
        var request = Cleared();
        request.Finalize(Record());

        Assert.Throws<InvalidOperationException>(() => request.Finalize(Record()));
    }

    [Fact]
    public void Finalize_WithoutRecordedResults_IsImpossible()
    {
        var older = Cleared();
        older.ResultsRecordedAt = null;

        Assert.Throws<InvalidOperationException>(() => older.Finalize(Record()));
    }

    [Fact]
    public void Finalize_NotClearedWithoutADisposition_OrAnotherOutcomeWithOne_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => WithResults(MedicalResult.Unfit, MedicalClearance.NotCleared).Finalize(Record()));
        Assert.Throws<ArgumentException>(() => Cleared().Finalize(Record(disposition: "reassigned")));
    }

    [Fact]
    public void Finalize_ALongNote_OrNoKey_IsRefused()
    {
        Assert.Throws<ArgumentException>(() => Cleared().Finalize(Record(note: new string('a', FinalizationRules.ClosingNoteMaxLength + 1))));
        Assert.Throws<ArgumentException>(() => Cleared().Finalize(Record() with { IdempotencyKey = Guid.Empty }));
        Assert.Throws<ArgumentException>(() => Cleared().Finalize(Record() with { FinalizedBy = 0 }));
    }

    [Fact]
    public void AFinalizedRequest_KeepsItsResults_AndIsClosed()
    {
        var request = Cleared();
        request.Finalize(Record());

        Assert.True(request.HasResults);
        Assert.True(MedicalRequest.IsClosed(request.Stage));
        Assert.Throws<InvalidOperationException>(() => request.CorrectResults(
            new ResultsRecord([], MedicalResult.Unfit, MedicalClearance.NotCleared, null, Released, null, [Report], Clinician, FinalizedAt, Guid.NewGuid()),
            "data-entry-error"));
    }
}
