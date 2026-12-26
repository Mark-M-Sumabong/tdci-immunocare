using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// View Tracking, Module C1 (medical-request-tracking.md, section 4.2): <c>GET {id}/tracking</c> with the real services and
/// permission claims over in-memory stores and a fixed clock. Every status, two process definitions, what each viewer may
/// see and do, not found, and the access log. The scopes, links and assignee are checked in the database tests.
/// </summary>
public sealed class RequestTrackingViewEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Requester = 7;
    private const int MedicalOfficer = 9;
    private const int TeamReader = 11;
    private const int Stranger = 12;
    private const int CrewMemberId = 458;
    private const int RequestId = 3001;
    private const int PassportId = 31;
    private const int RadiologyId = 33;
    private const string Secret = "SECRET-CLINICAL-TEXT";

    // Monday 7 December 2026, Manila: drafted 08:30, submitted 09:30, approved 11:30. Tuesday 8 is a holiday; now is Wednesday noon.
    private static readonly DateTimeOffset DraftCreated = new(2026, 12, 7, 8, 30, 0, TimeSpan.FromHours(8));
    private static readonly DateTimeOffset Submitted = DraftCreated.AddHours(1);
    private static readonly DateTimeOffset Approved = Submitted.AddHours(2);
    private static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.FromHours(8));

    /// <summary>Another definition: its own names and owners, two working days a step.</summary>
    private static readonly IReadOnlyList<ProcessStep> Vaccination =
        [.. StandardProcessDefinition.Steps.Select(s => s with { Name = $"Vaccination: {s.Name}", ResponsibleRole = "Clinic nurse", TargetWorkingDays = 2m })];

    private readonly World world = new();

    private WebApplicationFactory<Program> Host(MedicalRequestStage stage, IReadOnlyList<ProcessStep>? steps = null)
    {
        world.Data = Request(stage);
        world.Steps = steps ?? StandardProcessDefinition.Steps;
        return factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestDetailStore>(sp => new DetailStore(world, sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<IProcessTrackingStore>(_ => world);
            services.AddScoped<IDocumentsTabStore>(_ => world);
            services.AddScoped<IRequestTrackingStore>(_ => new FactsStore(world));
            services.AddScoped<IRequestTrackingViewStore>(_ => world);
            services.AddScoped<IRequestAuditStore>(sp => new JournalStore(sp.GetRequiredService<RecordingAccessLog>()));
            services.AddScoped<IWorkingCalendars>(_ => world);
            services.AddSingleton<TimeProvider>(new FixedClock());
        }));
    }

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient As(WebApplicationFactory<Program> host, int user, params string[] permissions) =>
        host.CreateClient().SignedInAs(user, Client, [Permissions.MedicalRequestsView, .. permissions]);

    private static HttpClient AsRequester(WebApplicationFactory<Program> host, params string[] more) =>
        As(host, Requester, [Permissions.MedicalRequestsCreate, .. more]);

    private static async Task<JsonElement> View(HttpClient client)
    {
        var response = await client.GetAsync($"{Base}/{RequestId}/tracking");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string?[] Of(JsonElement array, string property) => [.. array.EnumerateArray().Select(e => e.GetProperty(property).GetString())];

    private static string[] Strings(JsonElement array) => [.. array.EnumerateArray().Select(e => e.GetString()!)];

    private static bool IsNull(JsonElement element, string property) => element.GetProperty(property).ValueKind == JsonValueKind.Null;

    // ---- Every status ----

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, "Completed,InProgress,Pending,Pending,Pending,Pending", 1, 17, "pending-approval", "approval-required", "pending")]
    [InlineData(MedicalRequestStage.Approved, "Completed,Completed,InProgress,Pending,Pending,Pending", 2, 33, "approved", "awaiting-clinic-scheduling", "pending")]
    [InlineData(MedicalRequestStage.Scheduled, "Completed,Completed,Completed,InProgress,Pending,Pending", 3, 50, "scheduled", "proceed-to-examination", "pending")]
    [InlineData(MedicalRequestStage.InProgress, "Completed,Completed,Completed,Completed,InProgress,Pending", 4, 67, "in-progress", "examination-in-progress", "pending")]
    [InlineData(MedicalRequestStage.ForReview, "Completed,Completed,Completed,Completed,Completed,InProgress", 5, 83, "for-review", "results-released", "released")]
    [InlineData(MedicalRequestStage.Completed, "Completed,Completed,Completed,Completed,Completed,Completed", 6, 100, "completed", "request-completed", "released")]
    [InlineData(MedicalRequestStage.Rejected, "Completed,Cancelled,Skipped,Skipped,Skipped,Skipped", 1, 17, "rejected", "request-rejected", "none")]
    [InlineData(MedicalRequestStage.Cancelled, "Completed,Completed,Completed,Cancelled,Skipped,Skipped", 3, 50, "cancelled", "request-cancelled", "none")]
    public async Task EveryStatus_HasEveryPart(
        MedicalRequestStage stage, string statuses, int completed, int percent, string key, string nextAction, string results)
    {
        await using var host = Host(stage);

        var view = await View(AsRequester(host));

        Assert.Equal((RequestId, stage.ToString()), (view.GetProperty("frame").GetProperty("id").GetInt32(), view.GetProperty("frame").GetProperty("status").GetString()));
        Assert.Equal(statuses, string.Join(",", Of(view.GetProperty("steps"), "status")));
        var progress = view.GetProperty("progress");
        Assert.Equal((completed, 6, percent), (progress.GetProperty("completed").GetInt32(), progress.GetProperty("total").GetInt32(), progress.GetProperty("percent").GetInt32()));
        Assert.Equal((stage.ToString(), key), (view.GetProperty("currentStatus").GetProperty("status").GetString(), view.GetProperty("currentStatus").GetProperty("key").GetString()));
        Assert.Equal(nextAction, view.GetProperty("nextAction").GetProperty("key").GetString());
        Assert.Equal(5, view.GetProperty("sla").GetProperty("targetWorkingDays").GetInt32());
        // The card and the frame's chip are worked out alike.
        Assert.Equal(view.GetProperty("frame").GetProperty("sla").GetProperty("status").GetString(), view.GetProperty("sla").GetProperty("status").GetString());
        // The final turnaround only once finalized, as on the Overview.
        Assert.Equal(stage == MedicalRequestStage.Completed, view.GetProperty("sla").TryGetProperty("actualDays", out _));
        Assert.Equal(results, view.GetProperty("documents").GetProperty("results").GetProperty("status").GetString());
        Assert.NotEmpty(view.GetProperty("activity").GetProperty("steps").EnumerateArray());

        // Reached steps have a time, open ones a plan, and the one in progress when it began; nothing has two.
        foreach (var step in view.GetProperty("steps").EnumerateArray())
        {
            var status = step.GetProperty("status").GetString();
            Assert.Equal(status is not ("Completed" or "Cancelled"), IsNull(step, "at"));
            Assert.Equal(status != "InProgress", IsNull(step, "since"));
            if (status is "Completed" or "Cancelled" or "Skipped")
            {
                Assert.True(IsNull(step, "plannedOn"));
            }
        }

        Assert.DoesNotContain(Secret, view.GetRawText());
    }

    // ---- Two process definitions ----

    [Fact]
    public async Task EachRequest_HasItsOwnProcesssNamesAndDates()
    {
        await using var peme = Host(MedicalRequestStage.Approved);
        var standard = (await View(AsRequester(peme))).GetProperty("steps");

        await using var other = Host(MedicalRequestStage.Approved, Vaccination);
        var vaccination = (await View(AsRequester(other))).GetProperty("steps");

        Assert.Equal(["Request Created", "Approval", "Clinic Scheduling", "Medical Examination", "Results & Clearance", "Fit-to-Work / Final"], Of(standard, "name"));
        Assert.All(Of(vaccination, "name"), name => Assert.StartsWith("Vaccination: ", name));
        Assert.Equal(Of(standard, "key"), Of(vaccination, "key"));
        // From the approval, over the holiday and the weekend; the examination has its appointment instead.
        Assert.Equal([null, null, "2026-12-09", "2026-12-15", "2026-12-11", "2026-12-14"], Of(standard, "plannedOn"));
        Assert.Equal([null, null, "2026-12-10", "2026-12-15", "2026-12-16", "2026-12-18"], Of(vaccination, "plannedOn"));
        Assert.Equal(Of(standard, "at"), Of(vaccination, "at"));
    }

    // ---- Who sees what ----

    [Fact]
    public async Task WithoutClinicalAccess_AClinicalDocumentIsAStageAndAStatus_AndTheOutcomeIsNowhere()
    {
        await using var host = Host(MedicalRequestStage.ForReview);

        var view = await View(AsRequester(host));

        var documents = view.GetProperty("documents").GetProperty("documents");
        Assert.Equal(2, documents.GetArrayLength());
        Assert.Equal("Valid ID / Passport", documents[0].GetProperty("documentType").GetString());
        Assert.Equal(["stage", "status", "restricted"], documents[1].EnumerateObject().Select(p => p.Name));
        var text = view.GetRawText();
        foreach (var hidden in new[] { "Radiology", "cxr-santos", "passport.pdf", "NotCleared", "not-cleared", "Unfit", Secret })
        {
            Assert.DoesNotContain(hidden, text, StringComparison.Ordinal);
        }

        Assert.False(view.GetProperty("frame").TryGetProperty("outcome", out _));
        Assert.Equal($"request {RequestId}: tracking", Assert.Single(Log(host).Entries).Detail);
    }

    [Fact]
    public async Task WithClinicalAccess_TheDocumentIsNamed_AndEveryLoadIsLogged()
    {
        await using var host = Host(MedicalRequestStage.ForReview);
        var client = As(host, MedicalOfficer, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments);

        var view = await View(client);
        await View(client);

        Assert.Equal("Radiology Report", view.GetProperty("documents").GetProperty("documents")[1].GetProperty("documentType").GetString());
        Assert.Equal("NotCleared", view.GetProperty("frame").GetProperty("outcome").GetProperty("clearance").GetString());
        Assert.Equal("not-cleared", view.GetProperty("nextAction").GetProperty("key").GetString());
        Assert.DoesNotContain("cxr-santos", view.GetRawText());
        var log = Log(host).Entries;
        (string, string?)[] each =
        [
            (AccessEvents.MedicalRequestViewed, $"request {RequestId}: tracking"),
            (AccessEvents.ClinicalDocumentsListed, $"request {RequestId}: attachments {RadiologyId}"),
        ];
        Assert.Equal([.. each, .. each], log.Select(e => (e.Event, e.Detail)));
        Assert.All(log, e => Assert.Equal([CrewMemberId], e.SubjectIds!));
    }

    [Fact]
    public async Task TheActivity_IsTheLastFiveAuditRows_WithoutViews_Costs_OrAnythingThisViewerCantRead()
    {
        await using var host = Host(MedicalRequestStage.ForReview);
        // Even someone who may read the access rows doesn't get them here.
        var client = AsRequester(host, Permissions.MedicalRequestsViewAuditTrail, Permissions.MedicalRequestsViewAccessLog);

        var activity = (await View(client)).GetProperty("activity");

        Assert.True(IsNull(activity, "steps"));
        Assert.True(activity.GetProperty("hasMore").GetBoolean());
        Assert.Equal(
            ["results.recorded", "examination.checked-in", "schedule.confirmed", "approval.approved", "request.submitted"],
            Of(activity.GetProperty("events"), "actionCode"));
        Assert.DoesNotContain("NotCleared", activity.GetRawText());
        var entries = Log(host).Entries;
        Assert.Equal([$"request {RequestId}: tracking", $"request {RequestId}: audit trail"], entries.Select(e => e.Detail));
        Assert.Equal((AccessEvents.AuditViewed, RequestEventCodes.AccessAuditViewed), (entries[1].Event, entries[1].Journal?.ActionCode));

        // The same rows and texts as the tab.
        var tab = await client.GetFromJsonAsync<JsonElement>($"{Base}/{RequestId}/audit?pageSize=20");
        var rows = tab.GetProperty("items").EnumerateArray().Where(e => e.GetProperty("category").GetString() != "Access").Take(5);
        Assert.Equal(rows.Select(e => e.GetRawText()), activity.GetProperty("events").EnumerateArray().Select(e => e.GetRawText()));
    }

    [Fact]
    public async Task WithoutTheAuditTrail_TheActivityIsWhatHappened_NewestFirst()
    {
        await using var host = Host(MedicalRequestStage.Cancelled);
        world.Activities = [new TrackingActivityFact(TrackingActivityKind.Assigned, 4, Approved.AddMinutes(5), "Ana Reyes", "Ben Cruz")];

        var activity = (await View(AsRequester(host))).GetProperty("activity");

        Assert.True(IsNull(activity, "events"));
        Assert.Equal(["medical-examination", "clinic-scheduled", "assigned-4", "approved", "created"], Of(activity.GetProperty("steps"), "key"));
        Assert.False(activity.GetProperty("hasMore").GetBoolean());
        var times = activity.GetProperty("steps").EnumerateArray().Select(r => r.GetProperty("at").GetDateTimeOffset()).ToList();
        Assert.Equal(times.OrderDescending(), times);
    }

    [Fact]
    public async Task TheAssignee_TheLinks_AndTheIssues_AreInTheAnswer()
    {
        await using var host = Host(MedicalRequestStage.PendingApproval);
        world.Assignee = new TrackingAssigneeView(14, "Ben Cruz", Submitted);
        world.Links = [new TrackingLinkView(3, RequestLinkRelations.FollowUpOf, 2990, "IMC-REQ-2026-002990", MedicalRequestStage.Completed, "PEME")];
        world.Requirements = [new RequirementData(81, 99, "Seaman's Book", DocumentSensitivity.Standard, RequirementLevel.Required, null, RequirementApplicability.Applies, null, null, null, null, 1, 7u)];

        var view = await View(AsRequester(host));

        Assert.Equal((14, "Ben Cruz"), (view.GetProperty("assignee").GetProperty("userId").GetInt32(), view.GetProperty("assignee").GetProperty("name").GetString()));
        var link = Assert.Single(view.GetProperty("links").EnumerateArray());
        Assert.Equal(("follow-up-of", 2990, "Completed"), (link.GetProperty("relation").GetString(), link.GetProperty("requestId").GetInt32(), link.GetProperty("status").GetString()));
        // Submitted on Monday with one working day to approve: overdue on Wednesday noon.
        Assert.Equal([RequestIssueCodes.DocumentMissing, RequestIssueCodes.ApprovalOverdue], Strings(view.GetProperty("issues")));

        world.Assignee = null;
        world.Links = [];
        var without = await View(AsRequester(host));
        Assert.True(IsNull(without, "assignee"));
        Assert.Empty(without.GetProperty("links").EnumerateArray());
    }

    // ---- What they can do ----

    private static readonly string[] TrackingPermissions =
    [
        Permissions.MedicalRequestsAssign, Permissions.MedicalRequestsSendCrewReminder, Permissions.MedicalRequestsLink,
        Permissions.MedicalRequestsViewCommunication, Permissions.MedicalRequestsManageNoteItems,
    ];

    [Fact]
    public async Task TheShortcuts_AreTheHeadersActions_ThenTrackingsOwn()
    {
        await using var host = Host(MedicalRequestStage.PendingApproval);

        var plain = await View(AsRequester(host));
        Assert.Equal(["edit", "cancel"], Strings(plain.GetProperty("shortcuts")));

        var all = await View(AsRequester(host, TrackingPermissions));
        Assert.Equal(["edit", "cancel", "assign", "remind-crew", "link", "add-note"], Strings(all.GetProperty("shortcuts")));
        Assert.Equal(["edit", "cancel"], Strings(all.GetProperty("frame").GetProperty("allowedActions")));

        // A reminder is a message: it needs the messages too.
        var noMessages = await View(AsRequester(host, Permissions.MedicalRequestsSendCrewReminder, Permissions.MedicalRequestsManageNoteItems));
        Assert.Equal(["edit", "cancel"], Strings(noMessages.GetProperty("shortcuts")));
    }

    [Fact]
    public async Task ATeamReader_AssignsRemindsAndLinks_AndNothingElse()
    {
        await using var host = Host(MedicalRequestStage.PendingApproval);

        var view = await View(As(host, TeamReader, [Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsEdit, .. TrackingPermissions]));

        Assert.Empty(view.GetProperty("frame").GetProperty("allowedActions").EnumerateArray());
        Assert.False(view.GetProperty("nextAction").GetProperty("yourTurn").GetBoolean());
        Assert.Equal(["assign", "remind-crew", "link"], Strings(view.GetProperty("shortcuts")));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task AClosedRequest_CanStillBeLinkedAndNoted(MedicalRequestStage stage)
    {
        await using var host = Host(stage);
        Assert.Equal(["link", "add-note"], Strings((await View(AsRequester(host, TrackingPermissions))).GetProperty("shortcuts")));
    }

    // ---- Not found, and the log ----

    [Fact]
    public async Task OutOfScope_AnotherCompany_ADraft_AndMissing_AreNotFound_AndNotLogged()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        string[] held = [Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewAuditTrail, Permissions.MedicalRequestsViewClinicalDocuments];
        async Task<HttpStatusCode> Get(int user, int client, int id) =>
            (await host.CreateClient().SignedInAs(user, client, held).GetAsync($"{Base}/{id}/tracking")).StatusCode;

        Assert.Equal(HttpStatusCode.NotFound, await Get(Stranger, Client, RequestId));
        Assert.Equal(HttpStatusCode.NotFound, await Get(Requester, 2, RequestId));
        Assert.Equal(HttpStatusCode.NotFound, await Get(Requester, Client, 999999));
        world.Data = Request(MedicalRequestStage.Draft);
        Assert.Equal(HttpStatusCode.NotFound, await Get(Requester, Client, RequestId));
        Assert.Empty(Log(host).Entries);

        // Nothing but the request itself was looked at.
        Assert.False(world.ReadMore);
    }

    [Fact]
    public async Task IfTheLogCantBeWritten_NothingIsServed()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        Log(host).FailWith = new InvalidOperationException("The database is unreachable.");

        var response = await AsRequester(host).GetAsync($"{Base}/{RequestId}/tracking");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Santos", await response.Content.ReadAsStringAsync());
    }

    // ---- The world ----

    private static List<StatusChangeView> History(MedicalRequestStage stage)
    {
        if (stage == MedicalRequestStage.Draft)
        {
            return [];
        }

        var last = stage switch
        {
            MedicalRequestStage.Rejected => MedicalRequestStage.PendingApproval,
            MedicalRequestStage.Cancelled => MedicalRequestStage.Scheduled,
            _ => stage,
        };
        var path = new List<StatusChangeView> { new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester) };
        (MedicalRequestStage To, DateTimeOffset At)[] steps =
        [
            (MedicalRequestStage.Approved, Approved), (MedicalRequestStage.Scheduled, Approved.AddHours(1)), (MedicalRequestStage.InProgress, Approved.AddHours(2)),
            (MedicalRequestStage.ForReview, Approved.AddHours(3)), (MedicalRequestStage.Completed, Approved.AddHours(4)),
        ];
        foreach (var (to, at) in steps.Take(RequestMilestones.Rank(last)))
        {
            path.Add(new StatusChangeView(path[^1].ToStatus, to, at, MedicalOfficer, Secret));
        }

        if (last != stage)
        {
            path.Add(new StatusChangeView(last, stage, Approved.AddHours(5), MedicalOfficer, Secret));
        }

        return path;
    }

    private static RequestDetailData Request(MedicalRequestStage stage)
    {
        var draft = stage == MedicalRequestStage.Draft;
        return new RequestDetailData(
            RequestId, stage, "MR-2026-003001", draft ? null : "IMC-REQ-2026-003001", Requester, draft ? null : Requester,
            new CrewSummaryData(CrewMemberId, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
            new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), null, [new NamedReference(1, "PEME")],
            null, "HR – Manning & Deployment", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Standard, CoverageType.CompanyCovered, null,
            draft ? null : Submitted, new DateOnly(2027, 2, 26), new DateOnly(2026, 12, 15), "HealthFirst Medical Center", 5,
            null, null, History(stage), new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard"))
        {
            Confirmation = stage == MedicalRequestStage.Scheduled ? new ScheduleConfirmationData("WC-1", Approved.AddHours(1), MedicalOfficer, 0) : null,
            Examination = stage == MedicalRequestStage.InProgress ? new ExaminationData(Approved.AddHours(2), MedicalOfficer, 2, 1) : null,
            Results = stage is MedicalRequestStage.ForReview or MedicalRequestStage.Completed
                ? new ResultsData(MedicalResult.Unfit, MedicalClearance.NotCleared, Secret, Approved.AddHours(3), null, Approved.AddHours(3), MedicalOfficer, [], null)
                : null,
            CompletedAt = stage == MedicalRequestStage.Completed ? Approved.AddHours(4) : null,
            Finalization = stage == MedicalRequestStage.Completed
                ? new FinalizationData(Approved.AddHours(4), MedicalOfficer, Secret, "Replacement requested", "Planning & Deployment")
                : null,
        };
    }

    private sealed class World : IProcessTrackingStore, IDocumentsTabStore, IRequestTrackingViewStore, IWorkingCalendars
    {
        public RequestDetailData Data { get; set; } = Request(MedicalRequestStage.Draft);
        public IReadOnlyList<ProcessStep> Steps { get; set; } = [];
        public IReadOnlyList<TrackingActivityFact> Activities { get; set; } = [];
        public IReadOnlyList<RequirementData> Requirements { get; set; } = [];
        public TrackingAssigneeView? Assignee { get; set; }
        public IReadOnlyList<TrackingLinkView> Links { get; set; } = [];

        /// <summary>Something beside the request was read.</summary>
        public bool ReadMore { get; private set; }

        private Task<T> Read<T>(T value)
        {
            ReadMore = true;
            return Task.FromResult(value);
        }

        public Task<ProcessTrackingData?> ReadAsync(int requestId, CancellationToken cancellationToken) =>
            Read<ProcessTrackingData?>(new(DraftCreated, ProcessSnapshotJson.Write(Steps)) { Activities = Activities });

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRoleNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Read<IReadOnlyDictionary<int, IReadOnlyList<string>>>(new Dictionary<int, IReadOnlyList<string>> { [MedicalOfficer] = ["Medical Officer"] });

        public Task<IReadOnlyList<RequirementData>> RequirementsAsync(int requestId, CancellationToken cancellationToken) => Read(Requirements);

        public Task<IReadOnlyList<ReviewDocumentData>> DocumentsAsync(int requestId, CancellationToken cancellationToken) => Read(Documents);

        public IReadOnlyList<ReviewDocumentData> Documents =>
        [
            new(PassportId, "passport.pdf", 12, "Valid ID / Passport", "application/pdf", 8, DocumentStage.RequestCreation, DocumentSensitivity.Standard,
                Requester, DraftCreated, DocumentVerificationStatus.Verified, MedicalOfficer, null, null, null, null, null, false, 7u),
            new(RadiologyId, "cxr-santos.pdf", 20, "Radiology Report", "application/pdf", 8, DocumentStage.MedicalExamination, DocumentSensitivity.Clinical,
                Requester, Approved.AddHours(2), null, null, null, null, null, null, null, false, 9u),
        ];

        public Task<IReadOnlyList<string>> VerifierRolesAsync(CancellationToken cancellationToken) => Read<IReadOnlyList<string>>([]);

        public Task<TrackingAssigneeView?> AssigneeAsync(int requestId, CancellationToken cancellationToken) => Read(Assignee);

        public Task<IReadOnlyList<TrackingLinkView>> LinksAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) => Read(Links);

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), [new DateOnly(2026, 12, 8)]));
    }

    /// <summary>Client 1's request: its creator, an approver, and a team member who only reads it.</summary>
    private sealed class DetailStore(World world, ICurrentClient currentClient) : IRequestDetailStore
    {
        public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
        {
            var data = world.Data;
            var found = currentClient.ClientId == Client && requestId == data.Id;
            return Task.FromResult(
                found && viewer.UserId == TeamReader && viewer.CanViewTeam && data.Stage != MedicalRequestStage.Draft ? data with { ReadOnly = true }
                : found && (viewer.UserId == Requester || (viewer.CanApprove && data.Stage != MedicalRequestStage.Draft)) ? data
                : null);
        }

        public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("View Tracking reads no attachment.");

        public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("View Tracking reads no procedure or result.");

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult<IncludedDocumentFile?>(null);

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [Requester] = "Ana Reyes", [MedicalOfficer] = "Dr. Cruz" });

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApproverRole>>([new ApproverRole(SystemRoles.MedicalOfficer, "Medical Officer")]);

        public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("View Tracking reads no remarks.");
    }

    /// <summary>The hub's facts about the same request; nothing else of the hub is used.</summary>
    private sealed class FactsStore(World world) : IRequestTrackingStore
    {
        public Task<IReadOnlyList<TrackingFacts>> FactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken)
        {
            var data = world.Data;
            return Task.FromResult<IReadOnlyList<TrackingFacts>>([new TrackingFacts(Assert.Single(requestIds), data.RequestedAt, data.History, new RequestIssueFacts(
                SlaCalculator.FactsFor(data.Stage, data.History, data.RequestedAt, data.CompletedAt, data.PurposeSlaTargetWorkingDays, data.Results?.RecordedAt),
                data.AppointmentDate, "Asia/Manila", EscalationOpen: false, world.Steps, world.Requirements, world.Documents))]);
        }

        public Task<TrackingPage> ListAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingSort sort, bool descending, int page, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<TrackingGroupPage> GroupsAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, int page, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<int, int>> GroupMembersAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, IReadOnlyCollection<int> keys, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<int>> IdsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<TrackingFilterOptionsView> FilterOptionsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<MedicalRequestStage, int>> StageCountsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<decimal>> TurnaroundDaysAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ClearedRequest>> ClearedAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<TrackingExportFacts>> ExportFactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<TrackingMatchData> MatchAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static MedicalRequestEvent Row(long id, string code, RequestEventCategory category, EventSensitivity sensitivity, string parameters = "{}") => new()
    {
        Id = id, ClientId = Client, MedicalRequestId = RequestId, ChainSeq = id, OccurredAt = Submitted.AddHours(id).ToUniversalTime(), ActionCode = code, Category = category,
        Sensitivity = sensitivity, Parameters = parameters, SearchText = code, ActorUserId = MedicalOfficer, ActorRoles = "Medical Officer", Channel = EventChannel.WebPortal,
        PrevHash = new byte[32], Hash = new byte[32],
    };

    private static readonly MedicalRequestEvent[] Journal =
    [
        Row(1, "draft.created", RequestEventCategory.Request, EventSensitivity.Standard),
        Row(2, "request.submitted", RequestEventCategory.Request, EventSensitivity.Standard, """{"number":"IMC-REQ-2026-003001"}"""),
        Row(3, "approval.approved", RequestEventCategory.Approval, EventSensitivity.Standard),
        Row(4, "schedule.confirmed", RequestEventCategory.Scheduling, EventSensitivity.Standard, """{"clinicId":41,"date":"2026-12-10","time":"09:00"}"""),
        Row(5, "cost.estimated", RequestEventCategory.Cost, EventSensitivity.Financial, """{"amount":"7800.00","currency":"PHP"}"""),
        Row(6, "examination.checked-in", RequestEventCategory.Examination, EventSensitivity.Standard),
        Row(7, "results.recorded", RequestEventCategory.Results, EventSensitivity.Clinical, """{"clearance":"NotCleared"}"""),
        Row(8, "access.request-viewed", RequestEventCategory.Access, EventSensitivity.Standard),
        Row(9, "access.audit-viewed", RequestEventCategory.Access, EventSensitivity.Standard),
    ];

    /// <summary>The journal, with the real store's order and what the viewer's query leaves out.</summary>
    private sealed class JournalStore(RecordingAccessLog log) : IRequestAuditStore
    {
        public Task<(IReadOnlyList<MedicalRequestEvent> Rows, int Total)> ListAsync(int requestId, AuditListQuery query, CancellationToken cancellationToken)
        {
            var rows = Journal
                .Where(e => (query.IncludeFinancial || e.Sensitivity != EventSensitivity.Financial) && (query.IncludeAccess || e.Category != RequestEventCategory.Access))
                .OrderByDescending(e => e.OccurredAt).ToList();
            return Task.FromResult<(IReadOnlyList<MedicalRequestEvent>, int)>(([.. rows.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)], rows.Count));
        }

        public Task<EventLookups> LookupsAsync(IReadOnlyCollection<MedicalRequestEvent> rows, CancellationToken cancellationToken) =>
            Task.FromResult(new EventLookups(
                new Dictionary<int, string> { [41] = "HealthFirst Medical Center" }, new Dictionary<int, string>(), new Dictionary<(ReasonList, string), string>()));

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [MedicalOfficer] = "Dr. Cruz" });

        public Task<bool> ViewLoggedSinceAsync(int requestId, int userId, string actionCode, DateTimeOffset since, CancellationToken cancellationToken) =>
            Task.FromResult(log.Entries.Any(e => e.Journal?.ActionCode == actionCode));

        public Task<IReadOnlyList<MedicalRequestVersion>> VersionsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<AccessLogRow>> ActorRowsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DateTimeOffset?> JournalStartedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, string?>> VersionRolesAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRolesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>> ContactNamesAsync(IReadOnlyCollection<(ExternalContactKind Kind, int Id)> contacts, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    }
}
