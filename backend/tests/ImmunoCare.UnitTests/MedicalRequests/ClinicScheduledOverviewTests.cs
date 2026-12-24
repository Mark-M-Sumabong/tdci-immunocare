using System.Text.Json;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The Clinic Scheduled Overview, its Next Action and the scheduling actions (medical-request-detail.md, S4, S7, S8,
/// S10, S12, 10.4–10.5), and that the earlier pages don't change.
/// </summary>
public sealed class ClinicScheduledOverviewTests
{
    private const int Scheduler = 23;
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);
    private static readonly DateTimeOffset ConfirmedAt = OverviewBaseline.Approved.AddHours(3);

    private static readonly RequestViewerContext AsScheduler = new(false, false, false, true, false, CanSchedule: true, CanUploadDocuments: true, CanRequestReschedule: true);
    private static readonly RequestViewerContext AsRequesterWhoSchedules = AsRequester with { CanSchedule = true, CanUploadDocuments = true };

    private static readonly IReadOnlyList<RequestDocumentData> Documents =
    [
        new(31, "passport.pdf", "Passport", "application/pdf", 2048, Submitted.AddMinutes(-20)),
        new(140, "confirmation.pdf", "Appointment Confirmation", "application/pdf", 4096, ConfirmedAt.AddMinutes(-5), DocumentStage.ClinicScheduling),
    ];

    private static readonly IReadOnlyList<ScheduledProcedureView> Procedures =
    [
        new(1, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Scheduled),
        new(6, "Drug & Alcohol Test", ProcedureKind.DrugTest, true, ProcedureStatus.Scheduled),
        new(7, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Pending),
    ];

    private static readonly RequestedScheduleData Schedule = new(
        "2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 4, "+63 2 8812 5566", "bookings@wellcare.example");

    private static RequestDetailData Approved() =>
        Data(MedicalRequestStage.Approved,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer))
        with { Schedule = Schedule };

    private static RequestDetailData Confirmed(int rescheduled = 0) =>
        Data(MedicalRequestStage.Scheduled,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer),
            new StatusChangeView(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, ConfirmedAt, Scheduler))
        with
        {
            Schedule = Schedule,
            Confirmation = new ScheduleConfirmationData("WC-PEME-2026-10402", ConfirmedAt, Scheduler, rescheduled),
        };

    private static RequestOverviewView Build(
        RequestDetailData data, RequestViewerContext viewer, IReadOnlyList<RequestDocumentData>? documents = null,
        IReadOnlyList<ScheduledProcedureView>? procedures = null)
    {
        var names = new Dictionary<int, string>(Names) { [Scheduler] = "Cruz, Ana" };
        return OverviewBuilder.Build(new OverviewFacts(
            data, viewer, Calendar, Now, documents ?? Documents, names, ApproverRoles, [], procedures ?? Procedures));
    }

    private static T Section<T>(RequestOverviewView overview, string type) =>
        (T)overview.Sections.Single(s => s.Type == type).Data;

    // ---- Layout (10.5, S10) ----

    [Fact]
    public void AConfirmedSchedule_HasTheClinicScheduledLayout()
    {
        var overview = Build(Confirmed(), AsRequester);

        Assert.Equal(OverviewLayouts.Scheduled, overview.Layout);
        Assert.Equal(
            [
                OverviewSectionTypes.ClinicScheduleDetails, OverviewSectionTypes.ScheduledProcedures, OverviewSectionTypes.RequestTimeline,
                OverviewSectionTypes.SlaTurnaround, OverviewSectionTypes.StageDocuments, OverviewSectionTypes.NextAction,
            ],
            overview.Sections.Select(s => s.Type));
        Assert.True(OverviewBuilder.NeedsProcedures(OverviewLayouts.Scheduled));
        Assert.True(OverviewBuilder.NeedsDocuments(OverviewLayouts.Scheduled));
    }

    [Fact]
    public void AnOlderScheduledRequest_WithoutAConfirmation_KeepsItsPage_EvenForSomeoneWhoSchedules()
    {
        var older = Data(MedicalRequestStage.Scheduled,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer),
            new StatusChangeView(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, ConfirmedAt, MedicalOfficer));
        var before = OverviewBuilder.Build(new OverviewFacts(older, AsApprover, Calendar, Now, [Documents[0]], Names, ApproverRoles, []));

        var after = Build(older, AsScheduler, [Documents[0]]);

        Assert.Equal(OverviewLayouts.PendingApproval, after.Layout);
        Assert.Equal(JsonSerializer.Serialize(before, Web), JsonSerializer.Serialize(after, Web));
        Assert.Equal(NextActionResolver.ExaminationScheduled, Section<NextActionView>(after, OverviewSectionTypes.NextAction).Key);
        Assert.False(OverviewBuilder.NeedsProcedures(OverviewLayouts.PendingApproval));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Scheduled, false, OverviewLayouts.PendingApproval)]
    [InlineData(MedicalRequestStage.Scheduled, true, OverviewLayouts.Scheduled)]
    [InlineData(MedicalRequestStage.Approved, true, OverviewLayouts.Approved)]
    [InlineData(MedicalRequestStage.InProgress, true, OverviewLayouts.PendingApproval)]
    public void TheLayout_FollowsTheStatusAndTheConfirmation(MedicalRequestStage stage, bool confirmed, string layout) =>
        Assert.Equal(layout, OverviewLayouts.For(stage, confirmed));

    // ---- Sections (10.4) ----

    [Fact]
    public void ClinicScheduleDetails_IsTheConfirmedSlotClinicContactPurposeCoverageAndReference()
    {
        var details = Section<ClinicScheduleDetailsView>(Build(Confirmed(rescheduled: 1), AsRequester), OverviewSectionTypes.ClinicScheduleDetails);

        Assert.Equal(
            new ClinicContactView(4, "HealthFirst Medical Center", "2206 Taft Ave.", "Pasay City", "+63 2 8812 5566", "bookings@wellcare.example"),
            details.Clinic);
        Assert.Equal(
            (new DateOnly(2026, 12, 15), "10:15", "Asia/Manila", "PEME (Pre-Employment Medical Examination)", "WC-PEME-2026-10402", ConfirmedAt, "Cruz, Ana", 1),
            (details.AppointmentDate!.Value, details.AppointmentStartTime, details.TimeZoneId, details.Purpose, details.ReferenceNumber,
                details.ConfirmedAt!.Value, details.ConfirmedBy, details.RescheduleCount));
        Assert.Equal(new CoverageView(CoverageType.PartiallyCovered, 60), details.Coverage);
    }

    [Fact]
    public void ClinicScheduleDetails_IsSentWithTheContractsNames()
    {
        var json = JsonSerializer.SerializeToNode(Build(Confirmed(), AsRequester), Web)!["sections"]![0]!;

        Assert.Equal("clinicScheduleDetails", json["type"]!.GetValue<string>());
        var data = json["data"]!;
        Assert.Equal("bookings@wellcare.example", data["clinic"]!["email"]!.GetValue<string>());
        Assert.Equal("2026-12-15", data["appointmentDate"]!.GetValue<string>());
        Assert.Equal("10:15", data["appointmentStartTime"]!.GetValue<string>());
        Assert.Equal("WC-PEME-2026-10402", data["referenceNumber"]!.GetValue<string>());
        Assert.Equal(0, data["rescheduleCount"]!.GetValue<int>());
    }

    [Fact]
    public void ScheduledProcedures_AreTheRequestsOwn_WithKindAndStatusByName()
    {
        var overview = Build(Confirmed(), AsRequester);
        var json = JsonSerializer.SerializeToNode(overview, Web)!["sections"]![1]!["data"]!["procedures"]!;

        Assert.Equal(Procedures, Section<ScheduledProceduresSection>(overview, OverviewSectionTypes.ScheduledProcedures).Procedures);
        Assert.Equal(("DrugTest", true, "Scheduled"), (json[1]!["kind"]!.GetValue<string>(), json[1]!["conditional"]!.GetValue<bool>(), json[1]!["status"]!.GetValue<string>()));
        Assert.Equal("Pending", json[2]!["status"]!.GetValue<string>());
    }

    [Fact]
    public void WithoutAPackage_ThereAreNoProcedures() =>
        Assert.Empty(Section<ScheduledProceduresSection>(Build(Confirmed(), AsRequester, procedures: []), OverviewSectionTypes.ScheduledProcedures).Procedures);

    [Fact]
    public void StageDocuments_CarryTheirOwnStage_OnTheApprovedAndScheduledPages()
    {
        foreach (var data in new[] { Approved(), Confirmed() })
        {
            var documents = Section<StageDocumentsSection>(Build(data, AsRequester), OverviewSectionTypes.StageDocuments).Documents;
            Assert.Equal([DocumentStage.RequestCreation, DocumentStage.ClinicScheduling], documents.Select(d => d.Stage));
        }
    }

    [Fact]
    public void InitialDocuments_AreOnlyThoseFromRequestCreation()
    {
        var cancelled = Data(MedicalRequestStage.Cancelled);

        var documents = Section<InitialDocumentsSection>(Build(cancelled, AsRequester), OverviewSectionTypes.InitialDocuments).Documents;

        Assert.Equal([31], documents.Select(d => d.Id));
    }

    // ---- Next Action (S12) ----

    [Fact]
    public void AConfirmedSchedule_ProceedsToTheExamination_AtTheClinicOnItsDateAndTime()
    {
        var next = Section<NextActionView>(Build(Confirmed(), AsScheduler), OverviewSectionTypes.NextAction);

        Assert.Equal(NextActionResolver.ProceedToExamination, next.Key);
        Assert.Equal(
            ("PEME (Pre-Employment Medical Examination)", "HealthFirst Medical Center", new DateOnly(2026, 12, 15), "10:15"),
            (next.Params.Purpose, next.Params.ClinicName, next.Params.AppointmentDate!.Value, next.Params.StartTime));
        Assert.False(next.YourTurn);
    }

    [Fact]
    public void AnApprovedRequest_IsTheTurnOfWhoeverCanSchedule()
    {
        var scheduler = Section<NextActionView>(Build(Approved(), AsScheduler), OverviewSectionTypes.NextAction);
        var approver = Section<NextActionView>(Build(Approved(), AsApprover), OverviewSectionTypes.NextAction);

        Assert.Equal((NextActionResolver.AwaitingClinicScheduling, true), (scheduler.Key, scheduler.YourTurn));
        Assert.False(approver.YourTurn);
    }

    [Fact]
    public void TheNewParams_AreLeftOutOfOtherNextActions()
    {
        var json = JsonSerializer.SerializeToNode(Section<NextActionView>(Build(Approved(), AsApprover), OverviewSectionTypes.NextAction), Web)!;

        Assert.False(json["params"]!.AsObject().ContainsKey("purpose"));
        Assert.False(json["params"]!.AsObject().ContainsKey("startTime"));
    }

    // ---- Allowed actions (S12) ----

    private static RequestSchedulingFacts Facts(bool confirmed = true, int count = 0, bool dayReached = false) => new(confirmed, count, 3, dayReached, HasAppointment: true);

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, false, "approve,reject,cancel")]
    [InlineData(MedicalRequestStage.Approved, false, "confirmschedule,reschedule,uploaddocument,cancel")]
    [InlineData(MedicalRequestStage.Scheduled, true, "reschedule,uploaddocument,cancel")]
    [InlineData(MedicalRequestStage.Scheduled, false, "cancel")]
    [InlineData(MedicalRequestStage.InProgress, true, "")]
    [InlineData(MedicalRequestStage.Rejected, false, "")]
    [InlineData(MedicalRequestStage.Cancelled, true, "")]
    public void ASchedulerWhoUploads_GetsTheSchedulingActions_InTheHeadersOrder(MedicalRequestStage stage, bool confirmed, string expected) =>
        Assert.Equal(expected, ActionNames(RequestActionPolicy.Allowed(stage, AsScheduler, Facts(confirmed))));

    [Fact]
    public void TheRequester_WhoMaySchedule_GetsTheSameSchedulingActions_ButStillNoEditAfterApproval() =>
        Assert.Equal("confirmschedule,uploaddocument,cancel",
            ActionNames(RequestActionPolicy.Allowed(MedicalRequestStage.Approved, AsRequesterWhoSchedules, Facts(false))));

    [Fact]
    public void WithoutThePermissions_TheSchedulingActionsAreNeverOffered()
    {
        Assert.Equal("cancel", ActionNames(RequestActionPolicy.Allowed(MedicalRequestStage.Approved, AsApprover, Facts(false))));
        Assert.Equal("cancel", ActionNames(RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsApprover, Facts())));
    }

    [Fact]
    public void Reschedule_IsOfferedOnlyUnderTheLimit_AndStillAfterAMissedAppointment()
    {
        Assert.Contains(RequestAction.Reschedule, RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsScheduler, Facts(count: 2)));
        Assert.DoesNotContain(RequestAction.Reschedule, RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsScheduler, Facts(count: 3)));

        // Nothing to move, or another change waits for approval.
        Assert.DoesNotContain(RequestAction.Reschedule, RequestActionPolicy.Allowed(MedicalRequestStage.Approved, AsScheduler, Facts(false) with { HasAppointment = false }));
        Assert.DoesNotContain(RequestAction.Reschedule, RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsScheduler, Facts() with { ChangePending = true }));

        // Scheduling isn't enough: a reschedule is asked for, and approved (request actions, decision 7).
        Assert.DoesNotContain(RequestAction.Reschedule, RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsScheduler with { CanRequestReschedule = false }, Facts()));

        // M10: until check-in, a no-show can be moved.
        Assert.Contains(RequestAction.Reschedule, RequestActionPolicy.Allowed(MedicalRequestStage.Scheduled, AsScheduler, Facts(dayReached: true)));
    }

    [Fact]
    public void TheActions_AreSentWithTheirApiNames() =>
        Assert.Equal(
            "[\"confirm-schedule\",\"reschedule\",\"upload-document\"]",
            JsonSerializer.Serialize(new[] { RequestAction.ConfirmSchedule, RequestAction.Reschedule, RequestAction.UploadDocument }, Web));

    [Fact]
    public void TheFrame_WorksOutTheSchedulingFacts_FromTheConfirmationAndTheClinicsClock()
    {
        // The appointment is on 15 December 2026; midnight in Manila is 16:00 UTC the day before.
        var before = new DateTimeOffset(2026, 12, 14, 15, 59, 0, TimeSpan.Zero);
        var onTheDay = new DateTimeOffset(2026, 12, 14, 16, 0, 0, TimeSpan.Zero);

        Assert.Equal(new RequestSchedulingFacts(true, 2, 3, false, HasAppointment: true), RequestDetailBuilder.Scheduling(Confirmed(rescheduled: 2), before, 3));
        Assert.Equal(new RequestSchedulingFacts(true, 0, 3, true, HasAppointment: true), RequestDetailBuilder.Scheduling(Confirmed(), onTheDay, 3));
        Assert.False(RequestDetailBuilder.Scheduling(Approved(), before, 3).Confirmed);
    }

    [Fact]
    public void TheFrame_OffersReschedule_ToAScheduler()
    {
        var detail = RequestDetailBuilder.Detail(Confirmed(), AsScheduler, Calendar, Now);

        Assert.Equal([RequestAction.Reschedule, RequestAction.UploadDocument, RequestAction.Cancel], detail.AllowedActions);
    }

    private static string ActionNames(IEnumerable<RequestAction> actions) => string.Join(',', actions.Select(a => a.ToString().ToLowerInvariant()));
}
