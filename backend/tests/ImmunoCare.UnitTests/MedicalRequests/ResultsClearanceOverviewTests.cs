using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The Results &amp; Clearance Overview (medical-request-detail.md, R3, R6, R10, R11, R12): its layout, what each
/// viewer may see, the stopped SLA, the Next Action per outcome, and that older ForReview requests don't change.
/// </summary>
public sealed class ResultsClearanceOverviewTests
{
    private const int Nurse = 41;
    private const int Clinician = 44;
    private const string Restrictions = "No work at heights; no confined spaces.";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // Checked in on 15 December 2026 at 10:05 Manila; released at 15:00; recorded at 16:00.
    private static readonly DateTimeOffset CheckedInAt = new(2026, 12, 15, 10, 5, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset ReleasedAt = new(2026, 12, 15, 15, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset RecordedAt = ReleasedAt.AddHours(1);
    private static readonly DateTimeOffset Later = new(2027, 1, 20, 9, 0, 0, TimeSpan.FromHours(8));

    private static readonly RequestViewerContext NoAccess = new(false, false, false, false, false, CanUploadDocuments: true);
    private static readonly RequestViewerContext Outcome = NoAccess with { CanViewClearance = true };
    private static readonly RequestViewerContext Clinical = NoAccess with { CanViewClinicalDocuments = true };
    private static readonly RequestViewerContext Both = Clinical with { CanViewClearance = true };

    private static readonly RequestedScheduleData Schedule = new(
        "2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 4, "+63 2 8812 5566", "bookings@wellcare.example");

    private static readonly IReadOnlyList<ScheduledProcedureView> Procedures =
    [
        new(101, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Completed, CheckedInAt.AddMinutes(30),
            Result: new ProcedureResultData("normal", "Normal", ResultStatus.Cleared)),
        new(102, "Chest X-Ray", ProcedureKind.Imaging, false, ProcedureStatus.Completed, CheckedInAt.AddHours(1),
            Result: new ProcedureResultData("abnormal", "Abnormal", ResultStatus.Flagged)),
        new(103, "Drug & Alcohol Test", ProcedureKind.DrugTest, true, ProcedureStatus.NotRequired),
        new(104, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Completed, ReleasedAt,
            Result: new ProcedureResultData("fit-with-restrictions", null, ResultStatus.Flagged)),
    ];

    private const int ReportId = 160;
    private const int CertificateId = 161;

    private static readonly IReadOnlyList<RequestDocumentData> Documents =
    [
        new(31, "passport.pdf", "Passport", "application/pdf", 2048, Submitted.AddMinutes(-20)),
        new(150, "cxr-santos.pdf", "Radiology Report", "application/pdf", 8192, CheckedInAt.AddHours(1), DocumentStage.MedicalExamination, DocumentSensitivity.Clinical),
        new(ReportId, "mer-santos.pdf", "Medical Examination Report", "application/pdf", 9000, ReleasedAt, DocumentStage.MedicalExamination, DocumentSensitivity.Clinical),
        new(CertificateId, "clearance-santos.pdf", "Medical Clearance Certificate", "application/pdf", 3000, ReleasedAt, DocumentStage.ResultsClearance, DocumentSensitivity.Clearance),
    ];

    private static RequestDetailData InExamination() =>
        Data(MedicalRequestStage.InProgress,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer),
            new StatusChangeView(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, OverviewBaseline.Approved.AddHours(3), 23),
            new StatusChangeView(MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, CheckedInAt, Nurse))
        with
        {
            Schedule = Schedule,
            Confirmation = new ScheduleConfirmationData("WC-PEME-2026-10402", OverviewBaseline.Approved.AddHours(3), 23, 0),
            Examination = new ExaminationData(CheckedInAt, Nurse, 3, 3),
        };

    private static RequestDetailData WithResults(
        MedicalResult result = MedicalResult.FitWithRestrictions,
        MedicalClearance clearance = MedicalClearance.ConditionallyCleared,
        DateTimeOffset? recordedAt = null)
    {
        var at = recordedAt ?? RecordedAt;
        return InExamination() with
        {
            Stage = MedicalRequestStage.ForReview,
            History = [.. InExamination().History, new StatusChangeView(MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, at, Clinician)],
            Examination = null,
            Results = new ResultsData(
                result, clearance,
                ClearanceRules.NeedsRestrictionSummary(result) ? Restrictions : null,
                ReleasedAt,
                ClearanceRules.NeedsValidity(clearance) ? new DateOnly(2027, 12, 15) : null,
                at, Clinician,
                ClearanceRules.NeedsCertificate(clearance) ? [ReportId, CertificateId] : [ReportId],
                ClearanceRules.NeedsCertificate(clearance) ? CertificateId : null),
        };
    }

    private static RequestOverviewView Build(RequestDetailData data, RequestViewerContext viewer, DateTimeOffset? now = null)
    {
        var names = new Dictionary<int, string>(Names) { [Nurse] = "Lim, Bea", [Clinician] = "Dr. Tan", [23] = "Cruz, Ana" };
        return OverviewBuilder.Build(new OverviewFacts(
            data, viewer, Calendar, now ?? RecordedAt.AddHours(1), Documents, names, ApproverRoles, [], Procedures));
    }

    private static T Section<T>(RequestOverviewView overview, string type) =>
        (T)overview.Sections.Single(s => s.Type == type).Data;

    private static JsonObject SectionJson(RequestOverviewView overview, string type) =>
        JsonNode.Parse(JsonSerializer.Serialize(overview.Sections.Single(s => s.Type == type).Data, Web))!.AsObject();

    private static string Json(RequestOverviewView overview) => JsonSerializer.Serialize(overview, Web);

    // ---- Layout (R11) ----

    [Fact]
    public void AForReviewRequestWithResults_HasTheResultsClearanceLayout()
    {
        var overview = Build(WithResults(), Both);

        Assert.Equal(OverviewLayouts.ResultsClearance, overview.Layout);
        Assert.Equal(
            [
                OverviewSectionTypes.ResultsClearanceDetails, OverviewSectionTypes.ExaminationResults, OverviewSectionTypes.RequestTimeline,
                OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.StageDocuments, OverviewSectionTypes.NextAction,
            ],
            overview.Sections.Select(s => s.Type));
    }

    [Fact]
    public void AnOlderForReviewRequest_WithoutResults_KeepsItsPageAndNextAction()
    {
        var older = WithResults() with { Results = null };

        var overview = Build(older, AsApprover);

        Assert.Equal(OverviewLayouts.PendingApproval, overview.Layout);
        Assert.Equal(NextActionResolver.ClearanceReview, Section<NextActionView>(overview, OverviewSectionTypes.NextAction).Key);
        Assert.DoesNotContain(overview.Sections, s => s.Type is OverviewSectionTypes.ResultsClearanceDetails or OverviewSectionTypes.ExaminationResults);
    }

    // ---- What each viewer sees (R3) ----

    [Fact]
    public void WithoutOutcomeAccess_OnlyTheClinicAndDatesAreSent_AndTheResultsAreRestricted()
    {
        var overview = Build(WithResults(), NoAccess);

        var details = SectionJson(overview, OverviewSectionTypes.ResultsClearanceDetails);
        Assert.Equal(["clinic", "examDate", "releasedAt", "outcomeRestricted"], details.Select(p => p.Key));
        Assert.Equal("""{"restricted":true}""", SectionJson(overview, OverviewSectionTypes.ExaminationResults).ToJsonString());
        var json = Json(overview);
        foreach (var hidden in new[] { "FitWithRestrictions", "ConditionallyCleared", "heights", "abnormal", "validUntil", "certificateDocumentId", "clearance-santos.pdf" })
        {
            Assert.DoesNotContain(hidden, json, StringComparison.Ordinal);
        }

        Assert.False(overview.ClinicalResultsRead);
    }

    [Fact]
    public void WithViewClearance_TheOutcomeIsSent_ButNotTheRestrictionsOrTheTests()
    {
        var overview = Build(WithResults(), Outcome);

        var details = Section<ResultsClearanceDetailsView>(overview, OverviewSectionTypes.ResultsClearanceDetails);
        Assert.Equal((MedicalResult.FitWithRestrictions, MedicalClearance.ConditionallyCleared), (details.MedicalResult!.Value, details.Clearance!.Value));
        Assert.Equal((new DateOnly(2027, 12, 15), 12, CertificateId), (details.ValidUntil!.Value, details.ValidityMonths!.Value, details.CertificateDocumentId!.Value));
        Assert.True(details.RestrictionsApply);
        Assert.False(details.OutcomeRestricted);
        Assert.Null(details.RestrictionSummary);
        Assert.True(Section<ExaminationResultsSection>(overview, OverviewSectionTypes.ExaminationResults).Restricted);
        Assert.DoesNotContain("heights", Json(overview), StringComparison.Ordinal);
        Assert.False(overview.ClinicalResultsRead);

        // The certificate is readable with view-clearance; the clinical reports aren't.
        var documents = Section<StageDocumentsSection>(overview, OverviewSectionTypes.StageDocuments).Documents;
        Assert.Equal("clearance-santos.pdf", documents.Single(d => d.Id == CertificateId).FileName);
        Assert.Equal(2, documents.Count(d => d.Restricted));
    }

    [Theory]
    [MemberData(nameof(ClinicalViewers))]
    public void WithClinicalAccess_EverythingIsSent_AndTheReadIsFlaggedForTheAccessLog(RequestViewerContext viewer)
    {
        var overview = Build(WithResults(), viewer);

        var details = Section<ResultsClearanceDetailsView>(overview, OverviewSectionTypes.ResultsClearanceDetails);
        Assert.Equal(Restrictions, details.RestrictionSummary);
        Assert.False(details.RestrictionsApply);
        var results = Section<ExaminationResultsSection>(overview, OverviewSectionTypes.ExaminationResults);
        Assert.False(results.Restricted);
        Assert.Equal(
            [("normal", ResultStatus.Cleared), ("abnormal", ResultStatus.Flagged), (null, null), ("fit-with-restrictions", ResultStatus.Flagged)],
            results.Procedures!.Select(p => (p.ResultCode, p.ResultStatus)));
        Assert.True(overview.ClinicalResultsRead);
        Assert.DoesNotContain("clinicalResultsRead", Json(overview), StringComparison.OrdinalIgnoreCase);
    }

    public static TheoryData<RequestViewerContext> ClinicalViewers => new() { Clinical, Both };

    [Fact]
    public void TheResultStatus_IsSentOnlyInTheResultsSection_NeverWithTheProcedures()
    {
        var progress = JsonSerializer.Serialize(Procedures[0], Web);

        Assert.DoesNotContain("normal", progress, StringComparison.Ordinal);
        Assert.DoesNotContain("result", progress, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FitToWork_HasNoRestrictionFlags_AndUnfitHasNoValidityOrCertificate()
    {
        var fit = SectionJson(Build(WithResults(MedicalResult.FitToWork, MedicalClearance.Cleared), Outcome), OverviewSectionTypes.ResultsClearanceDetails);
        Assert.False(fit.ContainsKey("restrictionsApply"));
        Assert.False(fit.ContainsKey("restrictionSummary"));

        var unfit = SectionJson(Build(WithResults(MedicalResult.Unfit, MedicalClearance.NotCleared), Both), OverviewSectionTypes.ResultsClearanceDetails);
        Assert.Equal("NotCleared", unfit["clearance"]!.GetValue<string>());
        Assert.False(unfit.ContainsKey("validUntil"));
        Assert.False(unfit.ContainsKey("certificateDocumentId"));
        Assert.False(unfit.ContainsKey("restrictionSummary"));
    }

    [Fact]
    public void TheLinkedDocuments_AreFinal_AndARestrictedOneDoesntSaySo()
    {
        var full = Section<StageDocumentsSection>(Build(WithResults(), Both), OverviewSectionTypes.StageDocuments).Documents;
        Assert.Equal([ReportId, CertificateId], full.Where(d => d.Final).Select(d => d.Id!.Value));

        var restricted = Section<StageDocumentsSection>(Build(WithResults(), NoAccess), OverviewSectionTypes.StageDocuments).Documents;
        Assert.DoesNotContain(restricted, d => d.Final);
        Assert.Equal(3, restricted.Count(d => d.Restricted));
    }

    // ---- The SLA stops at the recording (R6) ----

    [Fact]
    public void TheSla_StopsWhenTheResultsAreRecorded_AndDoesntMoveAfterwards()
    {
        var soon = Section<SlaTurnaroundView>(Build(WithResults(), Outcome, RecordedAt.AddHours(1)), OverviewSectionTypes.SlaTurnaround);
        var months = Section<SlaTurnaroundView>(Build(WithResults(), Outcome, Later), OverviewSectionTypes.SlaTurnaround);

        Assert.Equal(RecordedAt, soon.StoppedAt);
        Assert.Equal(soon, months);
        Assert.Null(soon.Remaining);
    }

    [Fact]
    public void TheSla_IsMet_WhenRecordedByTheDueDate_AndBreachedAfter()
    {
        // Approved Monday 7 December at 11:30; five working days: due at the end of Monday 14 December.
        var onTime = SlaCalculator.Calculate(new SlaFacts(MedicalRequestStage.ForReview, OverviewBaseline.Approved, Submitted, null, 5,
            new DateTimeOffset(2026, 12, 14, 23, 0, 0, TimeSpan.FromHours(8))), Calendar, Later);
        var late = SlaCalculator.Calculate(new SlaFacts(MedicalRequestStage.ForReview, OverviewBaseline.Approved, Submitted, null, 5, RecordedAt),
            Calendar, Later);

        Assert.Equal((SlaStatus.Met, new DateOnly(2026, 12, 14)), (onTime.Status, onTime.DueDate!.Value));
        Assert.Equal(SlaStatus.Breached, late.Status);
        Assert.Equal(RecordedAt, late.StoppedAt);
        Assert.Null(late.Remaining);
    }

    [Fact]
    public void TheSla_OfACompletedRequestWithResults_StaysAtTheRecording()
    {
        var sla = SlaCalculator.Calculate(
            new SlaFacts(MedicalRequestStage.Completed, OverviewBaseline.Approved, Submitted, Later, 12, RecordedAt), Calendar, Later);
        var older = SlaCalculator.Calculate(
            new SlaFacts(MedicalRequestStage.ForReview, OverviewBaseline.Approved, Submitted, null, 5), Calendar, Later);

        Assert.Equal((SlaStatus.Met, RecordedAt), (sla.Status, sla.StoppedAt!.Value));
        Assert.Equal(SlaStatus.Breached, older.Status);
        Assert.NotNull(older.Remaining);
        Assert.Null(older.StoppedAt);
    }

    // ---- Next Action (R10) ----

    [Theory]
    [InlineData(MedicalResult.FitToWork, MedicalClearance.Cleared, NextActionResolver.ProceedToFitToWork)]
    [InlineData(MedicalResult.FitWithRestrictions, MedicalClearance.ConditionallyCleared, NextActionResolver.ReviewRestrictions)]
    [InlineData(MedicalResult.FitWithRestrictions, MedicalClearance.NotCleared, NextActionResolver.NotCleared)]
    [InlineData(MedicalResult.Unfit, MedicalClearance.NotCleared, NextActionResolver.NotCleared)]
    [InlineData(MedicalResult.PendingFurtherEvaluation, MedicalClearance.Pending, NextActionResolver.FurtherEvaluationRequired)]
    public void TheNextAction_FollowsTheClearance_AndIsNeutralWithoutOutcomeAccess(MedicalResult result, MedicalClearance clearance, string key)
    {
        var data = WithResults(result, clearance);

        Assert.Equal(key, Section<NextActionView>(Build(data, Outcome), OverviewSectionTypes.NextAction).Key);
        var neutral = Section<NextActionView>(Build(data, NoAccess), OverviewSectionTypes.NextAction);
        Assert.Equal((NextActionResolver.ResultsReleased, false), (neutral.Key, neutral.YourTurn));
    }

    [Fact]
    public void FurtherEvaluation_IsTheTurnOfWhoeverCanCreateARequest()
    {
        var data = WithResults(MedicalResult.PendingFurtherEvaluation, MedicalClearance.Pending);

        Assert.True(Section<NextActionView>(Build(data, Outcome with { CanCreate = true }), OverviewSectionTypes.NextAction).YourTurn);
        Assert.False(Section<NextActionView>(Build(data, Outcome), OverviewSectionTypes.NextAction).YourTurn);
    }

    [Fact]
    public void AwaitingTheEvaluation_IsTheTurnOfWhoeverCanRecordResults_WithTheAction()
    {
        var recorder = NoAccess with { CanRecordResults = true };
        var facts = new RequestSchedulingFacts(false, 0, 2, true, CheckedIn: true, HasProceduresToUpdate: true, TestsFinished: true);

        Assert.True(Section<NextActionView>(Build(InExamination(), recorder), OverviewSectionTypes.NextAction).YourTurn);
        Assert.False(Section<NextActionView>(Build(InExamination(), NoAccess), OverviewSectionTypes.NextAction).YourTurn);
        Assert.Contains(RequestAction.RecordResults, RequestActionPolicy.Allowed(MedicalRequestStage.InProgress, recorder, facts));
        Assert.DoesNotContain(RequestAction.RecordResults, RequestActionPolicy.Allowed(MedicalRequestStage.InProgress, recorder, facts with { TestsFinished = false }));
        Assert.DoesNotContain(RequestAction.RecordResults, RequestActionPolicy.Allowed(MedicalRequestStage.ForReview, recorder, facts with { HasResults = true }));
    }

    [Fact]
    public void CorrectResults_IsOffered_ToWhoeverRecordsResultsAndSeesThem_WhileInResultsAndClearance()
    {
        var recorder = Clinical with { CanRecordResults = true };
        var facts = new RequestSchedulingFacts(false, 0, 2, true, HasResults: true, Clearance: MedicalClearance.Cleared);
        bool Offered(MedicalRequestStage stage, RequestViewerContext viewer, RequestSchedulingFacts with) =>
            RequestActionPolicy.Allowed(stage, viewer, with).Contains(RequestAction.CorrectResults);

        Assert.True(Offered(MedicalRequestStage.ForReview, recorder, facts));
        // Any outcome, Pending Further Evaluation too.
        Assert.True(Offered(MedicalRequestStage.ForReview, recorder, facts with { Clearance = MedicalClearance.Pending }));

        Assert.False(Offered(MedicalRequestStage.ForReview, Clinical with { CanApprove = true, CanFinalize = true }, facts));
        Assert.False(Offered(MedicalRequestStage.ForReview, Outcome with { CanRecordResults = true }, facts));
        Assert.False(Offered(MedicalRequestStage.ForReview, recorder.AsReadOnly(), facts));
        Assert.False(Offered(MedicalRequestStage.ForReview, recorder, facts with { HasResults = false, Clearance = null }));
        Assert.All(
            Enum.GetValues<MedicalRequestStage>().Where(stage => stage != MedicalRequestStage.ForReview),
            stage => Assert.False(Offered(stage, recorder, facts)));
    }

    [Fact]
    public void WithResults_UploadsGoToTheResultsClearanceStage()
    {
        Assert.Equal(DocumentStage.ResultsClearance, StageDocumentService.StageOf(MedicalRequestStage.ForReview, false, false, hasResults: true));
        Assert.Null(StageDocumentService.StageOf(MedicalRequestStage.ForReview, false, false, hasResults: false));
    }

    // ---- Validity months ----

    [Theory]
    [InlineData("2026-12-15T15:00:00+08:00", "2027-12-15", 12)]
    [InlineData("2026-12-15T15:00:00+08:00", "2027-06-15", 6)]
    [InlineData("2026-12-15T15:00:00+08:00", "2027-12-14", null)]
    [InlineData("2026-12-14T23:30:00+00:00", "2027-12-15", 12)] // 07:30 on the 15th in Manila
    public void ValidityMonths_AreWholeMonthsOnTheClinicsClock(string released, string until, int? months)
    {
        Assert.Equal(months, OverviewBuilder.ValidityMonths(DateTimeOffset.Parse(released, System.Globalization.CultureInfo.InvariantCulture),
            DateOnly.Parse(until, System.Globalization.CultureInfo.InvariantCulture), "Asia/Manila"));
    }
}
