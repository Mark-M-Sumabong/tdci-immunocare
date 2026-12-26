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
/// The Audit Trail, Module 3 (medical-request-detail.md, section 18): the endpoints with the real service and permission
/// claims over in-memory stores. The ViewAuditTrail and ViewAccessLog gates (404, the refusal logged without an id), the
/// rows each viewer gets, the filters, search and paging, versions, the access log, integrity passing, failing and
/// running, cross-client and draft answers, and the audit of the audit. The journal itself is checked against a real
/// database (DatabaseTests, RequestJournalTests).
/// </summary>
public sealed class AuditTrailEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int OtherClient = 2;
    private const int Requester = 7;
    private const int Approver = 8;
    private const int Doctor = 9;

    private const int RequestId = 5001;
    private const int DraftId = 5003;

    private static readonly DateTimeOffset Submitted = new(2026, 12, 7, 9, 30, 0, TimeSpan.FromHours(8));

    private WebApplicationFactory<Program> Host(IntegrityWorld? integrity = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestDetailStore>(sp => new WorldStore(sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<IRequestAuditStore>(sp => new WorldJournal(sp.GetRequiredService<ICurrentClient>(), sp.GetRequiredService<RecordingAccessLog>()));
            services.AddScoped<IRequestViewHistory>(_ => new NeverViewed());
            services.AddScoped<IWorkingCalendars>(_ => new ManilaCalendar());
            var world = integrity ?? new IntegrityWorld();
            services.AddSingleton(world);
            services.AddScoped<IAuditIntegrityStore>(sp => sp.GetRequiredService<IntegrityWorld>());
            services.AddScoped<IAuditIntegrityVerifier>(sp => sp.GetRequiredService<IntegrityWorld>());
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient As(WebApplicationFactory<Program> host, params string[] extra) =>
        host.CreateClient().SignedInAs(Requester, Client, [Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, .. extra]);

    private static HttpClient Auditor(WebApplicationFactory<Program> host, params string[] extra) =>
        As(host, [Permissions.MedicalRequestsViewAuditTrail, .. extra]);

    private static HttpClient FullAuditor(WebApplicationFactory<Program> host) => Auditor(
        host, Permissions.MedicalRequestsViewClinicalDocuments, Permissions.MedicalRequestsViewCost, Permissions.MedicalRequestsViewAccessLog);

    private static async Task<JsonElement> Json(HttpClient client, string url)
    {
        var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] Codes(JsonElement page) => [.. page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("actionCode").GetString()!)];

    private static JsonElement Item(JsonElement page, string code) =>
        page.GetProperty("items").EnumerateArray().Single(i => i.GetProperty("actionCode").GetString() == code);

    // ---- The list, per viewer ----

    [Fact]
    public async Task WithViewAuditTrailOnly_ClinicalRowsAreGeneric_AndCostAndAccessRowsAreAbsent()
    {
        await using var host = Host();

        var response = await Auditor(host).GetAsync($"{Base}/{RequestId}/audit");
        var text = await response.Content.ReadAsStringAsync();
        var page = JsonDocument.Parse(text).RootElement;

        Assert.Equal(["results.recorded", "schedule.confirmed", "approval.approved", "request.submitted"], Codes(page));
        Assert.Equal((1, 25, 4), (page.GetProperty("page").GetInt32(), page.GetProperty("pageSize").GetInt32(), page.GetProperty("total").GetInt32()));
        Assert.Equal(["Request", "Approval", "Scheduling", "Examination", "Results", "Documents", "Communication", "Actions", "System"],
            page.GetProperty("categories").EnumerateArray().Select(c => c.GetString()));

        var results = Item(page, "results.recorded");
        Assert.Equal(("results.recorded", "results.recorded.generic", 0),
            (results.GetProperty("labelKey").GetString(), results.GetProperty("detailKey").GetString(), results.GetProperty("params").EnumerateObject().Count()));
        Assert.DoesNotContain("Cleared", text, StringComparison.Ordinal);
        Assert.DoesNotContain("7800", text, StringComparison.Ordinal);

        // Names, not ids; the roles at the time of the action; the channel.
        var confirmed = Item(page, "schedule.confirmed");
        Assert.Equal("HealthFirst Medical Center", confirmed.GetProperty("params").GetProperty("clinic").GetString());
        Assert.False(confirmed.GetProperty("params").TryGetProperty("clinicId", out _));
        var by = confirmed.GetProperty("performedBy");
        Assert.Equal(("User", "Ben Cruz", "Medical Officer"),
            (by.GetProperty("kind").GetString(), by.GetProperty("name").GetString(), by.GetProperty("roles")[0].GetString()));
        Assert.Equal(("WebPortal", false, JsonValueKind.Null),
            (confirmed.GetProperty("channel").GetString(), confirmed.GetProperty("backfilled").GetBoolean(), confirmed.GetProperty("onBehalfOf").ValueKind));
    }

    [Fact]
    public async Task WithClinicalCostAndAccessLog_EveryRowIsThere_AndReadable()
    {
        await using var host = Host();

        var page = await Json(FullAuditor(host), $"{Base}/{RequestId}/audit");

        Assert.Equal(["access.request-viewed", "results.recorded", "cost.estimated", "schedule.confirmed", "approval.approved", "request.submitted"], Codes(page));
        Assert.Equal("Cleared", Item(page, "results.recorded").GetProperty("params").GetProperty("clearance").GetString());
        Assert.Equal("7800.00", Item(page, "cost.estimated").GetProperty("params").GetProperty("amount").GetString());
        Assert.Contains("Cost", page.GetProperty("categories").EnumerateArray().Select(c => c.GetString()));
        Assert.Contains("Access", page.GetProperty("categories").EnumerateArray().Select(c => c.GetString()));
    }

    [Fact]
    public async Task ViewClearance_ReadsTheOutcomeRows()
    {
        await using var host = Host();

        var page = await Json(Auditor(host, Permissions.MedicalRequestsViewClearance), $"{Base}/{RequestId}/audit");

        Assert.Equal("results.recorded", Item(page, "results.recorded").GetProperty("detailKey").GetString());
    }

    // ---- Filters, search and paging ----

    [Fact]
    public async Task TheFilters_SearchAndPaging_NarrowTheRows()
    {
        await using var host = Host();
        var client = Auditor(host);

        Assert.Equal(["schedule.confirmed"], Codes(await Json(client, $"{Base}/{RequestId}/audit?category=scheduling")));
        // 8 December on Manila's calendar: from 7 December 16:00 UTC to 8 December 16:00 UTC.
        Assert.Equal(["schedule.confirmed", "approval.approved"], Codes(await Json(client, $"{Base}/{RequestId}/audit?from=2026-12-08&to=2026-12-08")));
        Assert.Equal(["schedule.confirmed"], Codes(await Json(client, $"{Base}/{RequestId}/audit?q=HealthFirst")));
        // Search text holds standard values only: a clinical value never matches.
        Assert.Empty(Codes(await Json(client, $"{Base}/{RequestId}/audit?q=cleared")));

        var second = await Json(client, $"{Base}/{RequestId}/audit?page=2&pageSize=2");
        Assert.Equal(["approval.approved", "request.submitted"], Codes(second));
        Assert.Equal((2, 2, 4), (second.GetProperty("page").GetInt32(), second.GetProperty("pageSize").GetInt32(), second.GetProperty("total").GetInt32()));
        Assert.Equal(100, (await Json(client, $"{Base}/{RequestId}/audit?pageSize=500")).GetProperty("pageSize").GetInt32());
    }

    [Theory]
    [InlineData("category=nonsense")]
    [InlineData("category=Cost")]
    [InlineData("category=Access")]
    [InlineData("from=2026-12-09&to=2026-12-08")]
    public async Task AnInvalidFilter_IsABadRequest(string filter)
    {
        await using var host = Host();

        var response = await Auditor(host).GetAsync($"{Base}/{RequestId}/audit?{filter}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.AuditViewed);
    }

    // ---- Access ----

    [Fact]
    public async Task WithoutViewAuditTrail_EveryTabEndpointIsNotFound_TheRefusalLoggedWithoutTheRequest_AndTheTabIsHidden()
    {
        await using var host = Host();
        var client = As(host, Permissions.AuditView, Permissions.MedicalRequestsViewAccessLog);

        foreach (var (path, route) in new[] { ("audit", "audit"), ("versions", "versions"), ("access-log", "access-log") })
        {
            var response = await client.GetAsync($"{Base}/{RequestId}/{path}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.DoesNotContain("Ben Cruz", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            var denial = Log(host).Entries[^1];
            Assert.Equal(AccessEvents.AccessDenied, denial.Event);
            Assert.Equal($"GET api/medical-requests/{{id:int}}/{route}: needs {Permissions.MedicalRequestsViewAuditTrail}", denial.Detail);
            Assert.Null(denial.Journal);
        }

        var frame = await Json(client, $"{Base}/{RequestId}");
        Assert.DoesNotContain(RequestDetailTabs.AuditTrail, frame.GetProperty("visibleTabs").EnumerateArray().Select(t => t.GetString()));
        Assert.Contains(RequestDetailTabs.AuditTrail, (await Json(Auditor(host), $"{Base}/{RequestId}")).GetProperty("visibleTabs").EnumerateArray().Select(t => t.GetString()));
    }

    [Fact]
    public async Task WithoutTheViewPermission_TheListIsForbidden()
    {
        await using var host = Host();
        var client = host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsViewAuditTrail);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{RequestId}/audit")).StatusCode);
    }

    [Fact]
    public async Task AnotherClient_ADraft_AndAnUnknownRequest_AreNotFound_AndNothingIsLoggedAsViewed()
    {
        await using var host = Host();

        var other = host.CreateClient().SignedInAs(Requester, OtherClient, Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewAuditTrail);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Base}/{RequestId}/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Base}/{RequestId}/versions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Auditor(host).GetAsync($"{Base}/{DraftId}/audit")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Auditor(host).GetAsync($"{Base}/999999/audit")).StatusCode);
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.AuditViewed);
    }

    // ---- The audit of the audit ----

    [Fact]
    public async Task EveryRead_IsLogged_AndTheFirstOfAVisitIsJournalled()
    {
        await using var host = Host();
        var client = FullAuditor(host);

        await Json(client, $"{Base}/{RequestId}/audit");
        await Json(client, $"{Base}/{RequestId}/audit?page=2");
        await Json(client, $"{Base}/{RequestId}/versions");
        await Json(client, $"{Base}/{RequestId}/access-log");
        await Json(client, $"{Base}/{RequestId}/access-log?page=2");

        var reads = Log(host).Entries.Where(e => e.Event == AccessEvents.AuditViewed).ToList();
        Assert.Equal(
            ["request 5001: audit trail", "request 5001: audit trail", "request 5001: versions", "request 5001: access log", "request 5001: access log"],
            reads.Select(e => e.Detail));
        Assert.Equal(
            [RequestEventCodes.AccessAuditViewed, null, null, RequestEventCodes.AccessAccessLogViewed, null],
            reads.Select(e => e.Journal?.ActionCode));
        Assert.All(reads.Where(e => e.Journal is not null), e => Assert.Equal(RequestId, e.Journal!.RequestId));
    }

    [Fact]
    public async Task IfTheLogCantBeWritten_NothingIsServed()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("The database is unreachable.");

        var response = await FullAuditor(host).GetAsync($"{Base}/{RequestId}/audit");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Ben Cruz", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    // ---- Versions and the access log ----

    [Fact]
    public async Task TheVersions_AreNewestFirst_WithTheirFieldsAndAuthor()
    {
        await using var host = Host();

        var items = (await Json(Auditor(host), $"{Base}/{RequestId}/versions")).GetProperty("items");

        Assert.Equal(["1.1", "1.0"], items.EnumerateArray().Select(v => v.GetProperty("version").GetString()));
        // The roles at the time of the change (its journal row); the current ones only for a version without one.
        Assert.Equal(("edited", "priority,targetCompletionDate", "Ana Reyes", "Crewing Officer"),
            (items[0].GetProperty("changeKey").GetString(), string.Join(',', items[0].GetProperty("fields").EnumerateArray().Select(f => f.GetString())),
                items[0].GetProperty("by").GetProperty("name").GetString(), items[0].GetProperty("by").GetProperty("roles")[0].GetString()));
        Assert.Empty(items[1].GetProperty("fields").EnumerateArray());
        Assert.Equal("Requester", items[1].GetProperty("by").GetProperty("roles")[0].GetString());
    }

    [Fact]
    public async Task TheAccessLog_NeedsViewAccessLog_AndGroupsWhatTheViewerMaySee()
    {
        await using var host = Host();

        var refused = await Auditor(host).GetAsync($"{Base}/{RequestId}/access-log");
        Assert.Equal(HttpStatusCode.NotFound, refused.StatusCode);
        Assert.Equal($"GET api/medical-requests/{{id:int}}/access-log: needs {Permissions.MedicalRequestsViewAccessLog}", Log(host).Entries[^1].Detail);

        var log = await Json(Auditor(host, Permissions.MedicalRequestsViewAccessLog), $"{Base}/{RequestId}/access-log");
        Assert.Equal("2026-12-07", log.GetProperty("recordedFrom").GetString());
        var groups = log.GetProperty("items").EnumerateArray()
            .Select(g => $"{g.GetProperty("date").GetString()} {g.GetProperty("user").GetProperty("name").GetString()} {g.GetProperty("action").GetString()} {g.GetProperty("count").GetInt32()}")
            .ToList();
        // Without ViewCost, the approver's cost estimate on 8 December isn't counted.
        Assert.Equal(
            ["2026-12-11 Ana Reyes View 1", "2026-12-10 Dr. Lim Update 1", "2026-12-08 Ben Cruz Update 1", "2026-12-08 Ben Cruz Approve 1", "2026-12-07 Ana Reyes Create 1"],
            groups);
        Assert.Equal(5, log.GetProperty("total").GetInt32());
    }

    // ---- Integrity ----

    [Fact]
    public async Task TheIntegrity_IsNeverVerifiedWithoutACheck_AndShowsTheLatestOne()
    {
        var world = new IntegrityWorld();
        await using var host = Host(world);
        var client = Auditor(host);

        var none = await Json(client, "/api/audit/integrity");
        Assert.Equal((true, JsonValueKind.Null, 30L), (none.GetProperty("enabled").GetBoolean(), none.GetProperty("latest").ValueKind, none.GetProperty("newerRecords").GetInt64()));

        world.Latest = world.Check(IntegrityOutcome.Failed, recordsChecked: 11, failedSeq: 12, IntegrityFailureKind.Changed);
        var failed = await Json(client, "/api/audit/integrity");
        Assert.Equal(("Failed", 12L, "Changed"),
            (failed.GetProperty("latest").GetProperty("outcome").GetString(), failed.GetProperty("latest").GetProperty("failedSeq").GetInt64(),
                failed.GetProperty("latest").GetProperty("failureKind").GetString()));

        Assert.Equal(HttpStatusCode.Forbidden, (await As(host).GetAsync("/api/audit/integrity")).StatusCode);
        Assert.Contains(Log(host).Entries, e => e.Event == AccessEvents.AuditViewed && e.Detail == "integrity: latest check");
    }

    [Fact]
    public async Task VerifyingNow_StoresAndAnswersTheResult_LogsIt_AndOneRunsAtATime()
    {
        var world = new IntegrityWorld();
        await using var host = Host(world);
        var verifier = Auditor(host, Permissions.AuditVerifyIntegrity);

        Assert.Equal(HttpStatusCode.Forbidden, (await Auditor(host).PostAsync("/api/audit/integrity/verify", null)).StatusCode);

        world.Next = world.Check(IntegrityOutcome.Verified, recordsChecked: 30);
        var passed = await verifier.PostAsync("/api/audit/integrity/verify", null);
        Assert.Equal(HttpStatusCode.OK, passed.StatusCode);
        var view = await passed.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(("Verified", 30L, 0L),
            (view.GetProperty("latest").GetProperty("outcome").GetString(), view.GetProperty("latest").GetProperty("recordsChecked").GetInt64(), view.GetProperty("newerRecords").GetInt64()));
        Assert.Equal(Requester, world.RunBy);
        Assert.Equal("integrity check: Verified, 30 records", Log(host).Entries[^1].Detail);

        world.Next = world.Check(IntegrityOutcome.Failed, recordsChecked: 11, failedSeq: 12, IntegrityFailureKind.Changed);
        Assert.Equal(HttpStatusCode.OK, (await verifier.PostAsync("/api/audit/integrity/verify", null)).StatusCode);
        Assert.Equal("integrity check: Failed at record 12 (Changed), 11 records", Log(host).Entries[^1].Detail);

        world.Next = null;
        var running = await verifier.PostAsync("/api/audit/integrity/verify", null);
        Assert.Equal(HttpStatusCode.Conflict, running.StatusCode);
        Assert.Equal("application/problem+json", running.Content.Headers.ContentType?.MediaType);
        Assert.Equal(IntegrityCodes.CheckRunning, (await running.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    // ---- The world ----

    private static RequestDetailData Request(int id, MedicalRequestStage stage) => new(
        id, stage, "MR-2026-005000", stage == MedicalRequestStage.Draft ? null : "IMC-REQ-2026-005000",
        Requester, stage == MedicalRequestStage.Draft ? null : Requester,
        new CrewSummaryData(458, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
        new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), 5, [new NamedReference(1, "PEME")],
        null, "HR – Manning & Deployment", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Standard, CoverageType.CompanyCovered, null,
        stage == MedicalRequestStage.Draft ? null : Submitted, new DateOnly(2027, 2, 26), new DateOnly(2026, 12, 10), "HealthFirst Medical Center", 41,
        null, null,
        stage == MedicalRequestStage.Draft ? [] : [new StatusChangeView(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester, null)],
        new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 41));

    private static readonly Dictionary<int, RequestDetailData> Requests = new()
    {
        [RequestId] = Request(RequestId, MedicalRequestStage.PendingApproval),
        [DraftId] = Request(DraftId, MedicalRequestStage.Draft),
    };

    private static MedicalRequestEvent Row(
        long id, string code, RequestEventCategory category, EventSensitivity sensitivity, DateTimeOffset at, int actor, string roles, string parameters, string search) => new()
    {
        Id = id, ClientId = Client, MedicalRequestId = RequestId, ChainSeq = id, OccurredAt = at, ActionCode = code, Category = category,
        Sensitivity = sensitivity, Parameters = parameters, SearchText = search, ActorUserId = actor, ActorRoles = roles, Channel = EventChannel.WebPortal,
        PrevHash = new byte[32], Hash = new byte[32],
    };

    /// <summary>Request 5001's journal: submitted, approved, confirmed, its cost, the results, and a view.</summary>
    private static readonly MedicalRequestEvent[] Journal =
    [
        Row(1, "request.submitted", RequestEventCategory.Request, EventSensitivity.Standard, new(2026, 12, 7, 1, 30, 0, TimeSpan.Zero), Requester, "Requester",
            """{"number":"IMC-REQ-2026-005000"}""", "request submitted imc-req-2026-005000"),
        Row(2, "approval.approved", RequestEventCategory.Approval, EventSensitivity.Standard, new(2026, 12, 8, 2, 0, 0, TimeSpan.Zero), Approver, "Medical Officer",
            "{}", "request approved"),
        Row(3, "schedule.confirmed", RequestEventCategory.Scheduling, EventSensitivity.Standard, new(2026, 12, 8, 5, 0, 0, TimeSpan.Zero), Approver, "Medical Officer",
            """{"clinicId":41,"date":"2026-12-10","time":"09:00"}""", "schedule confirmed healthfirst medical center 2026-12-10 09:00"),
        Row(4, "cost.estimated", RequestEventCategory.Cost, EventSensitivity.Financial, new(2026, 12, 8, 5, 0, 1, TimeSpan.Zero), Approver, "Medical Officer",
            """{"amount":"7800.00","currency":"PHP"}""", "cost estimate updated"),
        Row(5, "results.recorded", RequestEventCategory.Results, EventSensitivity.Clinical, new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero), Doctor, "Medical Officer",
            """{"clearance":"Cleared"}""", "results recorded"),
        Row(6, "access.request-viewed", RequestEventCategory.Access, EventSensitivity.Standard, new(2026, 12, 11, 0, 0, 0, TimeSpan.Zero), Requester, "Requester",
            "{}", "request viewed"),
    ];

    /// <summary>The hub's preview (medical-request-tracking.md, section 4.2): the same rows as this viewer's tab, and logged as it is.</summary>
    [Fact]
    public async Task ThePreviewsHistory_HasTheTabsRowsForThisViewer_AndIsLoggedAsTheTab()
    {
        await using var host = Host();
        var full = await Json(Auditor(host), $"{Base}/{RequestId}/audit?pageSize=10");
        var already = Log(host).Entries.Count;

        var preview = await Json(Auditor(host), $"{Base}/{RequestId}/preview?tab=history");

        var section = Assert.Single(preview.GetProperty("sections").EnumerateArray());
        Assert.Equal("activityLog", section.GetProperty("type").GetString());
        Assert.Equal(full.GetProperty("items").GetRawText(), section.GetProperty("data").GetProperty("items").GetRawText());
        Assert.False(section.GetProperty("data").GetProperty("hasMore").GetBoolean());
        Assert.Equal(JsonValueKind.Null, preview.GetProperty("restricted").ValueKind);
        var entries = Log(host).Entries.Skip(already).ToList();
        Assert.Equal([$"request {RequestId}: preview", $"request {RequestId}: audit trail"], entries.Select(e => e.Detail));
        Assert.Equal(AccessEvents.AuditViewed, entries[1].Event);
        // The tab already wrote this visit's journal row.
        Assert.Null(entries[1].Journal);
    }

    [Fact]
    public async Task ThePreviewsHistory_JournalsTheVisit_AndIsNotFoundForAnotherClient()
    {
        await using var host = Host();
        await Json(Auditor(host), $"{Base}/{RequestId}/preview?tab=history");
        Assert.Equal(RequestEventCodes.AccessAuditViewed, Log(host).Entries[^1].Journal?.ActionCode);

        var other = host.CreateClient().SignedInAs(Requester, OtherClient, Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewAuditTrail);
        Assert.Equal(HttpStatusCode.NotFound, (await other.GetAsync($"{Base}/{RequestId}/preview?tab=history")).StatusCode);
    }

    /// <summary>Client 1's request, opened by its creator (decision 8); another client sees none.</summary>
    private sealed class WorldStore(ICurrentClient currentClient) : IRequestDetailStore
    {
        public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult(
                currentClient.ClientId == Client && Requests.TryGetValue(requestId, out var data) && data.CreatedBy == viewer.UserId ? data : null);

        public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RequestDocumentData>>([]);

        public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScheduledProcedureView>>([]);

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult<IncludedDocumentFile?>(null);

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [Requester] = "Ana Reyes" });

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApproverRole>>([new ApproverRole(SystemRoles.MedicalOfficer, "Medical Officer")]);

        public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult(new RequestDetailsExtras("Demo Maritime Services", null, null, null, []));
    }

    /// <summary>The journal in memory, with the real store's filters; a view counts as journalled once the log carried it.</summary>
    private sealed class WorldJournal(ICurrentClient currentClient, RecordingAccessLog log) : IRequestAuditStore
    {
        private IEnumerable<MedicalRequestEvent> Mine(int requestId) =>
            currentClient.ClientId == Client ? Journal.Where(e => e.MedicalRequestId == requestId) : [];

        public Task<(IReadOnlyList<MedicalRequestEvent> Rows, int Total)> ListAsync(int requestId, AuditListQuery query, CancellationToken cancellationToken)
        {
            var rows = Mine(requestId)
                .Where(e => query.IncludeFinancial || e.Sensitivity != EventSensitivity.Financial)
                .Where(e => query.IncludeAccess || e.Category != RequestEventCategory.Access)
                .Where(e => query.Category is not { } category || e.Category == category)
                .Where(e => query.FromUtc is not { } from || e.OccurredAt >= from)
                .Where(e => query.ToUtc is not { } to || e.OccurredAt < to)
                .Where(e => query.Search is not { } search || e.SearchText.Contains(search, StringComparison.Ordinal))
                .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
                .ToList();
            return Task.FromResult<(IReadOnlyList<MedicalRequestEvent>, int)>(
                ([.. rows.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)], rows.Count));
        }

        public Task<IReadOnlyList<MedicalRequestVersion>> VersionsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MedicalRequestVersion>>(currentClient.ClientId == Client && requestId == RequestId
                ?
                [
                    new() { ClientId = Client, MedicalRequestId = RequestId, Major = 1, Minor = 1, ChangeKey = "edited", Fields = "priority,targetCompletionDate",
                        ActorUserId = Requester, OccurredAt = Submitted.AddHours(2), SourceKey = "edit:1" },
                    new() { ClientId = Client, MedicalRequestId = RequestId, Major = 1, Minor = 0, ChangeKey = "submitted", Fields = "",
                        ActorUserId = Requester, OccurredAt = Submitted, SourceKey = "status:1" },
                ]
                : []);

        public Task<IReadOnlyList<AccessLogRow>> ActorRowsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AccessLogRow>>(
                [.. Mine(requestId).Select(e => new AccessLogRow(e.ActorUserId!.Value, e.OccurredAt, e.ActionCode, e.Category, e.Sensitivity))]);

        public Task<DateTimeOffset?> JournalStartedAsync(CancellationToken cancellationToken) =>
            Task.FromResult<DateTimeOffset?>(currentClient.ClientId == Client ? Journal[0].OccurredAt : null);

        public Task<EventLookups> LookupsAsync(IReadOnlyCollection<MedicalRequestEvent> rows, CancellationToken cancellationToken) =>
            Task.FromResult(new EventLookups(
                new Dictionary<int, string> { [41] = "HealthFirst Medical Center" }, new Dictionary<int, string>(), new Dictionary<(ReasonList, string), string>()));

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(
                new Dictionary<int, string> { [Requester] = "Ana Reyes", [Approver] = "Ben Cruz", [Doctor] = "Dr. Lim" }
                    .Where(p => userIds.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value));

        public Task<IReadOnlyDictionary<string, string?>> VersionRolesAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<string, string?>>(new Dictionary<string, string?> { ["edit:1"] = "Crewing Officer" });

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRolesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, IReadOnlyList<string>>>(new Dictionary<int, IReadOnlyList<string>>
            {
                [Requester] = ["Requester"], [Approver] = ["Medical Officer"], [Doctor] = ["Medical Officer"],
            });

        public Task<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>> ContactNamesAsync(
            IReadOnlyCollection<(ExternalContactKind Kind, int Id)> contacts, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>>(new Dictionary<(ExternalContactKind Kind, int Id), string>());

        public Task<bool> ViewLoggedSinceAsync(int requestId, int userId, string actionCode, DateTimeOffset since, CancellationToken cancellationToken) =>
            Task.FromResult(log.Entries.Any(e => e.Journal is { } journal && journal.RequestId == requestId && journal.ActionCode == actionCode));
    }

    /// <summary>The client's integrity: the latest check, a head of 30, and what the next check finds (null: one is running).</summary>
    public sealed class IntegrityWorld : IAuditIntegrityStore, IAuditIntegrityVerifier
    {
        private const long Head = 30;

        public AuditIntegrityCheck? Latest { get; set; }

        public AuditIntegrityCheck? Next { get; set; }

        public int? RunBy { get; private set; }

        public AuditIntegrityCheck Check(IntegrityOutcome outcome, long recordsChecked, long? failedSeq = null, IntegrityFailureKind? kind = null) => new()
        {
            ClientId = Client, StartedAt = Submitted, FinishedAt = Submitted.AddSeconds(2), Outcome = outcome, RecordsChecked = recordsChecked,
            HeadSeq = recordsChecked, FailedSeq = failedSeq, FailureKind = kind,
        };

        public Task<AuditIntegrityCheck?> LatestAsync(CancellationToken cancellationToken) => Task.FromResult(Latest);

        public Task<long> HeadSeqAsync(CancellationToken cancellationToken) => Task.FromResult(Head);

        public Task<AuditIntegrityCheck?> VerifyAsync(int? runBy, CancellationToken cancellationToken)
        {
            RunBy = runBy;
            if (Next is { } next)
            {
                Latest = next;
            }

            return Task.FromResult(Next);
        }
    }

    private sealed class ManilaCalendar : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }

    private sealed class NeverViewed : IRequestViewHistory
    {
        public Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken) => Task.FromResult(false);
    }
}
