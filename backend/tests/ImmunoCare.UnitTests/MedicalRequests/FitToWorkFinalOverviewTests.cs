using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The Fit-to-Work / Final Overview and frame (medical-request-detail.md, section 13, F1, F4, F5, F7, F8, F10, F11):
/// the layout, what each viewer may see, the SLA variance, the Next Action per readiness, the allowed actions, and that
/// older Completed requests don't change.
/// </summary>
public sealed class FitToWorkFinalOverviewTests
{
    private const int Nurse = 41;
    private const int Clinician = 44;
    private const int Hr = 52;
    private const string Team = "Planning & Deployment";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // Checked in on 15 December 2026 at 10:05 Manila; released at 15:00; recorded at 16:00; finalized the next morning.
    private static readonly DateTimeOffset CheckedInAt = new(2026, 12, 15, 10, 5, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset ReleasedAt = new(2026, 12, 15, 15, 0, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset RecordedAt = ReleasedAt.AddHours(1);
    private static readonly DateTimeOffset FinalizedAt = new(2026, 12, 16, 9, 30, 0, TimeSpan.FromHours(8));
    private static readonly DateOnly ValidUntil = new(2027, 12, 15);

    private static readonly RequestViewerContext NoAccess = new(false, false, false, false, false, CanUploadDocuments: true);
    private static readonly RequestViewerContext Outcome = NoAccess with { CanViewClearance = true };
    private static readonly RequestViewerContext Clinical = NoAccess with { CanViewClinicalDocuments = true };
    private static readonly RequestViewerContext Finalizer = Outcome with { CanFinalize = true, CanCreate = true, IsCreator = true };

    private static readonly RequestedScheduleData Schedule = new(
        "2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 4, "+63 2 8812 5566", "bookings@wellcare.example");

    private static readonly IReadOnlyList<ScheduledProcedureView> Procedures =
    [
        new(101, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Completed, CheckedInAt.AddMinutes(30),
            Result: new ProcedureResultData("normal", "Normal", ResultStatus.Cleared)),
        new(103, "Drug & Alcohol Test", ProcedureKind.DrugTest, true, ProcedureStatus.NotRequired),
        new(104, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Completed, ReleasedAt,
            Result: new ProcedureResultData("fit-to-work", null, ResultStatus.Cleared)),
    ];

    private const int ReportId = 160;
    private const int CertificateId = 161;
    private const int AssessmentId = 162;

    private static readonly IReadOnlyList<RequestDocumentData> Documents =
    [
        new(31, "passport.pdf", "Passport", "application/pdf", 2048, Submitted.AddMinutes(-20)),
        new(150, "cxr-santos.pdf", "Radiology Report", "application/pdf", 8192, CheckedInAt.AddHours(1), DocumentStage.MedicalExamination, DocumentSensitivity.Clinical),
        new(ReportId, "mer-santos.pdf", "Medical Examination Report", "application/pdf", 9000, ReleasedAt, DocumentStage.MedicalExamination, DocumentSensitivity.Clinical),
        new(CertificateId, "clearance-santos.pdf", "Medical Clearance Certificate", "application/pdf", 3000, ReleasedAt, DocumentStage.ResultsClearance, DocumentSensitivity.Clearance),
        new(AssessmentId, "ftw-santos.pdf", "Fit-to-Work Assessment", "application/pdf", 2500, FinalizedAt.AddHours(-1), DocumentStage.ResultsClearance, DocumentSensitivity.Clearance),
    ];

    private static RequestDetailData ForReview(MedicalClearance clearance = MedicalClearance.Cleared)
    {
        var result = clearance switch
        {
            MedicalClearance.Cleared => MedicalResult.FitToWork,
            MedicalClearance.ConditionallyCleared => MedicalResult.FitWithRestrictions,
            MedicalClearance.NotCleared => MedicalResult.Unfit,
            _ => MedicalResult.PendingFurtherEvaluation,
        };
        return Data(MedicalRequestStage.ForReview,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer),
            new StatusChangeView(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, OverviewBaseline.Approved.AddHours(3), 23),
            new StatusChangeView(MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, CheckedInAt, Nurse),
            new StatusChangeView(MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, RecordedAt, Clinician))
        with
        {
            Schedule = Schedule,
            Confirmation = new ScheduleConfirmationData("WC-PEME-2026-10402", OverviewBaseline.Approved.AddHours(3), 23, 0),
            Results = new ResultsData(
                result, clearance,
                ClearanceRules.NeedsRestrictionSummary(result) ? "No work at heights." : null,
                ReleasedAt,
                ClearanceRules.NeedsValidity(clearance) ? ValidUntil : null,
                RecordedAt, Clinician,
                ClearanceRules.NeedsCertificate(clearance) ? [ReportId, CertificateId] : [ReportId],
                ClearanceRules.NeedsCertificate(clearance) ? CertificateId : null),
        };
    }

    private static RequestDetailData Finalized(MedicalClearance clearance = MedicalClearance.Cleared)
    {
        var data = ForReview(clearance);
        return data with
        {
            Stage = MedicalRequestStage.Completed,
            CompletedAt = FinalizedAt,
            History = [.. data.History, new StatusChangeView(MedicalRequestStage.ForReview, MedicalRequestStage.Completed, FinalizedAt, Hr)],
            Finalization = new FinalizationData(
                FinalizedAt, Hr, "Released to the crewing team.",
                clearance == MedicalClearance.NotCleared ? "Replacement requested" : null, Team),
        };
    }

    private static RequestOverviewView Build(RequestDetailData data, RequestViewerContext viewer, DateTimeOffset? now = null)
    {
        var names = new Dictionary<int, string>(Names) { [Nurse] = "Lim, Bea", [Clinician] = "Dr. Tan", [23] = "Cruz, Ana", [Hr] = "Garcia, Mia" };
        return OverviewBuilder.Build(new OverviewFacts(
            data, viewer, Calendar, now ?? FinalizedAt.AddHours(1), Documents, names, ApproverRoles, [], Procedures));
    }

    private static T Section<T>(RequestOverviewView overview, string type) =>
        (T)overview.Sections.Single(s => s.Type == type).Data;

    private static JsonObject SectionJson(RequestOverviewView overview, string type) =>
        JsonNode.Parse(JsonSerializer.Serialize(overview.Sections.Single(s => s.Type == type).Data, Web))!.AsObject();

    // ---- Layout (F10) ----

    [Fact]
    public void AFinalizedRequest_HasTheFitToWorkFinalLayout()
    {
        var overview = Build(Finalized(), Outcome);

        Assert.Equal(OverviewLayouts.FitToWorkFinal, overview.Layout);
        Assert.Equal(
            [
                OverviewSectionTypes.FinalDetails, OverviewSectionTypes.ExaminationSummary, OverviewSectionTypes.RequestTimeline,
                OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.FinalDocuments, OverviewSectionTypes.NextAction,
            ],
            overview.Sections.Select(s => s.Type));
        Assert.True(OverviewBuilder.NeedsDocuments(OverviewLayouts.Sections[OverviewLayouts.FitToWorkFinal]));
        Assert.True(OverviewBuilder.NeedsProcedures(OverviewLayouts.Sections[OverviewLayouts.FitToWorkFinal]));
    }

    [Fact]
    public void AnOlderCompletedRequest_WithoutAFinalization_KeepsItsPage()
    {
        var older = Finalized() with { Finalization = null, Results = null };

        var overview = Build(older, AsApprover);

        Assert.Equal(OverviewLayouts.PendingApproval, overview.Layout);
        Assert.Equal(NextActionResolver.None, Section<NextActionView>(overview, OverviewSectionTypes.NextAction).Key);
    }

    // ---- What each viewer sees (F8) ----

    [Fact]
    public void WithoutOutcomeAccess_OnlyWhoWhenAndTheTeamAreSent()
    {
        var overview = Build(Finalized(), NoAccess);

        var details = SectionJson(overview, OverviewSectionTypes.FinalDetails);
        Assert.Equal(["finalizedAt", "finalizedBy", "receivingTeam", "closingNote", "outcomeRestricted"], details.Select(p => p.Key));
        Assert.Equal("""{"restricted":true}""", SectionJson(overview, OverviewSectionTypes.ExaminationSummary).ToJsonString());
        var next = Section<NextActionView>(overview, OverviewSectionTypes.NextAction);
        Assert.Equal((NextActionResolver.RequestCompleted, Team, false), (next.Key, next.Params.ReceivingTeam, next.YourTurn));
        var json = JsonSerializer.Serialize(overview, Web);
        foreach (var hidden in new[] { "cleared", "ready-", "validUntil", "certificateDocumentId", "clearance-santos.pdf", "ftw-santos.pdf" })
        {
            Assert.DoesNotContain(hidden, json, StringComparison.Ordinal);
        }

        Assert.False(overview.ClinicalResultsRead);
    }

    [Fact]
    public void WithViewClearance_TheOutcomeAndReadinessAreSent_ButNotTheTests()
    {
        var overview = Build(Finalized(), Outcome);

        var details = Section<FinalDetailsView>(overview, OverviewSectionTypes.FinalDetails);
        Assert.Equal(
            new FinalDetailsView(
                FinalizedAt, "Garcia, Mia", Team, "Released to the crewing team.", "cleared", "PEME (Pre-Employment Medical Examination)",
                ReleasedAt, ValidUntil, 12, "ready-for-onboarding", CertificateId),
            details);
        Assert.Equal("""{"restricted":true}""", SectionJson(overview, OverviewSectionTypes.ExaminationSummary).ToJsonString());
        Assert.DoesNotContain("restrictionSummary", JsonSerializer.Serialize(overview, Web), StringComparison.Ordinal);
    }

    [Fact]
    public void WithClinicalAccess_TheSummaryIsSent_AndTheReadIsFlagged()
    {
        var overview = Build(Finalized(), Clinical);

        var summary = Section<ExaminationResultsSection>(overview, OverviewSectionTypes.ExaminationSummary);
        Assert.Equal(["normal", null, "fit-to-work"], summary.Procedures!.Select(p => p.ResultCode));
        Assert.True(overview.ClinicalResultsRead);
    }

    [Fact]
    public void NotCleared_HasTheDisposition_NoValidityAndNoCertificate()
    {
        var details = Section<FinalDetailsView>(Build(Finalized(MedicalClearance.NotCleared), Outcome), OverviewSectionTypes.FinalDetails);

        Assert.Equal(("not-cleared", "not-ready", "Replacement requested"), (details.FinalStatus, details.Readiness, details.Disposition));
        Assert.Null(details.ValidUntil);
        Assert.Null(details.CertificateDocumentId);
    }

    // ---- Documents (F4) ----

    [Fact]
    public void LinkedDocuments_AndThoseUploadedDuringResultsAndClearance_AreFinal()
    {
        var documents = Section<StageDocumentsSection>(Build(Finalized(), Clinical with { CanViewClearance = true }), OverviewSectionTypes.FinalDocuments).Documents;

        Assert.Equal(
            [(31, false), (150, false), (ReportId, true), (CertificateId, true), (AssessmentId, true)],
            documents.Select(d => (d.Id!.Value, d.Final)));
    }

    [Fact]
    public void InResultsAndClearance_ADocumentUploadedAtThatStage_IsAlsoFinal()
    {
        var documents = Section<StageDocumentsSection>(Build(ForReview(), Outcome with { CanViewClinicalDocuments = true }), OverviewSectionTypes.StageDocuments).Documents;

        Assert.True(documents.Single(d => d.Id == AssessmentId).Final);
    }

    // ---- SLA (F7) ----

    [Fact]
    public void TheFinalLayout_SendsTheVariance_FromTheFrozenTurnaround()
    {
        var sla = Section<SlaTurnaroundView>(Build(Finalized(), Outcome), OverviewSectionTypes.SlaTurnaround);

        // Approved Monday 7 December; due Monday 14 December; recorded Tuesday 15 December: breached, and frozen there.
        Assert.Equal(SlaStatus.Breached, sla.Status);
        Assert.NotNull(sla.ActualDays);
        Assert.Equal(sla.ElapsedDays, sla.ActualDays);
        Assert.Equal(sla.ActualDays - sla.TargetWorkingDays, sla.VarianceDays);
        Assert.Equal(
            (int)Math.Round(Math.Abs(sla.VarianceDays!.Value) / sla.TargetWorkingDays * 100m, MidpointRounding.AwayFromZero),
            sla.VariancePercent);
    }

    [Fact]
    public void TheResultsClearanceLayout_SendsNoVariance()
    {
        var json = SectionJson(Build(ForReview(), Outcome), OverviewSectionTypes.SlaTurnaround);

        Assert.False(json.ContainsKey("actualDays"));
        Assert.False(json.ContainsKey("varianceDays"));
        Assert.False(json.ContainsKey("variancePercent"));
    }

    // ---- Next Action (F5, F11) ----

    [Theory]
    [InlineData(MedicalClearance.Cleared, NextActionResolver.OnboardingDeployment)]
    [InlineData(MedicalClearance.ConditionallyCleared, NextActionResolver.OnboardingWithRestrictions)]
    [InlineData(MedicalClearance.NotCleared, NextActionResolver.ReplacementRequired)]
    public void TheFinalNextAction_FollowsTheReadiness_WithTheTeam(MedicalClearance clearance, string key)
    {
        var next = Section<NextActionView>(Build(Finalized(clearance), Outcome), OverviewSectionTypes.NextAction);

        Assert.Equal((key, Team, false), (next.Key, next.Params.ReceivingTeam, next.YourTurn));
    }

    [Fact]
    public void AnExpiredClearance_AsksForANewRequest_OnTheClientsClock()
    {
        var lastDay = new DateTimeOffset(2027, 12, 15, 23, 30, 0, TimeSpan.FromHours(8));
        var dayAfter = new DateTimeOffset(2027, 12, 16, 0, 30, 0, TimeSpan.FromHours(8));

        var valid = Build(Finalized(), Finalizer, lastDay);
        var expired = Build(Finalized(), Finalizer, dayAfter);

        Assert.Equal(NextActionResolver.OnboardingDeployment, Section<NextActionView>(valid, OverviewSectionTypes.NextAction).Key);
        var next = Section<NextActionView>(expired, OverviewSectionTypes.NextAction);
        Assert.Equal((NextActionResolver.ClearanceExpired, (DateOnly?)ValidUntil, true), (next.Key, next.Params.ValidUntil, next.YourTurn));
        Assert.Equal("expired", Section<FinalDetailsView>(expired, OverviewSectionTypes.FinalDetails).Readiness);
    }

    [Fact]
    public void InResultsAndClearance_TheNextAction_IsTheFinalizersTurn()
    {
        var next = Section<NextActionView>(Build(ForReview(), Finalizer, RecordedAt.AddHours(1)), OverviewSectionTypes.NextAction);
        var other = Section<NextActionView>(Build(ForReview(), Outcome, RecordedAt.AddHours(1)), OverviewSectionTypes.NextAction);

        Assert.Equal((NextActionResolver.ProceedToFitToWork, true), (next.Key, next.YourTurn));
        Assert.False(other.YourTurn);
    }

    // ---- Allowed actions and the frame (F2, F11) ----

    private static string ActionNames(IReadOnlyList<RequestAction> actions) =>
        string.Join(",", actions.Select(a => JsonSerializer.Serialize(a).Trim('"')));

    [Theory]
    [InlineData(MedicalClearance.Cleared, true)]
    [InlineData(MedicalClearance.ConditionallyCleared, true)]
    [InlineData(MedicalClearance.NotCleared, true)]
    [InlineData(MedicalClearance.Pending, false)]
    public void Finalize_IsOffered_ForTheThreeFinalOutcomes_AfterRecordResults(MedicalClearance clearance, bool offered)
    {
        var detail = RequestDetailBuilder.Detail(ForReview(clearance), Finalizer with { CanUploadDocuments = true }, Calendar, RecordedAt.AddHours(1));

        Assert.Equal(offered ? "finalize,upload-document" : "upload-document", ActionNames(detail.AllowedActions));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Finalize_NeedsThePermission_AndTheOutcome(bool canFinalize, bool canViewClearance)
    {
        var viewer = NoAccess with { CanFinalize = canFinalize, CanViewClearance = canViewClearance };

        var detail = RequestDetailBuilder.Detail(ForReview(), viewer, Calendar, RecordedAt.AddHours(1));

        Assert.DoesNotContain(RequestAction.Finalize, detail.AllowedActions);
    }

    [Fact]
    public void ACompletedRequest_OffersNothing_AndIsClosed()
    {
        var everything = new RequestViewerContext(true, false, true, true, true, true, true, true, true, true, true, true);

        var detail = RequestDetailBuilder.Detail(Finalized(), everything, Calendar, FinalizedAt.AddHours(1));

        Assert.Empty(detail.AllowedActions);
        Assert.True(detail.Closed);
        Assert.True(detail.Finalized);
        Assert.Equal(new OutcomeView(MedicalResult.FitToWork, MedicalClearance.Cleared), detail.Outcome);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Rejected, true)]
    [InlineData(MedicalRequestStage.Cancelled, true)]
    [InlineData(MedicalRequestStage.ForReview, false)]
    public void TheFrame_SaysClosed_OnlyForClosedRequests(MedicalRequestStage stage, bool closed)
    {
        var detail = RequestDetailBuilder.Detail(ForReview() with { Stage = stage }, NoAccess, Calendar, RecordedAt.AddHours(1));

        Assert.Equal(closed, detail.Closed);
        Assert.Equal(closed, JsonNode.Parse(JsonSerializer.Serialize(detail, Web))!.AsObject().ContainsKey("closed"));
        Assert.False(JsonNode.Parse(JsonSerializer.Serialize(detail, Web))!.AsObject().ContainsKey("finalized"));
    }

    [Fact]
    public void AnOlderCompletedRequest_IsClosed_ButNotFinalized()
    {
        var older = Finalized() with { Finalization = null };

        var detail = RequestDetailBuilder.Detail(older, NoAccess, Calendar, FinalizedAt.AddHours(1));

        Assert.Equal((true, false), (detail.Closed, detail.Finalized));
    }
}
