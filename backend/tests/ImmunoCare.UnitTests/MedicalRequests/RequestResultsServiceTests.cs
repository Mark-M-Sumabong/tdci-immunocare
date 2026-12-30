using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// Record Results, corrections and the result options (medical-request-detail.md, R2, R4, R5, R7, R8, R12): the checks,
/// their order and what is saved. Checked in on Tuesday 15 December 2026 at 10:05 Manila; "now" is 16:00 that day.
/// </summary>
public sealed class RequestResultsServiceTests
{
    private const int RequestId = 1949;
    private const int PurposeId = 2;
    private const int Clinician = 44;
    private const string Manila = "Asia/Manila";
    private const string KeyText = "7e8f9a0b-1c2d-4e3f-9a4b-5c6d7e8f9a0b";
    private static readonly Guid Key = Guid.Parse(KeyText);
    private static readonly DateTimeOffset CheckedInAt = new(2026, 12, 15, 2, 5, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Released = new(2026, 12, 15, 7, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 8, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly OneYear = new(2027, 12, 15);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const int PhysicalExam = 101;
    private const int DrugTest = 102;
    private const int Evaluation = 103;
    private const int ChestXray = 104;
    private const int Report = 501;
    private const int Certificate = 502;
    private const int Xray = 503;

    private static readonly ProcedureResultState[] Examined =
    [
        new(PhysicalExam, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Completed, null, null),
        new(DrugTest, "Drug & Alcohol Test", ProcedureKind.DrugTest, true, ProcedureStatus.NotRequired, null, null),
        new(Evaluation, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Pending, null, null),
        new(ChestXray, "Chest X-ray", ProcedureKind.Imaging, false, ProcedureStatus.Completed, null, null),
    ];

    private static readonly ResultDocumentState[] Documents =
    [
        new(Report, RequestResultsService.ReportTypeCode),
        new(Certificate, RequestResultsService.CertificateTypeCode),
        new(Xray, "RADIOLOGY_REPORT"),
    ];

    private static readonly Dictionary<ProcedureKind, IReadOnlyList<ResultCodeView>> Codes = new()
    {
        [ProcedureKind.Examination] = [new("normal", "Normal", ResultStatus.Cleared), new("abnormal", "Abnormal", ResultStatus.Flagged)],
        [ProcedureKind.Imaging] = [new("normal", "Normal", ResultStatus.Cleared), new("abnormal", "Abnormal", ResultStatus.Flagged)],
        [ProcedureKind.DrugTest] = [new("negative", "Negative", ResultStatus.Cleared)],
    };

    private static ResultsState InExamination(uint version = 43, IReadOnlyList<ProcedureResultState>? procedures = null) => new(
        RequestId, MedicalRequestStage.InProgress, version, ClientId: 3, PurposeId, Manila, CheckedInAt, null, procedures ?? Examined, Documents);

    private static readonly RecordedResults Recorded = new(MedicalResult.FitToWork, MedicalClearance.Cleared, null, Released, OneYear, [Report, Certificate]);

    private static ResultsState ForReview(uint version = 44) => InExamination(version) with
    {
        Stage = MedicalRequestStage.ForReview,
        Recorded = Recorded,
        Procedures =
        [
            Examined[0] with { ResultCode = "normal", ResultStatus = ResultStatus.Cleared },
            Examined[1],
            Examined[2] with { Status = ProcedureStatus.Completed, ResultCode = "fit-to-work", ResultStatus = ResultStatus.Cleared },
            Examined[3] with { ResultCode = "normal", ResultStatus = ResultStatus.Cleared },
        ],
    };

    private static readonly ProcedureResultInput[] TestResults =
    [
        new(PhysicalExam, "normal", "Cleared"),
        new(ChestXray, "normal", "Cleared"),
    ];

    private static ResultsInput Fit(uint? version = 43) =>
        new(version, TestResults, "FitToWork", "Cleared", null, Released, OneYear, [Report, Certificate]);

    private static ResultsInput Restricted(string clearance = "ConditionallyCleared") =>
        Fit() with
        {
            MedicalResult = "FitWithRestrictions",
            Clearance = clearance,
            RestrictionSummary = "No work at heights.",
            ValidUntil = clearance == "ConditionallyCleared" ? OneYear : null,
            DocumentIds = clearance == "ConditionallyCleared" ? [Report, Certificate] : [Report],
        };

    private static ResultsCorrectionInput Correction(string? reason = "data-entry-error") =>
        new(44, reason, null, null, null, null, null, null, null);

    private static (RequestResultsService Service, FakeStore Store) Service(
        ResultsState? state, bool canRecord = true, bool canApprove = false, IReadOnlyList<ValidityRuleFacts>? rules = null, bool clinical = false)
    {
        var store = new FakeStore(state, rules ?? []);
        var granted = new List<string>();
        if (canRecord)
        {
            granted.Add(Permissions.MedicalRequestsRecordResults);
        }

        if (canApprove)
        {
            granted.Add(Permissions.MedicalRequestsApprove);
        }

        if (clinical)
        {
            granted.Add(Permissions.MedicalRequestsViewClinicalDocuments);
        }

        return (new RequestResultsService(store, new FakeUser(Clinician), new FakePermissions([.. granted]), new FixedClock(Now)), store);
    }

    private static Task<ResultsCommandResult> Record(RequestResultsService service, ResultsInput input, string? key = KeyText) =>
        service.RecordAsync(RequestId, input, key, CancellationToken.None);

    private static Task<ResultsCommandResult> Correct(RequestResultsService service, ResultsCorrectionInput input) =>
        service.CorrectAsync(RequestId, input, KeyText, CancellationToken.None);

    // ---- Record Results ----

    [Fact]
    public async Task Record_FitToWork_CommitsTheRecord_WithAnOutboxEventOfIdsOnly()
    {
        var (service, store) = Service(InExamination());

        var result = await Record(service, Fit());

        Assert.Equal(ResultsOutcome.Done, result.Outcome);
        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.ForReview, 44), result.Result);
        var (record, outbox) = store.RecordedWith!.Value;
        Assert.Equal((MedicalResult.FitToWork, MedicalClearance.Cleared, Released, OneYear), (record.MedicalResult, record.Clearance, record.ResultsReleasedAt, record.ClearanceValidUntil));
        Assert.Equal((Clinician, Now, Key), (record.RecordedBy, record.RecordedAt, record.IdempotencyKey));
        Assert.Equal([new(PhysicalExam, "normal", ResultStatus.Cleared), new(ChestXray, "normal", ResultStatus.Cleared)], record.Procedures);
        Assert.Equal((MedicalClearanceRecordedEvent.Type, 2), (outbox.Type, outbox.PayloadVersion));
        Assert.Equal(
            """{"requestId":1949,"clientId":3,"recordedBy":44,"recordedAt":"2026-12-15T08:00:00+00:00"}""",
            outbox.Payload);
    }

