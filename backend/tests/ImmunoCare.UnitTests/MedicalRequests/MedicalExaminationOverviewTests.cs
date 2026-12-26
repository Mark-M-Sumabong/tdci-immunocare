using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The Medical Examination Overview, its Next Action, the restricted clinical documents and the examination actions
/// (medical-request-detail.md, M3–M8, M11, M13), and that the Scheduled page doesn't change.
/// </summary>
public sealed class MedicalExaminationOverviewTests
{
    private const int Scheduler = 23;
    private const int Nurse = 41;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset ConfirmedAt = OverviewBaseline.Approved.AddHours(3);

    // The appointment is on 15 December 2026 at 10:15 Manila; checked in at 10:05.
    private static readonly DateTimeOffset CheckedInAt = new(2026, 12, 15, 10, 5, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset OnTheDay = new(2026, 12, 15, 11, 0, 0, TimeSpan.FromHours(8));

    private static readonly RequestViewerContext AsTracker = new(false, false, false, false, false, CanTrackExamination: true, CanUploadDocuments: true);
    private static readonly RequestViewerContext AsClinician = AsTracker with { CanViewClinicalDocuments = true };

    private static readonly RequestedScheduleData Schedule = new(
        "2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 4, "+63 2 8812 5566", "bookings@wellcare.example");

    private static readonly IReadOnlyList<ScheduledProcedureView> Procedures =
    [
        new(101, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Completed, CheckedInAt.AddMinutes(30)),
        new(102, "Chest X-Ray", ProcedureKind.Imaging, false, ProcedureStatus.InProgress),
        new(103, "Drug & Alcohol Test", ProcedureKind.DrugTest, true, ProcedureStatus.Waived, WaiveReason: "Done within 30 days"),
        new(104, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Pending),
    ];

    private static readonly IReadOnlyList<RequestDocumentData> Documents =
    [
        new(31, "passport.pdf", "Passport", "application/pdf", 2048, Submitted.AddMinutes(-20)),
        new(140, "confirmation.pdf", "Appointment Confirmation", "application/pdf", 4096, ConfirmedAt.AddMinutes(-5), DocumentStage.ClinicScheduling),
        new(150, "cxr-santos.pdf", "Radiology Report", "application/pdf", 8192, CheckedInAt.AddHours(1), DocumentStage.MedicalExamination, DocumentSensitivity.Clinical),
    ];

    private static RequestDetailData Confirmed() =>
        Data(MedicalRequestStage.Scheduled,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer),
            new StatusChangeView(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, ConfirmedAt, Scheduler))
        with
        {
            Schedule = Schedule,
            Confirmation = new ScheduleConfirmationData("WC-PEME-2026-10402", ConfirmedAt, Scheduler, 0),
        };

    private static RequestDetailData CheckedIn(int toUpdate = 3, int finished = 2) =>
        Confirmed() with
        {
            Stage = MedicalRequestStage.InProgress,
            History = [.. Confirmed().History, new StatusChangeView(MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, CheckedInAt, Nurse)],
            Examination = new ExaminationData(CheckedInAt, Nurse, toUpdate, finished),
        };

    private static RequestOverviewView Build(
        RequestDetailData data, RequestViewerContext viewer, IReadOnlyList<ScheduledProcedureView>? procedures = null, DateTimeOffset? now = null)
    {
        var names = new Dictionary<int, string>(Names) { [Scheduler] = "Cruz, Ana", [Nurse] = "Lim, Bea" };
        return OverviewBuilder.Build(new OverviewFacts(
            data, viewer, Calendar, now ?? OnTheDay, Documents, names, ApproverRoles, [], procedures ?? Procedures));
    }

    private static T Section<T>(RequestOverviewView overview, string type) =>
        (T)overview.Sections.Single(s => s.Type == type).Data;

    private static JsonNode SectionJson(RequestOverviewView overview, string type) =>
        JsonNode.Parse(JsonSerializer.Serialize(overview.Sections.Single(s => s.Type == type).Data, Web))!;

    // ---- Layout (M11, section 11.3) ----

    [Fact]
    public void ACheckedInRequest_HasTheMedicalExaminationLayout()
    {
        var overview = Build(CheckedIn(), AsTracker);

        Assert.Equal(OverviewLayouts.InProgress, overview.Layout);
        Assert.Equal(
            [
                OverviewSectionTypes.ClinicScheduleDetails, OverviewSectionTypes.ExaminationProgress, OverviewSectionTypes.RequestTimeline,
                OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.StageDocuments, OverviewSectionTypes.NextAction,
            ],
            overview.Sections.Select(s => s.Type));
        Assert.True(OverviewBuilder.NeedsProcedures(OverviewLayouts.Sections[OverviewLayouts.InProgress]));
        Assert.True(OverviewBuilder.NeedsDocuments(OverviewLayouts.Sections[OverviewLayouts.InProgress]));
    }

    [Theory]
    [InlineData(MedicalRequestStage.InProgress, true, false, OverviewLayouts.PendingApproval)]
    [InlineData(MedicalRequestStage.InProgress, true, true, OverviewLayouts.InProgress)]
    [InlineData(MedicalRequestStage.Scheduled, true, true, OverviewLayouts.Scheduled)]
    public void TheLayout_NeedsACheckInRecord(MedicalRequestStage stage, bool confirmed, bool checkedIn, string layout) =>
        Assert.Equal(layout, OverviewLayouts.For(stage, confirmed, checkedIn));

    [Fact]
    public void AnOlderInProgressRequest_WithoutACheckIn_KeepsItsPageAndNextAction()
    {
        var older = Confirmed() with { Stage = MedicalRequestStage.InProgress, Confirmation = null };
        var before = OverviewBuilder.Build(new OverviewFacts(older, AsApprover, Calendar, Now, [Documents[0]], Names, ApproverRoles, []));

        var after = OverviewBuilder.Build(new OverviewFacts(older, AsClinician, Calendar, Now, [Documents[0]], Names, ApproverRoles, []));

        Assert.Equal(OverviewLayouts.PendingApproval, after.Layout);
        Assert.Equal(JsonSerializer.Serialize(before, Web), JsonSerializer.Serialize(after, Web));
        Assert.Equal(NextActionResolver.AwaitingResults, Section<NextActionView>(after, OverviewSectionTypes.NextAction).Key);
    }

    // ---- Sections ----

    [Fact]
    public void ClinicScheduleDetails_GainsTheCheckIn_OnlyOnceCheckedIn()
    {
        var details = Section<ClinicScheduleDetailsView>(Build(CheckedIn(), AsTracker), OverviewSectionTypes.ClinicScheduleDetails);
        Assert.Equal((CheckedInAt, "Lim, Bea"), (details.CheckedInAt, details.CheckedInBy));

        var scheduled = SectionJson(Build(Confirmed(), AsTracker), OverviewSectionTypes.ClinicScheduleDetails).AsObject();
        Assert.False(scheduled.ContainsKey("checkedInAt"));
        Assert.False(scheduled.ContainsKey("checkedInBy"));
    }

    [Fact]
    public void ExaminationProgress_IsEveryProcedure_AndTheFinishedTests_WithoutTheEvaluation()
    {
        var progress = Section<ExaminationProgressSection>(Build(CheckedIn(), AsTracker), OverviewSectionTypes.ExaminationProgress);

        Assert.Equal([101, 102, 103, 104], progress.Procedures.Select(p => p.Id));
        Assert.Equal((2, 3), (progress.Done, progress.Total));
    }

    [Fact]
    public void ExaminationProgress_SendsTheCompletedTimeAndWaiveReason_OnlyWhereTheyApply()
    {
        var procedures = SectionJson(Build(CheckedIn(), AsTracker), OverviewSectionTypes.ExaminationProgress)["procedures"]!.AsArray();

        Assert.Equal("Completed", (string)procedures[0]!["status"]!);
        Assert.True(procedures[0]!.AsObject().ContainsKey("completedAt"));
        Assert.False(procedures[1]!.AsObject().ContainsKey("completedAt"));
        Assert.False(procedures[1]!.AsObject().ContainsKey("waiveReason"));
        Assert.Equal("Done within 30 days", (string)procedures[2]!["waiveReason"]!);
    }

    [Fact]
    public void ExaminationProgress_IsEmpty_WithoutAPackage()
    {
        var progress = Section<ExaminationProgressSection>(Build(CheckedIn(0, 0), AsTracker, []), OverviewSectionTypes.ExaminationProgress);

        Assert.Empty(progress.Procedures);
        Assert.Equal((0, 0), (progress.Done, progress.Total));
    }

    // ---- Clinical documents (M6) ----

    [Fact]
    public void AClinicalStageDocument_IsARestrictedRow_WithoutItsDetails_ForSomeoneWithoutThePermission()
    {
        var documents = SectionJson(Build(CheckedIn(), AsTracker), OverviewSectionTypes.StageDocuments)["documents"]!.AsArray();
        var restricted = documents.Single(d => (string)d!["stage"]! == DocumentStage.MedicalExamination)!.AsObject();

        Assert.True((bool)restricted["restricted"]!);
        Assert.Equal("Radiology Report", (string)restricted["documentType"]!);
        foreach (var hidden in new[] { "id", "fileName", "contentType", "sizeBytes" })
        {
            Assert.False(restricted.ContainsKey(hidden), hidden);
        }

        Assert.DoesNotContain("cxr-santos", documents.ToJsonString());
        Assert.False(documents[0]!.AsObject().ContainsKey("restricted"));
    }

    [Fact]
    public void AClinicalStageDocument_IsShownInFull_WithThePermission()
    {
        var documents = Section<StageDocumentsSection>(Build(CheckedIn(), AsClinician), OverviewSectionTypes.StageDocuments).Documents;

        var report = documents.Single(d => d.Stage == DocumentStage.MedicalExamination);
        Assert.Equal((150, "cxr-santos.pdf", false), (report.Id, report.FileName, report.Restricted));
    }

    [Fact]
    public void InitialDocuments_LeavesOutAClinicalDocument_TheViewerCantRead()
    {
        var clinical = new RequestDocumentData(32, "old-labs.pdf", "Laboratory Results", "application/pdf", 1024, Submitted.AddMinutes(-10),
            Sensitivity: DocumentSensitivity.Clinical);
        var data = Data(MedicalRequestStage.PendingApproval);

        IReadOnlyList<int> Shown(RequestViewerContext viewer) => Section<InitialDocumentsSection>(
                OverviewBuilder.Build(new OverviewFacts(data, viewer, Calendar, Now, [Documents[0], clinical], Names, ApproverRoles, [])),
                OverviewSectionTypes.InitialDocuments)
            .Documents.Select(d => d.Id).ToList();

        Assert.Equal([31], Shown(AsApprover));
        Assert.Equal([31, 32], Shown(AsApprover with { CanViewClinicalDocuments = true }));
    }

    // ---- Next Action (M7, M8) ----

    [Fact]
    public void WhileTestsAreOpen_TheNextAction_IsTheProgressAtTheClinic_AndTheTrackersTurn()
    {
        var next = Section<NextActionView>(Build(CheckedIn(), AsTracker), OverviewSectionTypes.NextAction);

        Assert.Equal(NextActionResolver.ExaminationInProgress, next.Key);
        Assert.Equal((2, 3, "HealthFirst Medical Center"), (next.Params.Done, next.Params.Total, next.Params.ClinicName));
        Assert.True(next.YourTurn);
        Assert.False(Section<NextActionView>(Build(CheckedIn(), AsApprover), OverviewSectionTypes.NextAction).YourTurn);
    }

    [Fact]
    public void OnceEveryTestIsFinished_TheNextAction_IsTheClinicianEvaluation()
    {
        var next = Section<NextActionView>(Build(CheckedIn(3, 3), AsTracker), OverviewSectionTypes.NextAction);

        Assert.Equal(NextActionResolver.AwaitingClinicianEvaluation, next.Key);
        Assert.Equal(ApproverRoles, next.Params.ApproverRoles);
        Assert.False(next.YourTurn);
    }

    [Fact]
    public void WithoutAPackage_CheckInGoesStraightToTheClinicianEvaluation()
    {
        var overview = Build(CheckedIn(0, 0), AsTracker, []);

        Assert.Equal(NextActionResolver.AwaitingClinicianEvaluation, Section<NextActionView>(overview, OverviewSectionTypes.NextAction).Key);
    }

    [Fact]
    public void TheDoneAndTotal_AreOnlySent_ForTheProgress()
    {
        var progress = SectionJson(Build(CheckedIn(), AsTracker), OverviewSectionTypes.NextAction)["params"]!.AsObject();
        var scheduled = SectionJson(Build(Confirmed(), AsTracker), OverviewSectionTypes.NextAction)["params"]!.AsObject();

        Assert.Equal((2, 3), ((int)progress["done"]!, (int)progress["total"]!));
        Assert.False(scheduled.ContainsKey("done"));
        Assert.False(scheduled.ContainsKey("total"));
    }

    [Fact]
    public void ProceedToExamination_IsTheTrackersTurn_OnlyOnTheAppointmentDay()
    {
        NextActionView Next(DateTimeOffset now) => Section<NextActionView>(Build(Confirmed(), AsTracker, now: now), OverviewSectionTypes.NextAction);

        Assert.Equal(NextActionResolver.ProceedToExamination, Next(OnTheDay).Key);
        Assert.True(Next(OnTheDay).YourTurn);
        Assert.False(Next(Now).YourTurn);
    }

    // ---- Allowed actions (M13) ----

    private static RequestSchedulingFacts Facts(bool confirmed = true, bool dayReached = true, bool checkedIn = false, bool toUpdate = true) =>
        new(confirmed, 0, 3, dayReached, checkedIn, toUpdate, HasAppointment: true);

    // A tracker who neither owns the request nor approves gets no Cancel.
    [Fact]
    public void CheckIn_IsOffered_OnTheAppointmentDay_ToSomeoneWhoTracksTheExamination()
    {
        Assert.Equal("checkin,uploaddocument", ActionNames(RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsTracker, Facts())));
        Assert.DoesNotContain(RequestAction.CheckIn, RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsTracker, Facts(dayReached: false)));
        Assert.DoesNotContain(RequestAction.CheckIn, RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsTracker, Facts(confirmed: false)));
        Assert.DoesNotContain(RequestAction.CheckIn, RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsApprover, Facts()));
    }

    [Fact]
    public void CheckIn_ComesBeforeReschedule_InTheHeadersOrder()
    {
        var both = AsTracker with { CanRequestReschedule = true };

        Assert.Equal("checkin,reschedule,uploaddocument",
            ActionNames(RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, both, Facts())));
    }

    [Fact]
    public void UpdateProgress_IsOffered_OnceCheckedIn_WithProceduresToUpdate()
    {
        // The examination has started, so the requester can no longer cancel.
        Assert.Equal("", ActionNames(RequestActionPolicy.Allowed(MedicalRequestStage.InProgress, AsRequester, Facts(confirmed: false, checkedIn: true))));

        var facts = Facts(confirmed: false, checkedIn: true);

        Assert.Equal("updateprogress,uploaddocument", ActionNames(RequestActionPolicy.Allowed(MedicalRequestStage.InProgress, AsTracker, facts)));
        Assert.DoesNotContain(RequestAction.UpdateProgress, RequestActionPolicy.Allowed(MedicalRequestStage.InProgress, AsTracker, facts with { HasProceduresToUpdate = false }));
        Assert.DoesNotContain(RequestAction.UpdateProgress, RequestActionPolicy.Allowed(MedicalRequestStage.InProgress, AsTracker, facts with { CheckedIn = false }));
        Assert.DoesNotContain(RequestAction.UpdateProgress, RequestActionPolicy.Allowed(MedicalRequestStage.InProgress, AsApprover, facts));
    }

    [Fact]
    public void AnOlderInProgressRequest_TakesNoDocuments_AndOffersNoExaminationActions() =>
        Assert.Equal("", ActionNames(RequestActionPolicy.Allowed(MedicalRequestStage.InProgress, AsTracker, Facts(confirmed: false))));

    [Theory]
    [InlineData(MedicalRequestStage.InProgress, false, true, DocumentStage.MedicalExamination)]
    [InlineData(MedicalRequestStage.InProgress, false, false, null)]
    [InlineData(MedicalRequestStage.Scheduled, true, false, DocumentStage.ClinicScheduling)]
    public void TheUploadStage_IsMedicalExamination_OnceCheckedIn(MedicalRequestStage stage, bool confirmed, bool checkedIn, string? expected) =>
        Assert.Equal(expected, StageDocumentService.StageOf(stage, confirmed, checkedIn));

    [Fact]
    public void TheActions_AreSentWithTheirApiNames() =>
        Assert.Equal("[\"check-in\",\"update-progress\"]", JsonSerializer.Serialize(new[] { RequestAction.CheckIn, RequestAction.UpdateProgress }, Web));

    [Fact]
    public void TheFrame_WorksOutTheExaminationFacts()
    {
        var facts = RequestDetailBuilder.Scheduling(CheckedIn(), OnTheDay, 3);
        Assert.Equal((false, true, true), (facts.Confirmed, facts.CheckedIn, facts.HasProceduresToUpdate));

        Assert.False(RequestDetailBuilder.Scheduling(CheckedIn(0, 0), OnTheDay, 3).HasProceduresToUpdate);
        Assert.False(RequestDetailBuilder.Scheduling(Confirmed(), OnTheDay, 3).CheckedIn);
    }

    [Fact]
    public void TheFrame_OffersCheckIn_ThenUpdateProgress()
    {
        Assert.Equal([RequestAction.CheckIn, RequestAction.UploadDocument],
            RequestDetailBuilder.Detail(Confirmed(), AsTracker, Calendar, OnTheDay).AllowedActions);
        Assert.Equal([RequestAction.UpdateProgress, RequestAction.UploadDocument],
            RequestDetailBuilder.Detail(CheckedIn(), AsTracker, Calendar, OnTheDay).AllowedActions);
    }

    private static string ActionNames(IEnumerable<RequestAction> actions) => string.Join(',', actions.Select(a => a.ToString().ToLowerInvariant()));
}
