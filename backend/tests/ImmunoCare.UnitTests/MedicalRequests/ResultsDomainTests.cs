using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Record Results and corrections in the Domain (medical-request-detail.md, R4, R5, R7, R12): rules and guarantees.</summary>
public sealed class ResultsDomainTests
{
    private const int Tracker = 31;
    private const int Clinician = 44;
    private const string Manila = "Asia/Manila";
    private static readonly DateTimeOffset ConfirmedAt = new(2026, 12, 9, 3, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Arrived = new(2026, 12, 15, 2, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Released = Arrived.AddHours(5);
    private static readonly DateTimeOffset RecordedAt = Arrived.AddHours(6);
    private static readonly Guid ResultsKey = Guid.Parse("3e4f5a6b-7c8d-4e9f-0a1b-2c3d4e5f6a7b");
    private static readonly DateOnly OneYear = new(2027, 12, 15);

    private const int PhysicalExam = 101;
    private const int DrugTest = 102;
    private const int Evaluation = 103;
    private const int ChestXray = 104;
    private const int Report = 501;
    private const int Certificate = 502;

    private static readonly ProcedureTemplate[] Peme =
    [
        new("Medical History & Physical Exam", ProcedureKind.Examination, false, 10),
        new("Drug & Alcohol Test", ProcedureKind.DrugTest, true, 20),
        new("Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, 30),
        new("Chest X-ray", ProcedureKind.Imaging, false, 40),
    ];

    private static MedicalRequest CheckedIn()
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
        int[] ids = [PhysicalExam, DrugTest, Evaluation, ChestXray];
        for (var i = 0; i < ids.Length; i++)
        {
            request.Procedures[i].Id = ids[i];
        }

        request.CheckIn(new CheckInDetails(Arrived, Tracker, Arrived.AddMinutes(5), Guid.NewGuid()));
        return request;
    }

    /// <summary>Checked in; the physical and the X-ray done, the drug test not required.</summary>
    private static MedicalRequest Examined()
    {
        var request = CheckedIn();
        request.UpdateProgress(new ProgressUpdate(
            [
                new ProcedureProgress(PhysicalExam, ProcedureStatus.Completed, Arrived.AddHours(1), null),
                new ProcedureProgress(DrugTest, ProcedureStatus.NotRequired, null, null),
                new ProcedureProgress(ChestXray, ProcedureStatus.Completed, Arrived.AddHours(2), null),
            ],
            Tracker, Arrived.AddHours(3), Guid.NewGuid()));
        return request;
    }

    private static readonly ProcedureResult[] TestResults =
    [
        new(PhysicalExam, "normal", ResultStatus.Cleared),
        new(ChestXray, "normal", ResultStatus.Cleared),
    ];

    private static ResultsRecord Fit(
        IReadOnlyList<ProcedureResult>? procedures = null, IReadOnlyList<int>? documents = null, DateTimeOffset? at = null, Guid? key = null) =>
        new(procedures ?? TestResults, MedicalResult.FitToWork, MedicalClearance.Cleared, null, Released, OneYear,
            documents ?? [Report, Certificate], Clinician, at ?? RecordedAt, key ?? ResultsKey);

    private static ResultsRecord Restricted(MedicalClearance clearance = MedicalClearance.ConditionallyCleared, string? summary = "No work at heights.") =>
        Fit() with
        {
            MedicalResult = MedicalResult.FitWithRestrictions,
            Clearance = clearance,
            RestrictionSummary = summary,
            ClearanceValidUntil = ClearanceRules.NeedsValidity(clearance) ? OneYear : null,
        };

    // ---- Recording ----

    [Fact]
    public void RecordResults_MovesToForReview_AtTheRecordingTime_WithWhoAndTheKey()
    {
        var request = Examined();

        request.RecordResults(Fit());

        Assert.Equal(MedicalRequestStage.ForReview, request.Stage);
        Assert.True(request.HasResults);
        Assert.Equal((RecordedAt, Clinician), (request.ResultsRecordedAt!.Value, request.ResultsRecordedBy!.Value));
        var entry = request.StatusHistory[^1];
        Assert.Equal((MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, RecordedAt, Clinician, ResultsKey),
            (entry.FromStatus, entry.ToStatus, entry.ChangedAt, entry.ChangedBy!.Value, entry.IdempotencyKey!.Value));
    }

    [Fact]
    public void RecordResults_SetsEachCompletedTestsResult_AndLeavesTheNotRequiredOneWithout()
    {
        var request = Examined();

        request.RecordResults(Fit());

        var byId = request.Procedures.ToDictionary(p => p.Id);
        Assert.Equal(("normal", ResultStatus.Cleared), (byId[PhysicalExam].ResultCode, byId[PhysicalExam].ResultStatus!.Value));
        Assert.Equal(RecordedAt, byId[ChestXray].ResultRecordedAt);
        Assert.Null(byId[DrugTest].ResultCode);
    }

    [Theory]
    [InlineData(MedicalResult.FitToWork, MedicalClearance.Cleared, "fit-to-work", ResultStatus.Cleared)]
    [InlineData(MedicalResult.FitWithRestrictions, MedicalClearance.ConditionallyCleared, "fit-with-restrictions", ResultStatus.Flagged)]
    [InlineData(MedicalResult.FitWithRestrictions, MedicalClearance.NotCleared, "fit-with-restrictions", ResultStatus.Flagged)]
    [InlineData(MedicalResult.Unfit, MedicalClearance.NotCleared, "unfit", ResultStatus.Flagged)]
    [InlineData(MedicalResult.PendingFurtherEvaluation, MedicalClearance.Pending, "pending-further-evaluation", ResultStatus.Flagged)]
    public void RecordResults_CompletesTheEvaluation_WithTheOverallResult(
        MedicalResult result, MedicalClearance clearance, string code, ResultStatus status)
    {
        var request = Examined();

        request.RecordResults(Fit() with
        {
            MedicalResult = result,
            Clearance = clearance,
            RestrictionSummary = ClearanceRules.NeedsRestrictionSummary(result) ? "No work at heights." : null,
            ClearanceValidUntil = ClearanceRules.NeedsValidity(clearance) ? OneYear : null,
        });

        var evaluation = request.Procedures.Single(p => p.Id == Evaluation);
        Assert.Equal((ProcedureStatus.Completed, Released), (evaluation.Status, evaluation.CompletedAt!.Value));
        Assert.Equal((code, status), (evaluation.ResultCode, evaluation.ResultStatus!.Value));
        var change = request.ProcedureChanges.Single(c => c.MedicalRequestProcedureId == Evaluation);
        Assert.Equal((ProcedureStatus.Pending, ProcedureStatus.Completed, ResultsKey), (change.FromStatus, change.ToStatus, change.IdempotencyKey));
        Assert.Equal((result, clearance), (request.MedicalResult!.Value, request.Clearance!.Value));
    }

    [Fact]
    public void RecordResults_KeepsTheValues_TheFinalDocuments_AndASnapshot()
    {
        var request = Examined();

        request.RecordResults(Restricted(summary: "  No work at heights.  "));

        Assert.Equal("No work at heights.", request.RestrictionSummary);
        Assert.Equal((Released, OneYear), (request.ResultsReleasedAt!.Value, request.ClearanceValidUntil!.Value));
        Assert.Equal([Report, Certificate], request.ResultDocuments.Select(d => d.MedicalRequestAttachmentId));
        var snapshot = Assert.Single(request.ResultChanges);
        Assert.False(snapshot.IsCorrection);
        Assert.Null(snapshot.ReasonCode);
        Assert.Equal("[501,502]", snapshot.DocumentIds);
        Assert.Contains("\"procedureId\":103", snapshot.ProcedureResults, StringComparison.Ordinal);
        Assert.Equal((Clinician, RecordedAt, ResultsKey), (snapshot.ChangedBy, snapshot.ChangedAt, snapshot.IdempotencyKey));
    }

    [Fact]
    public void RecordResults_BeforeCheckIn_IsImpossible()
    {
        var request = CheckedIn();
        request.Stage = MedicalRequestStage.Scheduled;
        request.CheckedInAt = null;

        Assert.Throws<InvalidOperationException>(() => request.RecordResults(Fit()));
    }

    [Fact]
    public void RecordResults_WithAnUnfinishedTest_IsImpossible()
    {
        var request = CheckedIn();

        Assert.Throws<InvalidOperationException>(() => request.RecordResults(Fit()));
        Assert.Equal(MedicalRequestStage.InProgress, request.Stage);
    }

    [Fact]
    public void RecordResults_Twice_IsImpossible()
    {
        var request = Examined();
        request.RecordResults(Fit());

        Assert.Throws<InvalidOperationException>(() => request.RecordResults(Fit(key: Guid.NewGuid())));
    }

    public static TheoryData<string, ResultsRecord> BrokenRules => new()
    {
        { "fit but not cleared", Fit() with { Clearance = MedicalClearance.NotCleared, ClearanceValidUntil = null } },
        { "unfit but cleared", Fit() with { MedicalResult = MedicalResult.Unfit } },
        { "pending but cleared", Fit() with { MedicalResult = MedicalResult.PendingFurtherEvaluation } },
        { "restrictions without a summary", Restricted(summary: "   ") },
        { "a summary over 500", Restricted(summary: new string('x', 501)) },
        { "a summary without restrictions", Fit() with { RestrictionSummary = "No work at heights." } },
        { "cleared without Valid Until", Fit() with { ClearanceValidUntil = null } },
        { "not cleared with Valid Until", Restricted(MedicalClearance.NotCleared) with { ClearanceValidUntil = OneYear } },
        { "released after recording", Fit() with { ResultsReleasedAt = RecordedAt.AddMinutes(1) } },
        { "released before check-in", Fit() with { ResultsReleasedAt = Arrived.AddMinutes(-1) } },
        { "no final documents", Fit(documents: []) },
        { "a document twice", Fit(documents: [Report, Report]) },
        { "a completed test without a result", Fit(procedures: [TestResults[0]]) },
        { "a test twice", Fit(procedures: [.. TestResults, TestResults[0]]) },
        { "a result for the not-required test", Fit(procedures: [.. TestResults, new(DrugTest, "negative", ResultStatus.Cleared)]) },
        { "a result for the evaluation", Fit(procedures: [.. TestResults, new(Evaluation, "fit-to-work", ResultStatus.Cleared)]) },
        { "an empty code", Fit(procedures: [TestResults[0], new(ChestXray, " ", ResultStatus.Cleared)]) },
        { "no recorder", Fit() with { RecordedBy = 0 } },
        { "no key", Fit(key: Guid.Empty) },
    };

    [Theory]
    [MemberData(nameof(BrokenRules))]
    public void RecordResults_BreakingARule_IsRefused_AndChangesNothing(string rule, ResultsRecord record)
    {
        var request = Examined();

        Assert.Throws<ArgumentException>(() => request.RecordResults(record));

        Assert.True(request.Stage == MedicalRequestStage.InProgress, rule);
        Assert.Null(request.MedicalResult);
        Assert.Empty(request.ResultChanges);
        Assert.All(request.Procedures, p => Assert.Null(p.ResultCode));
    }

    [Fact]
    public void RecordResults_ForAnotherRequestsProcedure_IsImpossible()
    {
        var request = Examined();

        Assert.Throws<InvalidOperationException>(() => request.RecordResults(Fit(procedures: [.. TestResults, new(999, "normal", ResultStatus.Cleared)])));
    }

    [Fact]
    public void ClearanceRules_AllowExactlyTheMatrix()
    {
        Assert.Equal([MedicalClearance.Cleared], ClearanceRules.AllowedFor(MedicalResult.FitToWork));
        Assert.Equal([MedicalClearance.ConditionallyCleared, MedicalClearance.NotCleared], ClearanceRules.AllowedFor(MedicalResult.FitWithRestrictions));
        Assert.Equal([MedicalClearance.NotCleared], ClearanceRules.AllowedFor(MedicalResult.Unfit));
        Assert.Equal([MedicalClearance.Pending], ClearanceRules.AllowedFor(MedicalResult.PendingFurtherEvaluation));
        Assert.True(ClearanceRules.NeedsCertificate(MedicalClearance.ConditionallyCleared));
        Assert.False(ClearanceRules.NeedsCertificate(MedicalClearance.NotCleared));
    }

    // ---- Corrections (R7) ----

    [Fact]
    public void CorrectResults_ReplacesTheValues_KeepsTheStatusAndTheStop_AndAddsASnapshotWithTheReason()
    {
        var request = Examined();
        request.RecordResults(Fit());
        var history = request.StatusHistory.Count;
        var correctedAt = RecordedAt.AddHours(2);
        var key = Guid.NewGuid();

        request.CorrectResults(Restricted() with { DocumentIds = [Report], RecordedAt = correctedAt, IdempotencyKey = key }, "data-entry-error");

        Assert.Equal(MedicalRequestStage.ForReview, request.Stage);
        Assert.Equal(history, request.StatusHistory.Count);
        Assert.Equal(RecordedAt, request.ResultsRecordedAt);
        Assert.Equal((MedicalResult.FitWithRestrictions, MedicalClearance.ConditionallyCleared),
            (request.MedicalResult!.Value, request.Clearance!.Value));
        Assert.Equal([Report], request.ResultDocuments.Select(d => d.MedicalRequestAttachmentId));
        Assert.Equal("fit-with-restrictions", request.Procedures.Single(p => p.Id == Evaluation).ResultCode);
        Assert.Equal(2, request.ResultChanges.Count);
        var correction = request.ResultChanges[^1];
        Assert.True(correction.IsCorrection);
        Assert.Equal(("data-entry-error", correctedAt, key), (correction.ReasonCode, correction.ChangedAt, correction.IdempotencyKey));
        Assert.Equal(MedicalResult.FitToWork, request.ResultChanges[0].MedicalResult);
    }

    [Fact]
    public void CorrectResults_LeavesAnUnchangedTestsRecordingTime()
    {
        var request = Examined();
        request.RecordResults(Fit());

        request.CorrectResults(Fit(procedures: [TestResults[0], new(ChestXray, "abnormal", ResultStatus.Flagged)], at: RecordedAt.AddHours(1),
            key: Guid.NewGuid()), "late-result");

        var byId = request.Procedures.ToDictionary(p => p.Id);
        Assert.Equal(RecordedAt, byId[PhysicalExam].ResultRecordedAt);
        Assert.Equal(RecordedAt.AddHours(1), byId[ChestXray].ResultRecordedAt);
        Assert.Equal(("abnormal", ResultStatus.Flagged), (byId[ChestXray].ResultCode, byId[ChestXray].ResultStatus!.Value));
    }

    [Fact]
    public void CorrectResults_WithoutResults_OrWithoutAReason_IsImpossible()
    {
        Assert.Throws<InvalidOperationException>(() => Examined().CorrectResults(Fit(), "late-result"));

        var request = Examined();
        request.RecordResults(Fit());
        Assert.Throws<ArgumentException>(() => request.CorrectResults(Fit(key: Guid.NewGuid()), " "));
        Assert.Single(request.ResultChanges);
    }
}