    [Fact]
    public async Task Record_FitWithRestrictions_NeverPutsTheRestrictionsInTheOutbox()
    {
        var (service, store) = Service(InExamination());

        var result = await Record(service, Restricted() with { RestrictionSummary = "  No work at heights.  " });

        Assert.Equal(ResultsOutcome.Done, result.Outcome);
        Assert.Equal("No work at heights.", store.RecordedWith!.Value.Record.RestrictionSummary);
        Assert.DoesNotContain("heights", store.RecordedWith.Value.Outbox.Payload, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("FitWithRestrictions", "NotCleared")]
    [InlineData("Unfit", "NotCleared")]
    [InlineData("PendingFurtherEvaluation", "Pending")]
    public async Task Record_WithoutClearance_NeedsNoCertificateAndNoValidity(string medicalResult, string clearance)
    {
        var (service, store) = Service(InExamination());

        var result = await Record(service, Fit() with
        {
            MedicalResult = medicalResult,
            Clearance = clearance,
            RestrictionSummary = medicalResult == "FitWithRestrictions" ? "Not cleared for heights." : null,
            ValidUntil = null,
            DocumentIds = [Report, Xray],
        });

        Assert.Equal(ResultsOutcome.Done, result.Outcome);
        Assert.Null(store.RecordedWith!.Value.Record.ClearanceValidUntil);
    }

    [Fact]
    public async Task Record_WithoutTheKey_OrThePermission_IsRefusedBeforeTheStore()
    {
        var (noKey, store) = Service(InExamination());
        var refused = await Record(noKey, Fit(), key: "not-a-guid");
        Assert.Equal((ResultsOutcome.Invalid, SchedulingCodes.IdempotencyKey), (refused.Outcome, refused.Code));

        var (forbidden, store2) = Service(InExamination(), canRecord: false);
        Assert.Equal(ResultsOutcome.Forbidden, (await Record(forbidden, Fit())).Outcome);
        Assert.False(store.Began || store2.Began);
    }

    [Fact]
    public async Task Record_AsksTheStoreAsTheViewer_SoAnotherClientsOrAnUnseenRequestIsNotFound()
    {
        var (service, store) = Service(InExamination(), canApprove: true);
        await Record(service, Fit());
        Assert.Equal((Clinician, true), store.AskedAs);

        var (missing, _) = Service(null);
        Assert.Equal(ResultsOutcome.NotFound, (await Record(missing, Fit())).Outcome);
    }

    [Fact]
    public async Task Record_ChecksTheFieldsBeforeTheStore()
    {
        var (service, store) = Service(InExamination());

        var result = await Record(service, new ResultsInput(null, [new(null, "normal", "Cleared"), new(ChestXray, null, "Cleared"), new(PhysicalExam, "normal", "2")],
            "fit", "1", null, Now.AddMinutes(1), null, []));

        Assert.Equal(ResultsOutcome.Invalid, result.Outcome);
        Assert.False(store.Began);
        Assert.Equal(
            new[]
            {
                ResultsFields.Version, ResultsFields.MedicalResult, ResultsFields.Clearance, ResultsFields.ReleasedAt,
                ResultsFields.Procedure(0, "id"), ResultsFields.Procedure(1, "resultCode"), ResultsFields.Procedure(2, "resultStatus"),
                ResultsFields.DocumentIds,
            }.Order(),
            result.Errors!.Keys.Order());
        Assert.Equal(RequestResultsService.ReleasedInFuture, result.Errors[ResultsFields.ReleasedAt].Single());
    }

    [Fact]
    public async Task Record_Replayed_GivesTheSameAnswer_AndAKeyUsedForAnotherCommandConflicts()
    {
        var (service, store) = Service(ForReview());
        store.Keys[Key] = KeyUse.RecordResults;
        var replay = await Record(service, Fit());
        Assert.Equal((ResultsOutcome.Replayed, 44u), (replay.Outcome, replay.Result!.Version));

        store.Keys[Key] = KeyUse.UpdateProgress;
        var reused = await Record(service, Fit());
        Assert.Equal((ResultsOutcome.KeyReused, SchedulingCodes.IdempotencyKeyReused), (reused.Outcome, reused.Code));
        Assert.Null(store.RecordedWith);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.ForReview)]
    public async Task Record_OutsideTheExamination_IsTheWrongStatus(MedicalRequestStage stage)
    {
        var (service, store) = Service(InExamination() with { Stage = stage });

        var result = await Record(service, Fit());

        Assert.Equal((ResultsOutcome.WrongStatus, ResultsCodes.NotInExamination, stage), (result.Outcome, result.Code, result.Status!.Value));
        Assert.Null(store.RecordedWith);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task Record_And_Correct_OnAClosedRequest_AreRequestClosed(MedicalRequestStage stage)
    {
        var (service, store) = Service(ForReview() with { Stage = stage });

        var recorded = await Record(service, Fit());
        var corrected = await Correct(service, Correction() with { MedicalResult = "Unfit", Clearance = "NotCleared" });

        Assert.Equal((ResultsOutcome.WrongStatus, ClosedRequests.Code, stage), (recorded.Outcome, recorded.Code, recorded.Status!.Value));
        Assert.Equal((ResultsOutcome.WrongStatus, ClosedRequests.Code, stage), (corrected.Outcome, corrected.Code, corrected.Status!.Value));
        Assert.Null(store.RecordedWith);
    }

    [Fact]
    public async Task Record_WithAStaleVersion_ThenWithAnUnfinishedTest_IsRefused()
    {
        var (stale, _) = Service(InExamination());
        Assert.Equal(ResultsOutcome.StaleVersion, (await Record(stale, Fit(version: 42))).Outcome);

        var (unfinished, store) = Service(InExamination(procedures: [.. Examined[..3], Examined[3] with { Status = ProcedureStatus.InProgress }]));
        var result = await Record(unfinished, Fit());
        Assert.Equal((ResultsOutcome.TestsUnfinished, ResultsCodes.TestsUnfinished), (result.Outcome, result.Code));
        Assert.Null(store.RecordedWith);
    }

    [Fact]
    public async Task Record_ForAnotherRequestsProcedureOrDocument_IsAConflict()
    {
        var (service, _) = Service(InExamination());

        var procedure = await Record(service, Fit() with { Procedures = [.. TestResults, new(999, "normal", "Cleared")] });
        var document = await Record(service, Fit() with { DocumentIds = [Report, Certificate, 999] });

        Assert.Equal((ResultsOutcome.ProcedureNotOnRequest, ResultsCodes.ProcedureNotOnRequest), (procedure.Outcome, procedure.Code));
        Assert.Equal((ResultsOutcome.DocumentNotOnRequest, ResultsCodes.DocumentNotOnRequest), (document.Outcome, document.Code));
    }

    public static TheoryData<string, ResultsInput, string, string> FieldRules => new()
    {
        { "fit but not cleared", Fit() with { Clearance = "NotCleared", ValidUntil = null }, ResultsFields.Clearance, RequestResultsService.ClearanceInconsistent },
        { "unfit but conditionally cleared", Fit() with { MedicalResult = "Unfit", Clearance = "ConditionallyCleared" }, ResultsFields.Clearance, RequestResultsService.ClearanceInconsistent },
        { "restrictions without a summary", Restricted() with { RestrictionSummary = " " }, ResultsFields.RestrictionSummary, RequestResultsService.RestrictionSummaryRequired },
        { "a summary over 500", Restricted() with { RestrictionSummary = new string('x', 501) }, ResultsFields.RestrictionSummary, RequestResultsService.RestrictionSummaryTooLong },
        { "a summary when fit", Fit() with { RestrictionSummary = "None." }, ResultsFields.RestrictionSummary, RequestResultsService.RestrictionSummaryNotApplicable },
        { "released before check-in", Fit() with { ReleasedAt = CheckedInAt.AddMinutes(-1) }, ResultsFields.ReleasedAt, RequestResultsService.ReleasedBeforeCheckIn },
        { "cleared without Valid Until", Fit() with { ValidUntil = null }, ResultsFields.ValidUntil, RequestResultsService.ValidUntilRequired },
        { "not cleared with Valid Until", Restricted("NotCleared") with { ValidUntil = OneYear }, ResultsFields.ValidUntil, RequestResultsService.ValidUntilNotApplicable },
        { "Valid Until before the release", Fit() with { ValidUntil = new DateOnly(2026, 12, 14) }, ResultsFields.ValidUntil, RequestResultsService.ValidUntilBeforeRelease },
        { "Valid Until past 24 months", Fit() with { ValidUntil = new DateOnly(2028, 12, 16) }, ResultsFields.ValidUntil, "Valid Until can't be later than 2028-12-15 (24 months after the release)." },
        { "a result the kind doesn't have", Fit() with { Procedures = [TestResults[0], new(ChestXray, "negative", "Cleared")] }, ResultsFields.Procedure(1, "resultCode"), RequestResultsService.ResultUnavailable },
        { "a result for the evaluation", Fit() with { Procedures = [.. TestResults, new(Evaluation, "fit-to-work", "Cleared")] }, ResultsFields.Procedure(2, "id"), RequestResultsService.NoResultHere },
        { "a result for a not-required test", Fit() with { Procedures = [.. TestResults, new(DrugTest, "negative", "Cleared")] }, ResultsFields.Procedure(2, "id"), RequestResultsService.NoResultHere },
        { "a completed test without a result", Fit() with { Procedures = [TestResults[0]] }, ResultsFields.Procedures, RequestResultsService.ResultsMissing },
        { "no report", Fit() with { DocumentIds = [Certificate] }, ResultsFields.DocumentIds, RequestResultsService.ReportRequired },
        { "cleared without a certificate", Fit() with { DocumentIds = [Report, Xray] }, ResultsFields.DocumentIds, RequestResultsService.CertificateRequired },
        { "a document twice", Fit() with { DocumentIds = [Report, Report] }, ResultsFields.DocumentIds, RequestResultsService.DocumentTwice },
    };

    [Theory]
    [MemberData(nameof(FieldRules))]
    public async Task Record_BreakingARule_IsAFieldError_AndSavesNothing(string rule, ResultsInput input, string field, string message)
    {
        var (service, store) = Service(InExamination());

        var result = await Record(service, input);

        Assert.True(result.Outcome == ResultsOutcome.Invalid, rule);
        Assert.Contains(message, result.Errors![field]);
        Assert.Null(store.RecordedWith);
    }

    [Fact]
    public async Task Record_ValidUntil_FollowsThePurposesRule_ThenTheClientDefault()
    {
        IReadOnlyList<ValidityRuleFacts> rules = [new(null, 12, 18), new(PurposeId, 6, 6)];
        var (byPurpose, _) = Service(InExamination(), rules: rules);
        var tooLong = await Record(byPurpose, Fit());
        Assert.Contains("Valid Until can't be later than 2027-06-15 (6 months after the release).", tooLong.Errors![ResultsFields.ValidUntil]);
        Assert.Equal(ResultsOutcome.Done, (await Record(byPurpose, Fit() with { ValidUntil = new DateOnly(2027, 6, 15) })).Outcome);

        var (byClient, _) = Service(InExamination(), rules: [new(null, 12, 18)]);
        Assert.Equal(ResultsOutcome.Done, (await Record(byClient, Fit() with { ValidUntil = new DateOnly(2028, 6, 15) })).Outcome);
    }

    /// <summary>The form's time has no seconds: "11:05" is accepted for a check-in at 11:05:42, "11:04" isn't.</summary>
    [Fact]
    public async Task TheRelease_InTheCheckInsMinute_IsTheCheckIn()
    {
        var arrived = CheckedInAt.AddSeconds(42);
        var (service, store) = Service(InExamination() with { CheckedInAt = arrived });
        Assert.Equal(ResultsOutcome.Done, (await Record(service, Fit() with { ReleasedAt = CheckedInAt })).Outcome);
        Assert.Equal(arrived, store.RecordedWith!.Value.Record.ResultsReleasedAt);

        var (correcting, corrected) = Service(ForReview() with { CheckedInAt = arrived });
        Assert.Equal(ResultsOutcome.Done, (await Correct(correcting, Correction() with { ReleasedAt = CheckedInAt })).Outcome);
        Assert.Equal(arrived, corrected.CorrectedWith!.Value.Record.ResultsReleasedAt);

        var (early, saved) = Service(InExamination() with { CheckedInAt = arrived });
        var refused = await Record(early, Fit() with { ReleasedAt = CheckedInAt.AddSeconds(-1) });
        Assert.Equal([RequestResultsService.ReleasedBeforeCheckIn], refused.Errors![ResultsFields.ReleasedAt]);
        Assert.Null(saved.RecordedWith);
    }

    [Fact]
    public async Task Record_TheReleaseDate_IsOnTheClinicsClock()
    {
        // 23:30 UTC on 14 December is 07:30 on the 15th in Manila: Valid Until on the 15th isn't before the release.
        var early = new DateTimeOffset(2026, 12, 14, 23, 30, 0, TimeSpan.Zero);
        var (service, _) = Service(InExamination() with { CheckedInAt = early.AddMinutes(-10) });

        var result = await Record(service, Fit() with { ReleasedAt = early, ValidUntil = new DateOnly(2026, 12, 15) });

        Assert.Equal(ResultsOutcome.Done, result.Outcome);
    }

    [Fact]
    public void ClearanceValidity_Defaults_AndFallsBackTo12And24Months()
    {
        var rule = ClearanceValidity.Resolve([], PurposeId);
        Assert.Equal(ClearanceValidity.Fallback, rule);
        Assert.Equal(new DateOnly(2027, 12, 15), ClearanceValidity.DefaultUntil(new DateOnly(2026, 12, 15), rule));
        Assert.Equal(new DateOnly(2028, 2, 28), ClearanceValidity.MaxUntil(new DateOnly(2026, 2, 28), rule));
    }

    // ---- Corrections (R7) ----

    [Fact]
    public async Task Correct_OnlyTheClearance_MergesTheRecordedValues_AndDropsDetailsTheNewOutcomeHasNot()
    {
        var (service, store) = Service(ForReview());

        var result = await Correct(service, Correction() with { MedicalResult = "Unfit", Clearance = "NotCleared", DocumentIds = [Report] });

        Assert.Equal(ResultsOutcome.Done, result.Outcome);
        var (record, reason, outbox) = store.CorrectedWith!.Value;
        Assert.Equal("data-entry-error", reason);
        Assert.Equal((MedicalResult.Unfit, MedicalClearance.NotCleared, (DateOnly?)null, Released), (record.MedicalResult, record.Clearance, record.ClearanceValidUntil, record.ResultsReleasedAt));
        Assert.Equal([new(PhysicalExam, "normal", ResultStatus.Cleared), new(ChestXray, "normal", ResultStatus.Cleared)], record.Procedures);
        // Ids and the time only: not the outcome, nor that it was a correction.
        Assert.Equal(["clientId", "recordedAt", "recordedBy", "requestId"], System.Text.Json.JsonDocument.Parse(outbox.Payload).RootElement.EnumerateObject().Select(p => p.Name).Order());
    }

    [Fact]
    public async Task Correct_OneTest_KeepsTheOthers()
    {
        var (service, store) = Service(ForReview());

        var result = await Correct(service, Correction("late-result") with { Procedures = [new(ChestXray, "abnormal", "Flagged")] });

        Assert.Equal(ResultsOutcome.Done, result.Outcome);
        Assert.Equal(
            [new(PhysicalExam, "normal", ResultStatus.Cleared), new(ChestXray, "abnormal", ResultStatus.Flagged)],
            store.CorrectedWith!.Value.Record.Procedures.OrderBy(p => p.ProcedureId));
    }

    [Fact]
    public async Task Correct_KeepsARecordedCodeDeactivatedSince()
    {
        var (service, store) = Service(ForReview() with
        {
            Procedures = [.. ForReview().Procedures.Select(p => p.Id == PhysicalExam ? p with { ResultCode = "retired-code" } : p)],
        });

        var result = await Correct(service, Correction() with { ValidUntil = new DateOnly(2027, 6, 15) });

        Assert.Equal(ResultsOutcome.Done, result.Outcome);
        Assert.Contains(new ProcedureResult(PhysicalExam, "retired-code", ResultStatus.Cleared), store.CorrectedWith!.Value.Record.Procedures);
    }

    [Fact]
    public async Task Correct_WithoutAReason_WithAnInactiveOne_OrWithoutAChange_IsRefused()
    {
        var (service, store) = Service(ForReview());

        var missing = await Correct(service, Correction(reason: " ") with { Clearance = "Cleared" });
        var inactive = await Correct(service, Correction(reason: "retired") with { ValidUntil = new DateOnly(2027, 6, 15) });
        var unchanged = await Correct(service, Correction() with { MedicalResult = "FitToWork", Procedures = [TestResults[0]] });

        Assert.Equal(RequestResultsService.CorrectionReasonRequired, missing.Errors![ResultsFields.ReasonCode].Single());
        Assert.Equal(RequestResultsService.CorrectionReasonUnavailable, inactive.Errors![ResultsFields.ReasonCode].Single());
        Assert.Equal(RequestResultsService.NothingToCorrect, unchanged.Errors![ResultsFields.ReasonCode].Single());
        Assert.Null(store.CorrectedWith);
    }

    [Fact]
    public async Task Correct_BeforeResults_IsTheWrongStatus_AndStillChecksTheRules()
    {
        var (early, _) = Service(InExamination());
        var wrong = await Correct(early, Correction() with { Clearance = "Cleared" });
        Assert.Equal((ResultsOutcome.WrongStatus, ResultsCodes.NotForReview), (wrong.Outcome, wrong.Code));

        var (service, _) = Service(ForReview());
        var inconsistent = await Correct(service, Correction() with { Clearance = "NotCleared" });
        Assert.Contains(RequestResultsService.ClearanceInconsistent, inconsistent.Errors![ResultsFields.Clearance]);
    }

    /// <summary>Whichever of the two dates is corrected, the clearance can't end before its release.</summary>
    [Fact]
    public async Task Correct_CantEndTheClearanceBeforeItsRelease()
    {
        var (service, store) = Service(ForReview());
        var movedEarlier = await Correct(service, Correction() with { ValidUntil = new DateOnly(2026, 12, 14) });

        // Only the release is sent; the recorded Valid Until is then the one that is too early.
        var dayBefore = CheckedInAt.AddDays(-1);
        var ended = ForReview() with { CheckedInAt = dayBefore, Recorded = Recorded with { ReleasedAt = dayBefore, ValidUntil = new DateOnly(2026, 12, 14) } };
        var (other, otherStore) = Service(ended);
        var releasedLater = await Correct(other, Correction() with { ReleasedAt = Released });

        Assert.All([movedEarlier, releasedLater], r => Assert.Contains(RequestResultsService.ValidUntilBeforeRelease, r.Errors![ResultsFields.ValidUntil]));
        Assert.Null(store.CorrectedWith);
        Assert.Null(otherStore.CorrectedWith);
    }

    // ---- Result options ----

    [Fact]
    public async Task Options_OfferCodesOnlyForCompletedTests_TheValidityRule_AndTheMatrix()
    {
        var (service, _) = Service(InExamination(), rules: [new(null, 12, 18)]);

        var options = await service.OptionsAsync(RequestId, CancellationToken.None);

        Assert.NotNull(options);
        Assert.Equal(["normal", "abnormal"], options.Procedures.Single(p => p.Id == PhysicalExam).Codes.Select(c => c.Code));
        Assert.Empty(options.Procedures.Single(p => p.Id == DrugTest).Codes);
        Assert.Empty(options.Procedures.Single(p => p.Id == Evaluation).Codes);
        Assert.Equal(new ValidityRuleView(12, 18), options.Validity);
        Assert.Equal(["ConditionallyCleared", "NotCleared"], options.Clearances["FitWithRestrictions"]);
        Assert.Equal(500, options.RestrictionSummaryMaxLength);
        Assert.Contains("\"suggestedStatus\":\"Cleared\"", JsonSerializer.Serialize(options, Web), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Options_WithoutThePermission_AreNotFound()
    {
        var (service, _) = Service(InExamination(), canRecord: false);

        Assert.Null(await service.OptionsAsync(RequestId, CancellationToken.None));
    }

    // ---- Correction options ----

    [Fact]
    public async Task CorrectionOptions_GiveTheRecordedValues_TheirVersion_TheReasons_AndTheRecordingOptions()
    {
        var (service, store) = Service(ForReview(), clinical: true);

        var result = await service.CorrectionOptionsAsync(RequestId, CancellationToken.None);

        Assert.Equal((ResultsOutcome.Done, FakeStore.CrewMemberId), (result.Outcome, result.CrewMemberId));
        Assert.Equal((Clinician, false), store.AskedAs);
        var view = result.View!;
        Assert.Equal((44u, CheckedInAt, Manila), (view.Version, view.CheckedInAt, view.TimeZoneId));
        Assert.Equal(["data-entry-error", "late-result"], view.Reasons.Select(r => r.Code));
        Assert.Equal((MedicalResult.FitToWork, MedicalClearance.Cleared, Released, OneYear),
            (view.Recorded.MedicalResult, view.Recorded.Clearance, view.Recorded.ReleasedAt, view.Recorded.ValidUntil));
        Assert.Equal([Report, Certificate], view.Recorded.DocumentIds);
        // The evaluation isn't a test here: its result is the medical result.
        Assert.Equal([new(PhysicalExam, "normal", "Normal", ResultStatus.Cleared), new(ChestXray, "normal", "Normal", ResultStatus.Cleared)], view.Recorded.Procedures);
        Assert.Equal(["normal", "abnormal"], view.Options.Procedures.Single(p => p.Id == PhysicalExam).Codes.Select(c => c.Code));
        Assert.Contains("\"medicalResult\":\"FitToWork\"", JsonSerializer.Serialize(view, Web), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task CorrectionOptions_NeedRecordingAndClinicalAccess(bool canRecord, bool clinical)
    {
        var (service, store) = Service(ForReview(), canRecord, canApprove: true, clinical: clinical);

        Assert.Equal(ResultsOutcome.Forbidden, (await service.CorrectionOptionsAsync(RequestId, CancellationToken.None)).Outcome);
        Assert.Null(store.AskedAs);
    }

    [Fact]
    public async Task CorrectionOptions_OutsideResultsAndClearance_GiveNoValues()
    {
        async Task<CorrectionOptionsResult> Ask(ResultsState? state) =>
            await Service(state, clinical: true).Service.CorrectionOptionsAsync(RequestId, CancellationToken.None);

        Assert.Equal(new CorrectionOptionsResult(ResultsOutcome.WrongStatus, Code: ResultsCodes.NotForReview, Status: MedicalRequestStage.InProgress), await Ask(InExamination()));
        Assert.Equal(new CorrectionOptionsResult(ResultsOutcome.WrongStatus, Code: ResultsCodes.NotForReview, Status: MedicalRequestStage.ForReview), await Ask(ForReview() with { Recorded = null }));
        Assert.Equal(
            new CorrectionOptionsResult(ResultsOutcome.WrongStatus, Code: ClosedRequests.Code, Status: MedicalRequestStage.Completed),
            await Ask(ForReview() with { Stage = MedicalRequestStage.Completed }));
        Assert.Equal(new CorrectionOptionsResult(ResultsOutcome.NotFound), await Ask(null));
    }

    // ---- Fakes ----

    private sealed class FakeStore(ResultsState? state, IReadOnlyList<ValidityRuleFacts> rules) : IRequestResultsStore, IRequestResultsSession
    {
        public bool Began { get; private set; }

        public (int UserId, bool CanApprove)? AskedAs { get; private set; }

        public Dictionary<Guid, KeyUse> Keys { get; } = [];

        public (ResultsRecord Record, OutboxEvent Outbox)? RecordedWith { get; private set; }

        public (ResultsRecord Record, string Reason, OutboxEvent Outbox)? CorrectedWith { get; private set; }

        public ResultsState State => state!;

        public Task<IRequestResultsSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult<IRequestResultsSession?>(state?.Id == requestId ? this : null);
        }

        public Task<ResultOptionsData?> OptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(state?.Id == requestId
                ? new ResultOptionsData(state.PurposeId, state.Procedures, Codes, rules)
                : null);

        public const int CrewMemberId = 66;

        public Task<CorrectionOptionsData?> CorrectionOptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult(state?.Id == requestId
                ? new CorrectionOptionsData(
                    CrewMemberId, state.Stage, state.Version, state.TimeZoneId, state.CheckedInAt, state.Recorded,
                    new Dictionary<int, string> { [PhysicalExam] = "Normal", [ChestXray] = "Normal" },
                    [new("data-entry-error", "Data entry error"), new("late-result", "Late result")],
                    new ResultOptionsData(state.PurposeId, state.Procedures, Codes, rules))
                : null);
        }

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<IReadOnlyDictionary<ProcedureKind, IReadOnlyList<ResultCodeView>>> ResultCodesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<ProcedureKind, IReadOnlyList<ResultCodeView>>>(Codes);

        public Task<IReadOnlyList<ValidityRuleFacts>> ValidityRulesAsync(CancellationToken cancellationToken) => Task.FromResult(rules);

        public Task<bool> IsActiveCorrectionReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
            Task.FromResult(reasonCode is "data-entry-error" or "late-result");

        public Task<uint> RecordAsync(ResultsRecord record, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            RecordedWith = (record, outbox);
            return Task.FromResult(state!.Version + 1);
        }

        public Task<uint> CorrectAsync(ResultsRecord record, string reasonCode, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            CorrectedWith = (record, reasonCode, outbox);
            return Task.FromResult(state!.Version + 1);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FakePermissions(params string[] granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }
}
