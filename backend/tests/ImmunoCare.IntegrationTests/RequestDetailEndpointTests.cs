using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Request Full Details, Module 3 (medical-request-detail.md, section 3): the detail, overview and document endpoints
/// with the real service and permission claims over an in-memory store. Who may open a request (decision 8) is the
/// store's rule, repeated here and tested for real in the database tests; the access log is checked for every view
/// (decision 7), including that a failed write serves nothing.
/// </summary>
public sealed class RequestDetailEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Requester = 7;
    private const int MedicalOfficer = 9;
    private const int Colleague = 11;
    private const int RequestId = 1924;
    private const int DraftId = 1925;
    private const int ApprovedId = 1926;
    private const int ScheduledId = 1927;
    private const int LegacyScheduledId = 1928;
    private const int CheckedInId = 1929;
    private const int ResultsId = 1930;
    private const int FinalId = 1931;
    private const int LegacyCompletedId = 1932;
    private const int ReportId = 34;
    private const int CertificateId = 35;
    private const int ClinicalDocumentId = 33;
    private const int CrewMemberId = 458;
    private const int DocumentId = 31;
    private const int ReplacementId = 36;

    private static readonly DateTimeOffset Submitted = new(2026, 12, 7, 9, 30, 0, TimeSpan.FromHours(8));

    /// <summary>The request's remarks in the fake store; they must never reach the access log.</summary>
    private const string Remarks = "Bring the previous PEME.";

    /// <summary>Two days ago on today's clock: the finalized request's clearance has expired (F5).</summary>
    private static readonly DateOnly ExpiredOn = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-2);

    private readonly DetailWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestDetailStore>(_ => new WorldDetailStore(world));
            services.AddScoped<IDocumentsTabStore>(_ => new WorldDocumentsTab());
            services.AddScoped<IWorkingCalendars>(_ => new ManilaCalendars());
            services.AddSingleton<IFileStorage>(_ => new WorldFiles());
            // Each host has its own RecordingAccessLog (a singleton), so each test counts its own entries.
            services.AddScoped<IRequestViewHistory>(sp => new LoggedViews(sp.GetRequiredService<RecordingAccessLog>()));
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsRequester(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static HttpClient AsMedicalOfficer(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            MedicalOfficer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.AuditView);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    /// <summary>The data of the Overview section of this type (section 9.4).</summary>
    private static JsonElement Section(JsonElement overview, string type) =>
        overview.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("type").GetString() == type).GetProperty("data");

    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];

    // ---- GET {id} ----

    [Fact]
    public async Task TheRequester_GetsThePageFrame_AndTheViewIsLogged()
    {
        await using var host = Host();

        var body = await Body(await AsRequester(host).GetAsync($"{Base}/{RequestId}"));

        Assert.Equal(RequestId, body.GetProperty("id").GetInt32());
        Assert.Equal("PendingApproval", body.GetProperty("status").GetString());
        Assert.Equal("IMC-REQ-2026-000001", body.GetProperty("requestNumber").GetString());
        Assert.Equal("MR-2026-000231", body.GetProperty("draftNumber").GetString());
        var crew = body.GetProperty("crew");
        Assert.Equal(("Santos, Jhiron", "JS", "Active"),
            (crew.GetProperty("displayName").GetString(), crew.GetProperty("initials").GetString(), crew.GetProperty("employment").GetString()));
        Assert.Equal("NotStarted", body.GetProperty("sla").GetProperty("status").GetString());
        Assert.Equal("approval", body.GetProperty("sla").GetProperty("startsAt").GetString());
        Assert.Equal(
            ["created", "approved", "clinic-scheduled", "medical-examination", "results-clearance", "fit-to-work"],
            body.GetProperty("milestones").EnumerateArray().Select(m => m.GetProperty("key").GetString()));
        Assert.Equal("current", body.GetProperty("milestones")[1].GetProperty("state").GetString());
        Assert.Equal(["edit", "cancel"], Strings(body.GetProperty("allowedActions")));
        Assert.DoesNotContain(RequestDetailTabs.AuditTrail, Strings(body.GetProperty("visibleTabs")));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.MedicalRequestViewed, entry.Event);
        Assert.Equal(SubjectTypes.CrewMember, entry.SubjectType);
        Assert.Equal([CrewMemberId], entry.SubjectIds!);
        Assert.Equal($"request {RequestId}: detail", entry.Detail);
    }

    [Fact]
    public async Task AnApprover_OpensSomeoneElsesRequest_WithoutEdit_AndSeesTheAuditTab_OnlyWithViewAuditTrail()
    {
        await using var host = Host();

        var body = await Body(await AsMedicalOfficer(host).GetAsync($"{Base}/{RequestId}"));

        Assert.Equal(["approve", "reject", "cancel"], Strings(body.GetProperty("allowedActions")));
        // audit.view alone no longer shows the tab (medical-request-audit-communication.md, E1): it needs ViewAuditTrail.
        Assert.DoesNotContain(RequestDetailTabs.AuditTrail, Strings(body.GetProperty("visibleTabs")));

        var withAuditTrail = host.CreateClient().SignedInAs(
            MedicalOfficer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewAuditTrail);
        var tabs = Strings((await Body(await withAuditTrail.GetAsync($"{Base}/{RequestId}"))).GetProperty("visibleTabs"));
        Assert.Contains(RequestDetailTabs.AuditTrail, tabs);
    }

    [Fact]
    public async Task AColleagueWhoCantApprove_GetsNotFound_AndNothingIsLogged()
    {
        await using var host = Host();
        var client = host.CreateClient().SignedInAs(Colleague, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{RequestId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{RequestId}/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{RequestId}/request-details")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{RequestId}/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{RequestId}/documents/{DocumentId}/content")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/999999")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/999999/request-details")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/999999/documents")).StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WithoutTheViewPermission_EveryEndpointIsForbidden()
    {
        await using var host = Host();
        var client = host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsCreate);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{RequestId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{RequestId}/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{RequestId}/request-details")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{RequestId}/documents")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{RequestId}/documents/{DocumentId}/content")).StatusCode);
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.MedicalRequestViewed);
    }

    [Fact]
    public async Task ADraft_AnswersOnlyItsReference_WithoutALogEntry()
    {
        await using var host = Host();
        var client = AsRequester(host);

        var body = await Body(await client.GetAsync($"{Base}/{DraftId}"));

        Assert.Equal(["id", "status", "draftNumber"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Draft", body.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{DraftId}/overview")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{DraftId}/request-details")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{DraftId}/documents")).StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WhenTheLogCantBeWritten_NothingIsShown()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("The database is unreachable.");
        var client = AsRequester(host);

        var detail = await client.GetAsync($"{Base}/{RequestId}");
        var overview = await client.GetAsync($"{Base}/{RequestId}/overview");
        var requestDetails = await client.GetAsync($"{Base}/{RequestId}/request-details");
        var documents = await client.GetAsync($"{Base}/{RequestId}/documents");
        var document = await client.GetAsync($"{Base}/{RequestId}/documents/{DocumentId}/content");

        foreach (var response in new[] { detail, overview, requestDetails, documents, document })
        {
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            var text = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain("Santos", text);
            Assert.DoesNotContain("%PDF", text);
        }
    }

    // ---- GET {id}/overview ----

    [Fact]
    public async Task TheOverview_HasEveryCard_AndNoServerOnlyFields()
    {
        await using var host = Host();

        var response = await AsRequester(host).GetAsync($"{Base}/{RequestId}/overview");
        var text = await response.Content.ReadAsStringAsync();
        var body = await Body(response);

        Assert.Equal(OverviewLayouts.PendingApproval, body.GetProperty("layout").GetString());
        Assert.Equal(
            OverviewLayouts.Sections[OverviewLayouts.PendingApproval],
            body.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString()!).ToList());

        var creation = Section(body, OverviewSectionTypes.CreationDetails);
        Assert.Equal("IMC-REQ-2026-000001", creation.GetProperty("requestNumber").GetString());
        Assert.Equal("HR – Manning & Deployment", creation.GetProperty("requestedBy").GetString());
        Assert.Equal("MedicalService", creation.GetProperty("requestType").GetProperty("kind").GetString());
        Assert.Equal("Urgent", creation.GetProperty("priority").GetString());
        Assert.Equal("PartiallyCovered", creation.GetProperty("coverage").GetProperty("type").GetString());

        var initiation = Section(body, OverviewSectionTypes.InitiationSummary);
        var callout = initiation.GetProperty("callout");
        Assert.Equal("pending-approval", callout.GetProperty("key").GetString());
        // Administrator holds every permission; it doesn't name who approves.
        Assert.Equal(["Medical Officer"], Strings(callout.GetProperty("params").GetProperty("approverRoles")));
        Assert.Equal(4, initiation.GetProperty("checklist").GetArrayLength());

        var timeline = Section(body, OverviewSectionTypes.RequestTimeline).GetProperty("items");
        Assert.Equal(("created", "completed", "HR – Manning & Deployment"),
            (timeline[0].GetProperty("key").GetString(), timeline[0].GetProperty("state").GetString(), timeline[0].GetProperty("by").GetString()));
        Assert.Equal("next", timeline[1].GetProperty("state").GetString());
        Assert.Equal("after-approval", timeline[2].GetProperty("state").GetString());

        var information = Section(body, OverviewSectionTypes.InformationAtCreation);
        Assert.Equal(("approval", "NotStarted", JsonValueKind.Null),
            (information.GetProperty("slaStartsAt").GetString(), information.GetProperty("slaStatus").GetString(),
                information.GetProperty("estimatedCompletion").ValueKind));

        var document = Assert.Single(Section(body, OverviewSectionTypes.InitialDocuments).GetProperty("documents").EnumerateArray());
        Assert.Equal(DocumentId, document.GetProperty("id").GetInt32());

        var next = Section(body, OverviewSectionTypes.NextAction);
        Assert.Equal(("approval-required", false), (next.GetProperty("key").GetString(), next.GetProperty("yourTurn").GetBoolean()));

        Assert.DoesNotContain("crewMemberId", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("storageKey", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("key-31", text);
    }

    [Fact]
    public async Task AnApprovedRequest_HasItsLayout_AndTheFrameSendsTheVersion()
    {
        await using var host = Host();
        var client = AsRequester(host);

        var frame = await Body(await client.GetAsync($"{Base}/{ApprovedId}"));
        var body = await Body(await client.GetAsync($"{Base}/{ApprovedId}/overview"));

        Assert.Equal(812u, frame.GetProperty("version").GetUInt32());
        Assert.Empty(Strings(frame.GetProperty("allowedActions")));
        Assert.Equal(OverviewLayouts.Approved, body.GetProperty("layout").GetString());
        Assert.Equal(
            OverviewLayouts.Sections[OverviewLayouts.Approved],
            body.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString()!).ToList());

        var approval = Section(body, OverviewSectionTypes.ApprovalDetails);
        Assert.Equal("Fit to proceed.", approval.GetProperty("note").GetString());
        Assert.Equal(["Medical Officer"], Strings(approval.GetProperty("approverRoles")));
        var schedule = Section(body, OverviewSectionTypes.RequestedSchedule);
        Assert.Equal(("Pasay City", "10:15", "requested"),
            (schedule.GetProperty("clinic").GetProperty("city").GetString(), schedule.GetProperty("startTime").GetString(),
                schedule.GetProperty("status").GetString()));
        var sla = Section(body, OverviewSectionTypes.SlaTurnaround);
        Assert.True(sla.TryGetProperty("elapsedDays", out _));
        Assert.Equal("request-creation",
            Section(body, OverviewSectionTypes.StageDocuments).GetProperty("documents")[0].GetProperty("stage").GetString());
        var next = Section(body, OverviewSectionTypes.NextAction);
        Assert.Equal(("awaiting-clinic-scheduling", "HealthFirst Medical Center", "2027-02-19"),
            (next.GetProperty("key").GetString(), next.GetProperty("params").GetProperty("clinicName").GetString(),
                next.GetProperty("params").GetProperty("appointmentDate").GetString()));
    }

    [Fact]
    public async Task AConfirmedSchedule_HasTheScheduledLayout_OverHttp_WithItsActions()
    {
        await using var host = Host();
        var scheduler = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate,
            Permissions.MedicalRequestsRequestReschedule, Permissions.MedicalRequestsUploadDocuments, Permissions.MedicalRequestsCancel);

        var frame = await Body(await scheduler.GetAsync($"{Base}/{ScheduledId}"));
        var body = await Body(await scheduler.GetAsync($"{Base}/{ScheduledId}/overview"));
        var plain = await Body(await AsRequester(host).GetAsync($"{Base}/{ScheduledId}"));

        Assert.Equal(["reschedule", "upload-document", "cancel"], Strings(frame.GetProperty("allowedActions")));
        Assert.Empty(Strings(plain.GetProperty("allowedActions")));
        Assert.Equal(OverviewLayouts.Scheduled, body.GetProperty("layout").GetString());
        Assert.Equal(
            OverviewLayouts.Sections[OverviewLayouts.Scheduled],
            body.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString()!).ToList());

        var details = Section(body, OverviewSectionTypes.ClinicScheduleDetails);
        Assert.Equal(("WC-PEME-2026-10402", "Ana Reyes", 1, "10:15"),
            (details.GetProperty("referenceNumber").GetString(), details.GetProperty("confirmedBy").GetString(),
                details.GetProperty("rescheduleCount").GetInt32(), details.GetProperty("appointmentStartTime").GetString()));
        Assert.Equal(("+63 2 8812 5566", "bookings@healthfirst.example"),
            (details.GetProperty("clinic").GetProperty("phone").GetString(), details.GetProperty("clinic").GetProperty("email").GetString()));
        var procedures = Section(body, OverviewSectionTypes.ScheduledProcedures).GetProperty("procedures");
        Assert.Equal([("Examination", "Scheduled"), ("Evaluation", "Pending")],
            procedures.EnumerateArray().Select(p => (p.GetProperty("kind").GetString(), p.GetProperty("status").GetString())));
        var next = Section(body, OverviewSectionTypes.NextAction);
        Assert.Equal(("proceed-to-examination", "10:15"),
            (next.GetProperty("key").GetString(), next.GetProperty("params").GetProperty("startTime").GetString()));
    }

    [Fact]
    public async Task ACheckedInRequest_HasTheMedicalExaminationLayout_OverHttp_WithRestrictedClinicalDocuments()
    {
        await using var host = Host();
        var tracker = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate,
            Permissions.MedicalRequestsTrackExamination, Permissions.MedicalRequestsUploadDocuments);

        var frame = await Body(await tracker.GetAsync($"{Base}/{CheckedInId}"));
        var body = await Body(await tracker.GetAsync($"{Base}/{CheckedInId}/overview"));

        Assert.Equal(["update-progress", "upload-document"], Strings(frame.GetProperty("allowedActions")));
        Assert.Equal(OverviewLayouts.InProgress, body.GetProperty("layout").GetString());
        Assert.Equal(
            OverviewLayouts.Sections[OverviewLayouts.InProgress],
            body.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString()!).ToList());

        Assert.Equal("Ana Reyes", Section(body, OverviewSectionTypes.ClinicScheduleDetails).GetProperty("checkedInBy").GetString());
        var progress = Section(body, OverviewSectionTypes.ExaminationProgress);
        Assert.Equal((1, 2), (progress.GetProperty("done").GetInt32(), progress.GetProperty("total").GetInt32()));
        Assert.Equal(["Completed", "InProgress", "Pending"],
            progress.GetProperty("procedures").EnumerateArray().Select(p => p.GetProperty("status").GetString()));
        var next = Section(body, OverviewSectionTypes.NextAction);
        Assert.Equal(("examination-in-progress", 1, 2, true),
            (next.GetProperty("key").GetString(), next.GetProperty("params").GetProperty("done").GetInt32(),
                next.GetProperty("params").GetProperty("total").GetInt32(), next.GetProperty("yourTurn").GetBoolean()));

        // M6: the clinical report is a restricted row; its name, size and id never leave the server.
        var report = Section(body, OverviewSectionTypes.StageDocuments).GetProperty("documents").EnumerateArray()
            .Single(d => d.GetProperty("stage").GetString() == DocumentStage.MedicalExamination);
        Assert.True(report.GetProperty("restricted").GetBoolean());
        Assert.False(report.TryGetProperty("id", out _));
        Assert.DoesNotContain("cxr-santos", body.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task AClinicalDocument_Is404AndLoggedAsRefused_WithoutViewClinicalDocuments_AndServedWithIt()
    {
        await using var host = Host();
        var plain = AsRequester(host);
        var clinician = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClinicalDocuments);

        var refused = await plain.GetAsync($"{Base}/{CheckedInId}/documents/{ClinicalDocumentId}/content");
        var served = await clinician.GetAsync($"{Base}/{CheckedInId}/documents/{ClinicalDocumentId}/content");

        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        var refusal = Assert.Single(Log(host).Entries, e => e.Event == AccessEvents.ClinicalDocumentRefused);
        Assert.Equal($"request {CheckedInId}, attachment {ClinicalDocumentId}", refusal.Detail);
        Assert.Equal([CrewMemberId], refusal.SubjectIds!);
        Assert.Single(Log(host).Entries, e => e.Event == AccessEvents.AttachmentViewed);
        Assert.DoesNotContain(Log(host).Entries, e => e.Detail?.Contains("cxr", StringComparison.OrdinalIgnoreCase) == true);
    }

    [Fact]
    public async Task RecordedResults_AreSentByAccessLevel_AndEveryClinicalReadIsLogged()
    {
        await using var host = Host();
        var plain = AsRequester(host);
        var clearance = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClearance);
        var clinician = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClinicalDocuments);

        // Without access: no outcome in the frame, the clinic and dates only, the results restricted, nothing clinical logged.
        var plainFrame = await Body(await plain.GetAsync($"{Base}/{ResultsId}"));
        var plainBody = await Body(await plain.GetAsync($"{Base}/{ResultsId}/overview"));
        Assert.False(plainFrame.TryGetProperty("outcome", out _));
        Assert.Equal(OverviewLayouts.ResultsClearance, plainBody.GetProperty("layout").GetString());
        Assert.True(Section(plainBody, OverviewSectionTypes.ResultsClearanceDetails).GetProperty("outcomeRestricted").GetBoolean());
        Assert.Equal("""{"restricted":true}""", Section(plainBody, OverviewSectionTypes.ExaminationResults).GetRawText());
        Assert.Equal("results-released", Section(plainBody, OverviewSectionTypes.NextAction).GetProperty("key").GetString());
        foreach (var hidden in new[] { "FitWithRestrictions", "ConditionallyCleared", "heights", "abnormal", "clearance-santos" })
        {
            Assert.DoesNotContain(hidden, plainFrame.GetRawText() + plainBody.GetRawText(), StringComparison.Ordinal);
        }

        // With view-clearance: the outcome, but not the restrictions or the tests.
        var clearanceFrame = await Body(await clearance.GetAsync($"{Base}/{ResultsId}"));
        var clearanceBody = await Body(await clearance.GetAsync($"{Base}/{ResultsId}/overview"));
        Assert.Equal("ConditionallyCleared", clearanceFrame.GetProperty("outcome").GetProperty("clearance").GetString());
        var details = Section(clearanceBody, OverviewSectionTypes.ResultsClearanceDetails);
        Assert.Equal(("FitWithRestrictions", true), (details.GetProperty("medicalResult").GetString(), details.GetProperty("restrictionsApply").GetBoolean()));
        Assert.DoesNotContain("heights", clearanceBody.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.ClinicalResultsRead);

        // With clinical access: everything, and each answer is logged as a clinical read, within the view window too.
        var first = await Body(await clinician.GetAsync($"{Base}/{ResultsId}/overview"));
        await Body(await clinician.GetAsync($"{Base}/{ResultsId}/overview"));
        Assert.Equal("No work at heights.", Section(first, OverviewSectionTypes.ResultsClearanceDetails).GetProperty("restrictionSummary").GetString());
        Assert.Equal("abnormal", Section(first, OverviewSectionTypes.ExaminationResults).GetProperty("procedures")[0].GetProperty("resultCode").GetString());
        var reads = Log(host).Entries.Where(e => e.Event == AccessEvents.ClinicalResultsRead).ToList();
        Assert.Equal(2, reads.Count);
        Assert.All(reads, r => Assert.Equal(($"request {ResultsId}: results", CrewMemberId), (r.Detail, r.SubjectIds!.Single())));
    }

    [Fact]
    public async Task TheClearanceCertificate_Is404AndLoggedWithoutAccess_AndServedWithViewClearance()
    {
        await using var host = Host();
        var clearance = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClearance);

        var refused = await AsRequester(host).GetAsync($"{Base}/{ResultsId}/documents/{CertificateId}/content");
        var served = await clearance.GetAsync($"{Base}/{ResultsId}/documents/{CertificateId}/content");

        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.OK), (refused.StatusCode, served.StatusCode));
        Assert.Equal($"request {ResultsId}, attachment {CertificateId}",
            Assert.Single(Log(host).Entries, e => e.Event == AccessEvents.ClinicalDocumentRefused).Detail);
    }

    [Fact]
    public async Task AnOlderScheduledRequest_WithoutAConfirmation_KeepsThePendingApprovalLayout()
    {
        await using var host = Host();
        var scheduler = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsUploadDocuments);

        var frame = await Body(await scheduler.GetAsync($"{Base}/{LegacyScheduledId}"));
        var body = await Body(await scheduler.GetAsync($"{Base}/{LegacyScheduledId}/overview"));

        Assert.Equal(OverviewLayouts.PendingApproval, body.GetProperty("layout").GetString());
        Assert.DoesNotContain("reschedule", Strings(frame.GetProperty("allowedActions")));
        Assert.DoesNotContain("upload-document", Strings(frame.GetProperty("allowedActions")));
    }

    [Fact]
    public async Task TheApprover_IsToldItIsTheirTurn()
    {
        await using var host = Host();

        var body = await Body(await AsMedicalOfficer(host).GetAsync($"{Base}/{RequestId}/overview"));

        Assert.True(Section(body, OverviewSectionTypes.NextAction).GetProperty("yourTurn").GetBoolean());
    }

    [Fact]
    public async Task OpeningThePage_LogsOnce_SwitchingToOverviewLogsNothingMore()
    {
        await using var host = Host();
        var client = AsRequester(host);

        await Body(await client.GetAsync($"{Base}/{RequestId}"));
        await Body(await client.GetAsync($"{Base}/{RequestId}/overview"));
        await Body(await client.GetAsync($"{Base}/{RequestId}/overview"));

        Assert.Equal([$"request {RequestId}: detail"], Log(host).Entries.Select(e => e.Detail));
    }

    [Fact]
    public async Task CallingTheOverviewDirectly_IsLogged()
    {
        await using var host = Host();

        await Body(await AsRequester(host).GetAsync($"{Base}/{RequestId}/overview"));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.MedicalRequestViewed, $"request {RequestId}: overview"), (entry.Event, entry.Detail));
        Assert.Equal([CrewMemberId], entry.SubjectIds!);
    }

    // ---- GET {id}/request-details (medical-request-details-tab.md) ----

    [Fact]
    public async Task TheRequestDetailsTab_HasEveryPanel_AndIsLoggedAsTheTab_WithoutFileNamesOrRemarks()
    {
        await using var host = Host();

        var body = await Body(await AsRequester(host).GetAsync($"{Base}/{RequestId}/request-details"));

        Assert.Equal(
            ["profile", "crew", "requirement", "scheduling", "documents", "submission", "timeline", "nextAction"],
            body.EnumerateObject().Select(p => p.Name));
        var profile = body.GetProperty("profile");
        Assert.Equal(("IMC-REQ-2026-000001", "PendingApproval", "NotStarted"),
            (profile.GetProperty("requestNumber").GetString(), profile.GetProperty("status").GetString(), profile.GetProperty("slaStatus").GetString()));
        var crew = body.GetProperty("crew");
        Assert.Equal(("Oiler", "Demo Maritime Services", "Planned"),
            (crew.GetProperty("position").GetString(), crew.GetProperty("company").GetString(), crew.GetProperty("deployment").GetProperty("status").GetString()));
        var requirement = body.GetProperty("requirement");
        Assert.Equal("package", requirement.GetProperty("componentsSource").GetString());
        Assert.True(requirement.GetProperty("components")[1].GetProperty("conditional").GetBoolean());
        var scheduling = body.GetProperty("scheduling");
        Assert.Equal((Remarks, "awaiting-confirmation"),
            (scheduling.GetProperty("remarks").GetString(), scheduling.GetProperty("callout").GetProperty("key").GetString()));
        var document = Assert.Single(body.GetProperty("documents").EnumerateArray());
        Assert.Equal((DocumentId, "Ana Reyes"), (document.GetProperty("id").GetInt32(), document.GetProperty("uploadedBy").GetString()));
        Assert.Equal(1, body.GetProperty("submission").GetProperty("totalDocuments").GetInt32());
        Assert.Equal("approval-required", body.GetProperty("nextAction").GetProperty("key").GetString());
        Assert.Equal(6, body.GetProperty("timeline").GetArrayLength());

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.MedicalRequestViewed, $"request {RequestId}: request-details"), (entry.Event, entry.Detail));
        Assert.Equal((SubjectTypes.CrewMember, CrewMemberId), (entry.SubjectType, entry.SubjectIds!.Single()));
        Assert.DoesNotContain("passport", entry.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Remarks, entry.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpeningThePage_ThenTheRequestDetailsTab_LogsOnce()
    {
        await using var host = Host();
        var client = AsMedicalOfficer(host);

        await Body(await client.GetAsync($"{Base}/{RequestId}"));
        var body = await Body(await client.GetAsync($"{Base}/{RequestId}/request-details"));

        Assert.Equal([$"request {RequestId}: detail"], Log(host).Entries.Select(e => e.Detail));
        Assert.True(body.GetProperty("nextAction").GetProperty("yourTurn").GetBoolean());
    }

    [Fact]
    public async Task TheRequestDetailsTab_ListsOnlyTheSubmissionDocuments_AndTheProceduresWithoutTheirStatus()
    {
        await using var host = Host();
        var response = await AsMedicalOfficer(host).GetAsync($"{Base}/{CheckedInId}/request-details");

        var body = await Body(response);

        var document = Assert.Single(body.GetProperty("documents").EnumerateArray());
        Assert.Equal(DocumentId, document.GetProperty("id").GetInt32());
        Assert.DoesNotContain("cxr-santos", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var requirement = body.GetProperty("requirement");
        Assert.Equal("procedures", requirement.GetProperty("componentsSource").GetString());
        Assert.All(requirement.GetProperty("components").EnumerateArray(), c => Assert.Equal(["name", "conditional"], c.EnumerateObject().Select(p => p.Name)));
        Assert.Equal("confirmed", body.GetProperty("scheduling").GetProperty("callout").GetProperty("key").GetString());
    }

    // ---- GET {id}/documents (medical-request-detail.md, section 14) ----

    private static JsonElement TabSection(JsonElement tab, string type) =>
        tab.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("type").GetString() == type).GetProperty("data");

    [Fact]
    public async Task TheDocumentsTab_HasItsSections_LeavesOutTheClinicalReport_AndIsLoggedAsTheTab_WithoutFileNames()
    {
        await using var host = Host();
        var response = await AsRequester(host).GetAsync($"{Base}/{CheckedInId}/documents");

        var body = await Body(response);

        Assert.Equal(["layout", "allowedActions", "sections"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal(DocumentsTabSectionTypes.Default, body.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString()!));
        var rows = TabSection(body, DocumentsTabSectionTypes.UploadedDocuments).GetProperty("documents").EnumerateArray().ToList();
        var passport = Assert.Single(rows);
        Assert.Equal((DocumentId, "passport.pdf", "verified"), (passport.GetProperty("id").GetInt32(), passport.GetProperty("fileName").GetString(), passport.GetProperty("badge").GetString()));
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("cxr-santos", text, StringComparison.Ordinal);
        Assert.DoesNotContain("restricted", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("crewMemberId", text, StringComparison.OrdinalIgnoreCase);

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.MedicalRequestViewed, $"request {CheckedInId}: documents"), (entry.Event, entry.Detail));
        Assert.Equal((SubjectTypes.CrewMember, CrewMemberId), (entry.SubjectType, entry.SubjectIds!.Single()));
        Assert.DoesNotContain("passport", entry.Detail, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("cxr", entry.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task WithViewClinicalDocuments_TheClinicalReportIsListed_AndEveryListingIsLogged_ById()
    {
        await using var host = Host();
        var clinician = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClinicalDocuments);

        var body = await Body(await clinician.GetAsync($"{Base}/{CheckedInId}/documents"));
        await Body(await clinician.GetAsync($"{Base}/{CheckedInId}/documents"));

        var rows = TabSection(body, DocumentsTabSectionTypes.UploadedDocuments).GetProperty("documents").EnumerateArray().ToList();
        Assert.Equal([DocumentId, ClinicalDocumentId], rows.Select(r => r.GetProperty("id").GetInt32()));
        Assert.Equal(("cxr-santos.pdf", "uploaded"), (rows[1].GetProperty("fileName").GetString(), rows[1].GetProperty("badge").GetString()));

        // The view once (decision 7); the clinical listing on every answer (D7), ids only.
        Assert.Equal(
            [
                (AccessEvents.MedicalRequestViewed, $"request {CheckedInId}: documents"),
                (AccessEvents.ClinicalDocumentsListed, $"request {CheckedInId}: attachments {ClinicalDocumentId}"),
                (AccessEvents.ClinicalDocumentsListed, $"request {CheckedInId}: attachments {ClinicalDocumentId}"),
            ],
            Log(host).Entries.Select(e => (e.Event, e.Detail)));
        Assert.All(Log(host).Entries, e => Assert.Equal(CrewMemberId, e.SubjectIds!.Single()));
    }

    [Fact]
    public async Task OpeningThePage_ThenTheDocumentsTab_LogsOnce_AndHistoryShowsTheReplacedDocument()
    {
        await using var host = Host();
        var client = AsMedicalOfficer(host);

        await Body(await client.GetAsync($"{Base}/{RequestId}"));
        var body = await Body(await client.GetAsync($"{Base}/{RequestId}/documents"));
        var history = await Body(await client.GetAsync($"{Base}/{RequestId}/documents?history=true"));

        Assert.Equal([$"request {RequestId}: detail"], Log(host).Entries.Select(e => e.Detail));
        var uploads = TabSection(body, DocumentsTabSectionTypes.UploadedDocuments);
        var replacement = Assert.Single(uploads.GetProperty("documents").EnumerateArray());
        Assert.Equal((ReplacementId, "Ana Reyes", DocumentId), (replacement.GetProperty("id").GetInt32(), replacement.GetProperty("uploadedBy").GetString(), replacement.GetProperty("replacesId").GetInt32()));
        Assert.Equal((false, 1), (uploads.GetProperty("history").GetBoolean(), uploads.GetProperty("supersededCount").GetInt32()));
        Assert.Equal(
            [(DocumentId, "superseded"), (ReplacementId, "pending-review")],
            TabSection(history, DocumentsTabSectionTypes.UploadedDocuments).GetProperty("documents").EnumerateArray()
                .Select(d => (d.GetProperty("id").GetInt32(), d.GetProperty("badge").GetString())));

        // Without verify-documents the approver can't review it; the checklist counts it as met.
        Assert.DoesNotContain("verify", Strings(replacement.GetProperty("allowedActions")));
        var requirement = Assert.Single(TabSection(body, DocumentsTabSectionTypes.RequiredDocumentsChecklist).GetProperty("requirements").EnumerateArray());
        Assert.True(requirement.GetProperty("met").GetBoolean());
    }

    // ---- GET {id}/documents/{attachmentId}/content ----

    [Theory]
    [InlineData(null, "inline", AccessEvents.AttachmentViewed)]
    [InlineData("attachment", "attachment", AccessEvents.AttachmentDownloaded)]
    public async Task AnInitialDocument_IsServed_AndAlwaysLogged_WithoutItsName(string? disposition, string expected, string loggedEvent)
    {
        await using var host = Host();
        var client = AsRequester(host);
        var query = disposition is null ? "" : $"?disposition={disposition}";

        // Twice: downloads are logged every time, even right after a page view.
        await Body(await client.GetAsync($"{Base}/{RequestId}"));
        var response = await client.GetAsync($"{Base}/{RequestId}/documents/{DocumentId}/content{query}");
        await client.GetAsync($"{Base}/{RequestId}/documents/{DocumentId}/content{query}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal(expected, response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("nosniff", string.Join(",", response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Contains("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal("%PDF-1.7", await response.Content.ReadAsStringAsync());

        var downloads = Log(host).Entries.Where(e => e.Event == loggedEvent).ToList();
        Assert.Equal(2, downloads.Count);
        Assert.All(downloads, e =>
        {
            Assert.Equal($"request {RequestId}, attachment {DocumentId}", e.Detail);
            Assert.Equal([CrewMemberId], e.SubjectIds!);
            Assert.DoesNotContain("passport", e.Detail!, StringComparison.OrdinalIgnoreCase);
        });
    }

    [Fact]
    public async Task ADocumentNotIncluded_OrADraftsFile_IsNotFound_AndNotLogged()
    {
        await using var host = Host();
        var client = AsRequester(host);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{RequestId}/documents/32/content")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/{DraftId}/documents/{DocumentId}/content")).StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task AnUnknownDisposition_IsRefused()
    {
        await using var host = Host();

        var problem = await Body(
            await AsRequester(host).GetAsync($"{Base}/{RequestId}/documents/{DocumentId}/content?disposition=preview"),
            HttpStatusCode.BadRequest);

        Assert.True(problem.GetProperty("errors").TryGetProperty("disposition", out _));
        Assert.Empty(Log(host).Entries);
    }

    // ---- Fit-to-Work / Final (section 13) ----

    [Fact]
    public async Task AFinalizedRequest_HasTheFinalLayout_ExpiredReadiness_AndTheSlaVariance_ForTheOutcomeViewer()
    {
        await using var host = Host();
        var clearance = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClearance);

        var frame = await Body(await clearance.GetAsync($"{Base}/{FinalId}"));
        var body = await Body(await clearance.GetAsync($"{Base}/{FinalId}/overview"));

        Assert.True(frame.GetProperty("closed").GetBoolean());
        Assert.True(frame.GetProperty("finalized").GetBoolean());
        Assert.Empty(frame.GetProperty("allowedActions").EnumerateArray());
        Assert.Equal(OverviewLayouts.FitToWorkFinal, body.GetProperty("layout").GetString());
        var details = Section(body, OverviewSectionTypes.FinalDetails);
        Assert.Equal(("cleared", "expired", "Planning & Deployment"),
            (details.GetProperty("finalStatus").GetString(), details.GetProperty("readiness").GetString(), details.GetProperty("receivingTeam").GetString()));
        Assert.Equal(ExpiredOn, DateOnly.Parse(details.GetProperty("validUntil").GetString()!, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("clearance-expired", Section(body, OverviewSectionTypes.NextAction).GetProperty("key").GetString());

        // F7: actual - target in working days, and the percentage of the target, rounded half away from zero.
        var sla = Section(body, OverviewSectionTypes.SlaTurnaround);
        var (target, actual, variance, percent) = (
            sla.GetProperty("targetWorkingDays").GetInt32(), sla.GetProperty("actualDays").GetDecimal(),
            sla.GetProperty("varianceDays").GetDecimal(), sla.GetProperty("variancePercent").GetInt32());
        Assert.Equal(actual - target, variance);
        Assert.Equal((int)Math.Round(Math.Abs(variance) / target * 100m, MidpointRounding.AwayFromZero), percent);

        // View-clearance only: the outcome, but no per-test results, and no clinical read logged.
        Assert.Equal("""{"restricted":true}""", Section(body, OverviewSectionTypes.ExaminationSummary).GetRawText());
        Assert.DoesNotContain("resultCode", body.GetRawText(), StringComparison.Ordinal);
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.ClinicalResultsRead);
    }

    [Fact]
    public async Task AFinalizedRequest_WithoutOutcomeAccess_ShowsTheFinalizationOnly_AndTheClinicalSummaryReadIsLogged()
    {
        await using var host = Host();
        var clinician = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClinicalDocuments);

        var plain = await Body(await AsRequester(host).GetAsync($"{Base}/{FinalId}/overview"));
        var plainDetails = Section(plain, OverviewSectionTypes.FinalDetails);
        Assert.True(plainDetails.GetProperty("outcomeRestricted").GetBoolean());
        Assert.False(plainDetails.TryGetProperty("readiness", out _));
        Assert.False(plainDetails.TryGetProperty("validUntil", out _));
        Assert.Equal("request-completed", Section(plain, OverviewSectionTypes.NextAction).GetProperty("key").GetString());
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.ClinicalResultsRead);

        var clinical = await Body(await clinician.GetAsync($"{Base}/{FinalId}/overview"));
        Assert.Equal("normal", Section(clinical, OverviewSectionTypes.ExaminationSummary).GetProperty("procedures")[0].GetProperty("resultCode").GetString());
        var read = Assert.Single(Log(host).Entries, e => e.Event == AccessEvents.ClinicalResultsRead);
        Assert.Equal(($"request {FinalId}: results", CrewMemberId), (read.Detail, read.SubjectIds!.Single()));
    }

    [Fact]
    public async Task AnOlderCompletedRequest_WithoutAFinalization_KeepsItsLayout()
    {
        await using var host = Host();

        var body = await Body(await AsMedicalOfficer(host).GetAsync($"{Base}/{LegacyCompletedId}/overview"));

        Assert.Equal(OverviewLayouts.PendingApproval, body.GetProperty("layout").GetString());
        Assert.DoesNotContain(body.GetProperty("sections").EnumerateArray(), s => s.GetProperty("type").GetString() == OverviewSectionTypes.FinalDetails);
    }

    // ---- GET {id}/preview (medical-request-tracking.md, section 4.2) ----

    private static HttpClient Requester_With(WebApplicationFactory<Program> host, params string[] extra) =>
        host.CreateClient().SignedInAs(Requester, Client, [Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, .. extra]);

    private static string?[] Types(JsonElement body) => [.. body.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString())];

    [Fact]
    public async Task ThePreviewsDetails_HaveTheHeaderAndTwoPanels_WithoutRemarks_AndCountAsAView()
    {
        await using var host = Host();
        var client = AsRequester(host);

        var body = await Body(await client.GetAsync($"{Base}/{ScheduledId}/preview?tab=details"));

        var header = body.GetProperty("header");
        Assert.Equal((ScheduledId, "IMC-REQ-2026-000001", "Scheduled"),
            (header.GetProperty("id").GetInt32(), header.GetProperty("requestNumber").GetString(), header.GetProperty("status").GetString()));
        Assert.Equal(("Santos, Jhiron", "CR-10456"), (header.GetProperty("crew").GetProperty("displayName").GetString(), header.GetProperty("crew").GetProperty("employeeNumber").GetString()));
        Assert.Equal(("HealthFirst Medical Center", "2027-02-19", "10:15"),
            (header.GetProperty("clinic").GetProperty("name").GetString(), header.GetProperty("clinic").GetProperty("appointmentDate").GetString(), header.GetProperty("clinic").GetProperty("appointmentTime").GetString()));
        Assert.StartsWith("PEME", header.GetProperty("servicePurpose").GetProperty("purpose").GetString());
        Assert.Equal("details", body.GetProperty("tab").GetString());
        Assert.Equal(["requestInformation", "schedulingPreference"], Types(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("restricted").ValueKind);
        Assert.DoesNotContain(Remarks, body.GetRawText());
        Assert.Equal(["header", "tab", "sections", "restricted"], body.EnumerateObject().Select(p => p.Name));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.MedicalRequestViewed, $"request {ScheduledId}: preview"), (entry.Event, entry.Detail));
        Assert.Equal([CrewMemberId], entry.SubjectIds!);

        // Another tab, or the full page's tabs, within the half hour: the same visit.
        await Body(await client.GetAsync($"{Base}/{ScheduledId}/preview?tab=documents"));
        await Body(await client.GetAsync($"{Base}/{ScheduledId}/overview"));
        Assert.Single(Log(host).Entries);
    }

    [Fact]
    public async Task ThePreviewsDocuments_SayOnlyStageAndStatus_ForAClinicalOneTheViewerCantRead()
    {
        await using var host = Host();

        var body = await Body(await AsRequester(host).GetAsync($"{Base}/{CheckedInId}/preview?tab=documents"));

        Assert.Equal(["documentStatusList", "missingPendingDocuments"], Types(body));
        var rows = Section(body, "documentStatusList").GetProperty("documents");
        Assert.Equal((DocumentStage.RequestCreation, "verified", "Valid ID / Passport"),
            (rows[0].GetProperty("stage").GetString(), rows[0].GetProperty("status").GetString(), rows[0].GetProperty("documentType").GetString()));
        Assert.Equal(["stage", "status", "restricted"], rows[1].EnumerateObject().Select(p => p.Name));
        foreach (var hidden in new[] { "Radiology", "cxr-santos", "passport.pdf" })
        {
            Assert.DoesNotContain(hidden, body.GetRawText());
        }

        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.ClinicalDocumentsListed);
    }

    [Fact]
    public async Task ThePreviewsDocuments_WithClinicalAccess_NameTheType_AndEveryListingIsLogged_ById()
    {
        await using var host = Host();
        var client = Requester_With(host, Permissions.MedicalRequestsViewClinicalDocuments);

        var body = await Body(await client.GetAsync($"{Base}/{CheckedInId}/preview?tab=documents"));
        await Body(await client.GetAsync($"{Base}/{CheckedInId}/preview?tab=documents"));

        Assert.Equal("Radiology Report", Section(body, "documentStatusList").GetProperty("documents")[1].GetProperty("documentType").GetString());
        Assert.DoesNotContain("cxr-santos", body.GetRawText());
        Assert.Equal(
            [$"request {CheckedInId}: preview", $"request {CheckedInId}: attachments {ClinicalDocumentId}", $"request {CheckedInId}: attachments {ClinicalDocumentId}"],
            Log(host).Entries.Select(e => e.Detail));
    }

    [Fact]
    public async Task ThePreviewsDocuments_LeaveOutReplacedOnes_AndTheReviewText()
    {
        await using var host = Host();
        var body = await Body(await AsRequester(host).GetAsync($"{Base}/{RequestId}/preview?tab=documents"));
        Assert.Equal("pending-review", Assert.Single(Section(body, "documentStatusList").GetProperty("documents").EnumerateArray()).GetProperty("status").GetString());
        // Waiting for review is in the first list; the second holds only what is missing.
        Assert.Empty(Section(body, "missingPendingDocuments").GetProperty("rows").EnumerateArray());

        var missing = await Body(await AsRequester(host).GetAsync($"{Base}/{ScheduledId}/preview?tab=documents"));
        var row = Assert.Single(Section(missing, "missingPendingDocuments").GetProperty("rows").EnumerateArray());
        Assert.Equal(("Missing", JsonValueKind.Null), (row.GetProperty("kind").GetString(), row.GetProperty("resolve").ValueKind));
    }

    [Theory]
    [InlineData(ResultsId, "resultsClearanceDetails", "examinationResults")]
    [InlineData(FinalId, "finalDetails", "examinationSummary")]
    public async Task ThePreviewsResults_FollowTheViewersAccess_AndEveryClinicalReadIsLogged(int id, string outcome, string results)
    {
        await using var host = Host();
        async Task<JsonElement> Results(params string[] extra) => await Body(await Requester_With(host, extra).GetAsync($"{Base}/{id}/preview?tab=results"));

        // No outcome, and the answer says so.
        var plain = await Results();
        Assert.Equal([outcome, results], Types(plain));
        Assert.Equal("outcome", plain.GetProperty("restricted").GetString());
        Assert.True(Section(plain, outcome).GetProperty("outcomeRestricted").GetBoolean());
        Assert.Equal(["restricted"], Section(plain, results).EnumerateObject().Select(p => p.Name));
        foreach (var hidden in new[] { "FitWithRestrictions", "ConditionallyCleared", "heights", "bnormal", "cleared", "Released to" })
        {
            Assert.DoesNotContain(hidden, plain.GetRawText());
        }

        // The outcome, not the results.
        var clearance = await Results(Permissions.MedicalRequestsViewClearance);
        Assert.Equal(JsonValueKind.Null, clearance.GetProperty("restricted").ValueKind);
        Assert.False(Section(clearance, outcome).TryGetProperty("outcomeRestricted", out _));
        Assert.Equal(["restricted"], Section(clearance, results).EnumerateObject().Select(p => p.Name));
        Assert.DoesNotContain("heights", clearance.GetRawText());
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.ClinicalResultsRead);

        // Everything, logged each time although the request was just viewed.
        var clinical = await Results(Permissions.MedicalRequestsViewClinicalDocuments);
        await Results(Permissions.MedicalRequestsViewClinicalDocuments);
        Assert.Equal(2, Section(clinical, results).GetProperty("procedures").GetArrayLength());
        Assert.Equal(id == ResultsId, clinical.GetRawText().Contains("No work at heights."));
        Assert.Equal([$"request {id}: results", $"request {id}: results"], Log(host).Entries.Where(e => e.Event == AccessEvents.ClinicalResultsRead).Select(e => e.Detail));
        Assert.Single(Log(host).Entries, e => e.Event == AccessEvents.MedicalRequestViewed);
    }

    [Theory]
    [InlineData(ScheduledId)]
    [InlineData(LegacyCompletedId)]
    public async Task ThePreviewsResults_AreEmpty_WithoutRecordedResults(int id)
    {
        await using var host = Host();
        var body = await Body(await AsRequester(host).GetAsync($"{Base}/{id}/preview?tab=results"));
        Assert.Empty(Types(body));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("restricted").ValueKind);
    }

    [Fact]
    public async Task ThePreviewsHistory_WithoutViewAuditTrail_IsTheStatusTimeline_AndSaysSo()
    {
        await using var host = Host();
        var body = await Body(await AsRequester(host).GetAsync($"{Base}/{FinalId}/preview?tab=history"));
        Assert.Equal(["requestTimeline"], Types(body));
        Assert.Equal("audit-trail", body.GetProperty("restricted").GetString());
        // Not a refusal, and no audit rows were read.
        Assert.Equal([AccessEvents.MedicalRequestViewed], Log(host).Entries.Select(e => e.Event));
    }

    [Theory]
    [InlineData("tracking")]
    [InlineData("details")]
    [InlineData("documents")]
    [InlineData("results")]
    [InlineData("history")]
    public async Task APreview_IsNotFound_ForAnyoneWhoCantOpenTheRequest_ForADraft_AndForNothing(string tab)
    {
        await using var host = Host();
        var colleague = host.CreateClient().SignedInAs(Colleague, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewAuditTrail);
        await Body(await colleague.GetAsync($"{Base}/{ScheduledId}/preview?tab={tab}"), HttpStatusCode.NotFound);
        await Body(await AsRequester(host).GetAsync($"{Base}/{DraftId}/preview?tab={tab}"), HttpStatusCode.NotFound);
        await Body(await AsRequester(host).GetAsync($"{Base}/999999/preview?tab={tab}"), HttpStatusCode.NotFound);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task APreview_NeedsViewPermission_AKnownTab_AndTheAccessLog()
    {
        await using var host = Host();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().GetAsync($"{Base}/{ScheduledId}/preview")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(Requester, Client, "none").GetAsync($"{Base}/{ScheduledId}/preview")).StatusCode);
        foreach (var tab in new[] { "cost", "1" })
        {
            var refused = await Body(await AsRequester(host).GetAsync($"{Base}/{ScheduledId}/preview?tab={tab}"), HttpStatusCode.BadRequest);
            Assert.True(refused.GetProperty("errors").TryGetProperty("tab", out _));
        }

        Log(host).FailWith = new InvalidOperationException("down");
        var response = await AsRequester(host).GetAsync($"{Base}/{ScheduledId}/preview?tab=details");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Santos", await response.Content.ReadAsStringAsync());
    }

    // ---- The in-memory world ----

    private sealed class DetailWorld
    {
        public Dictionary<int, RequestDetailData> Requests { get; } = new()
        {
            [RequestId] = Data(RequestId, MedicalRequestStage.PendingApproval),
            [DraftId] = Data(DraftId, MedicalRequestStage.Draft),
            [ApprovedId] = Data(ApprovedId, MedicalRequestStage.Approved) with
            {
                History =
                [
                    new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester),
                    new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Submitted.AddHours(2), MedicalOfficer, "Fit to proceed."),
                ],
                Schedule = new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard"),
                Version = 812,
            },
            [ScheduledId] = Data(ScheduledId, MedicalRequestStage.Scheduled) with
            {
                Schedule = new RequestedScheduleData(
                    "2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 3, "+63 2 8812 5566", "bookings@healthfirst.example"),
                Confirmation = new ScheduleConfirmationData("WC-PEME-2026-10402", Submitted.AddDays(1), Requester, 1),
                Version = 815,
            },

            // S10: a Scheduled request from before Confirm Schedule existed, with no confirmation record.
            [LegacyScheduledId] = Data(LegacyScheduledId, MedicalRequestStage.Scheduled),

            // M3: checked in, one of its two tests finished.
            [CheckedInId] = Data(CheckedInId, MedicalRequestStage.InProgress) with
            {
                Schedule = new RequestedScheduleData(
                    "2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 3, "+63 2 8812 5566", "bookings@healthfirst.example"),
                Confirmation = new ScheduleConfirmationData("WC-PEME-2026-10402", Submitted.AddDays(1), Requester, 0),
                Examination = new ExaminationData(Submitted.AddDays(8), Requester, 2, 1),
                Version = 818,
            },

            // R4: results recorded, Fit with Restrictions, Conditionally Cleared; the report and certificate are final.
            [ResultsId] = Data(ResultsId, MedicalRequestStage.ForReview) with
            {
                Schedule = new RequestedScheduleData(
                    "2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 3, "+63 2 8812 5566", "bookings@healthfirst.example"),
                Confirmation = new ScheduleConfirmationData("WC-PEME-2026-10402", Submitted.AddDays(1), Requester, 0),
                Results = new ResultsData(
                    MedicalResult.FitWithRestrictions, MedicalClearance.ConditionallyCleared, "No work at heights.", Submitted.AddDays(8).AddHours(5),
                    new DateOnly(2027, 12, 15), Submitted.AddDays(8).AddHours(6), Requester, [ReportId, CertificateId], CertificateId),
                Version = 820,
            },

            // F10: finalized as Cleared; Valid Until has passed, so it reads as Expired.
            [FinalId] = Data(FinalId, MedicalRequestStage.Completed) with
            {
                Schedule = new RequestedScheduleData(
                    "2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 3, "+63 2 8812 5566", "bookings@healthfirst.example"),
                Confirmation = new ScheduleConfirmationData("WC-PEME-2026-10402", Submitted.AddDays(1), Requester, 0),
                Examination = new ExaminationData(Submitted.AddDays(2), Requester, 2, 2),
                Results = new ResultsData(
                    MedicalResult.FitToWork, MedicalClearance.Cleared, null, Submitted.AddDays(2).AddHours(5),
                    ExpiredOn, Submitted.AddDays(2).AddHours(6), Requester, [ReportId, CertificateId], CertificateId),
                History =
                [
                    new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester),
                    new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Submitted.AddHours(2), MedicalOfficer),
                    new(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, Submitted.AddDays(1), Requester),
                    new(MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, Submitted.AddDays(2), Requester),
                    new(MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, Submitted.AddDays(2).AddHours(6), Requester),
                    new(MedicalRequestStage.ForReview, MedicalRequestStage.Completed, Submitted.AddDays(3), MedicalOfficer),
                ],
                CompletedAt = Submitted.AddDays(3),
                Finalization = new FinalizationData(Submitted.AddDays(3), MedicalOfficer, "Released to the crewing team.", null, "Planning & Deployment"),
                Version = 824,
            },

            // F10: a Completed request from before finalizing existed keeps today's page.
            [LegacyCompletedId] = Data(LegacyCompletedId, MedicalRequestStage.Completed),
        };

        private static RequestDetailData Data(int id, MedicalRequestStage stage) => new(
            id, stage, "MR-2026-000231", stage == MedicalRequestStage.Draft ? null : "IMC-REQ-2026-000001",
            Requester, stage == MedicalRequestStage.Draft ? null : Requester,
            new CrewSummaryData(CrewMemberId, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
            new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), null,
            [new NamedReference(1, "PEME")],
            new DeploymentSummaryView("MV Pacific Star", new DateOnly(2027, 3, 1)),
            "HR – Manning & Deployment", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Urgent,
            CoverageType.PartiallyCovered, 60,
            stage == MedicalRequestStage.Draft ? null : Submitted,
            new DateOnly(2027, 2, 26), new DateOnly(2027, 2, 19), "HealthFirst Medical Center", 3, null, null,
            stage == MedicalRequestStage.Draft ? [] : [new StatusChangeView(MedicalRequestStage.Draft, stage, Submitted, Requester)]);
    }

    /// <summary>Decision 8, as the real store applies it: the creator, or an approver for anything but a draft.</summary>
    private sealed class WorldDetailStore(DetailWorld world) : IRequestDetailStore
    {
        public IReadOnlyList<ScheduledProcedureView> Procedures { get; set; } = [];

        public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult(
                world.Requests.TryGetValue(requestId, out var data)
                && (data.CreatedBy == viewer.UserId || (viewer.CanApprove && data.Stage != MedicalRequestStage.Draft))
                    ? data
                    : null);

        public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RequestDocumentData>>(requestId is ResultsId or FinalId
                ?
                [
                    new RequestDocumentData(
                        ReportId, "mer-santos.pdf", "Medical Examination Report", "application/pdf", 8, Submitted.AddDays(8).AddHours(4),
                        DocumentStage.MedicalExamination, DocumentSensitivity.Clinical),
                    new RequestDocumentData(
                        CertificateId, "clearance-santos.pdf", "Medical Clearance Certificate", "application/pdf", 8, Submitted.AddDays(8).AddHours(4),
                        DocumentStage.MedicalExamination, DocumentSensitivity.Clearance),
                ]
                : requestId == CheckedInId
                ?
                [
                    new RequestDocumentData(DocumentId, "passport.pdf", "Valid ID / Passport", "application/pdf", 8, Submitted.AddMinutes(-30)),
                    new RequestDocumentData(
                        ClinicalDocumentId, "cxr-santos.pdf", "Radiology Report", "application/pdf", 8, Submitted.AddDays(8).AddHours(1),
                        DocumentStage.MedicalExamination, DocumentSensitivity.Clinical),
                ]
                : [new RequestDocumentData(DocumentId, "passport.pdf", "Valid ID / Passport", "application/pdf", 8, Submitted.AddMinutes(-30), UploadedBy: Requester)]);

        public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScheduledProcedureView>>(requestId switch
            {
                ScheduledId =>
                [
                    new ScheduledProcedureView(1, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Scheduled),
                    new ScheduledProcedureView(7, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Pending),
                ],
                CheckedInId =>
                [
                    new ScheduledProcedureView(1, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Completed, Submitted.AddDays(8).AddHours(1)),
                    new ScheduledProcedureView(3, "Chest X-ray", ProcedureKind.Imaging, false, ProcedureStatus.InProgress),
                    new ScheduledProcedureView(7, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Pending),
                ],
                FinalId =>
                [
                    new ScheduledProcedureView(1, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Completed,
                        Submitted.AddDays(2).AddHours(1), Result: new ProcedureResultData("normal", "Normal", ResultStatus.Cleared)),
                    new ScheduledProcedureView(7, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Completed,
                        Submitted.AddDays(2).AddHours(5), Result: new ProcedureResultData("fit-to-work", null, ResultStatus.Cleared)),
                ],
                ResultsId =>
                [
                    new ScheduledProcedureView(1, "Medical History & Physical Exam", ProcedureKind.Examination, false, ProcedureStatus.Completed,
                        Submitted.AddDays(8).AddHours(1), Result: new ProcedureResultData("abnormal", "Abnormal", ResultStatus.Flagged)),
                    new ScheduledProcedureView(7, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, ProcedureStatus.Completed,
                        Submitted.AddDays(8).AddHours(5), Result: new ProcedureResultData("fit-with-restrictions", null, ResultStatus.Flagged)),
                ],
                _ => Procedures,
            });

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult(attachmentId switch
            {
                DocumentId => new IncludedDocumentFile(DocumentId, "passport.pdf", "application/pdf", 8, "key-31"),
                CertificateId when requestId == ResultsId =>
                    new IncludedDocumentFile(CertificateId, "clearance-santos.pdf", "application/pdf", 8, "key-31", DocumentSensitivity.Clearance),
                ClinicalDocumentId when requestId == CheckedInId =>
                    new IncludedDocumentFile(ClinicalDocumentId, "cxr-santos.pdf", "application/pdf", 8, "key-31", DocumentSensitivity.Clinical),
                _ => null,
            });

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [Requester] = "Ana Reyes" });

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApproverRole>>(
                [new ApproverRole(SystemRoles.Administrator, "Administrator"), new ApproverRole(SystemRoles.MedicalOfficer, "Medical Officer")]);

        public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(["Medical Officer"]);

        public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult(new RequestDetailsExtras(
                "Demo Maritime Services", Remarks, "Oiler", DeploymentStatus.Planned,
                [new RequestComponentView("Physical Examination", false), new RequestComponentView("Drug Test", true)]));
    }

    /// <summary>
    /// The Documents tab's reads: the checked-in request's passport (verified) and radiology report (clinical, not
    /// reviewed); the pending request's passport, rejected and replaced.
    /// </summary>
    private sealed class WorldDocumentsTab : IDocumentsTabStore
    {
        public Task<IReadOnlyList<RequirementData>> RequirementsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RequirementData>>(
                [new RequirementData(81, 12, "Valid ID / Passport", DocumentSensitivity.Standard, RequirementLevel.Required, null, RequirementApplicability.Applies, null, null, null, null, 1, 7u)]);

        public Task<IReadOnlyList<ReviewDocumentData>> DocumentsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReviewDocumentData>>(requestId switch
            {
                CheckedInId =>
                [
                    Passport(DocumentId, Submitted.AddMinutes(-30), DocumentVerificationStatus.Verified, null),
                    new ReviewDocumentData(
                        ClinicalDocumentId, "cxr-santos.pdf", 20, "Radiology Report", "application/pdf", 8, DocumentStage.MedicalExamination,
                        DocumentSensitivity.Clinical, Requester, Submitted.AddDays(8).AddHours(1), null, null, null, null, null, null, null, false, 9u),
                ],
                RequestId =>
                [
                    Passport(DocumentId, Submitted.AddMinutes(-30), DocumentVerificationStatus.Rejected, null),
                    Passport(ReplacementId, Submitted.AddHours(1), DocumentVerificationStatus.PendingReview, DocumentId),
                ],
                _ => [],
            });

        public Task<IReadOnlyList<string>> VerifierRolesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<string>>([]);

        private static ReviewDocumentData Passport(int id, DateTimeOffset at, DocumentVerificationStatus status, int? replaces) => new(
            id, "passport.pdf", 12, "Valid ID / Passport", "application/pdf", 8, DocumentStage.RequestCreation, DocumentSensitivity.Standard, Requester, at,
            status, status == DocumentVerificationStatus.PendingReview ? null : MedicalOfficer, null,
            status == DocumentVerificationStatus.Rejected ? "illegible" : null, status == DocumentVerificationStatus.Rejected ? "Illegible" : null,
            null, replaces, false, 3000u + (uint)id);
    }

    private sealed class ManilaCalendars : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }

    private sealed class WorldFiles : IFileStorage
    {
        public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(key == "key-31" ? new MemoryStream("%PDF-1.7"u8.ToArray()) : null);

        public Task<bool> TryDeleteAsync(string key, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    /// <summary>The recent-view lookup over the test log (one user per test; the window is tested in the database tests).</summary>
    private sealed class LoggedViews(RecordingAccessLog log) : IRequestViewHistory
    {
        public Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken) =>
            Task.FromResult(log.Entries.Any(e =>
                e.Event == AccessEvents.MedicalRequestViewed && e.Detail?.StartsWith($"request {requestId}:", StringComparison.Ordinal) == true));
    }
}
