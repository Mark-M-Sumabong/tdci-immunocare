using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The Approvals queue over HTTP (medical-request-actions.md, Part 3, Module A2): permissions, parameters, answers and the
/// access log, with the real services over in-memory stores. Scoping, locking and saving are tested for real in the
/// database tests.
/// </summary>
public sealed class ApprovalsQueueEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Queue = "/api/approvals/queue";
    private const string Bulk = "/api/approvals/bulk";
    private const string View = Permissions.MedicalRequestsView;
    private const string Approve = Permissions.MedicalRequestsApprove;
    private const string ViewQueue = Permissions.MedicalRequestsViewApprovalsQueue;
    private const string BulkApprove = Permissions.MedicalRequestsBulkApprove;
    private const int Approver = 9;
    private const int Requester = 7;

    private readonly World world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IApprovalWorklistStore>(_ => world);
            services.AddScoped<IApprovalQueueStore>(_ => world);
            services.AddScoped<IApprovalSummaryStore>(_ => world);
            services.AddScoped<IApprovalsDashboardStore>(_ => world);
            services.AddScoped<IRequestDecisionStore>(_ => world);
            services.AddScoped<IRequestDetailStore>(_ => world);
            services.AddScoped<IRequestViewHistory>(_ => world);
            services.AddScoped<IWorkingCalendars>(_ => world);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient As(WebApplicationFactory<Program> host, int userId, params string[] permissions) =>
        host.CreateClient().SignedInAs(userId, 1, permissions);

    private static HttpClient AnApprover(WebApplicationFactory<Program> host) => As(host, Approver, View, Approve, ViewQueue, BulkApprove);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage PostBulk(object? body, string? key)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, Bulk) { Content = JsonContent.Create(body) };
        if (key is not null)
        {
            message.Headers.Add("Idempotency-Key", key);
        }

        return message;
    }

    private static object Items(string action, string? reason, params int[] ids) =>
        new { action, reason, items = ids.Select(id => new { requestId = id, version = World.Version }) };

    private static string NewKey() => Guid.NewGuid().ToString();

    // ---- Who may ask ----

    [Theory]
    [InlineData("GET", Queue, new[] { View, ViewQueue })]
    [InlineData("GET", Queue + "/filters", new[] { View, ViewQueue })]
    [InlineData("GET", "/api/approvals/dashboard", new[] { View, ViewQueue })]
    [InlineData("GET", "/api/medical-requests/1/approval/summary", new[] { View, Approve })]
    [InlineData("GET", "/api/medical-requests/1/approval", new[] { View })]
    [InlineData("POST", Bulk, new[] { View, Approve, BulkApprove })]
    public async Task EveryEndpoint_NeedsASignIn_AndEachOfItsPermissions(string method, string path, string[] needed)
    {
        await using var host = Host();
        HttpRequestMessage Request() => method == "POST" ? PostBulk(Items("approve", null, 1), NewKey()) : new HttpRequestMessage(HttpMethod.Get, path);

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Request())).StatusCode);
        foreach (var missing in needed)
        {
            string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != missing)];
            Assert.Equal(HttpStatusCode.Forbidden, (await As(host, Approver, others).SendAsync(Request())).StatusCode);
        }

        Assert.False(world.Read);
        Assert.Empty(world.Committed);
        Assert.Equal(HttpStatusCode.OK, (await As(host, Approver, needed).SendAsync(Request())).StatusCode);
    }

    // ---- The queue ----

    [Fact]
    public async Task TheQueue_IsLoggedWithTheCrewShown_AndNeverTheSearch()
    {
        await using var host = Host();

        var body = await Body(await AnApprover(host).GetAsync($"{Queue}?tab=pending&q=Santos&priority=critical&page=1&pageSize=10"), HttpStatusCode.OK);

        Assert.Equal([1, 2], body.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("requestId").GetInt32()));
        Assert.Equal("Pending", body.GetProperty("items")[0].GetProperty("status").GetString());
        var counts = body.GetProperty("counts");
        Assert.Equal((2, 4, 3, 2, 9), (counts.GetProperty("pending").GetInt32(), counts.GetProperty("approved").GetInt32(),
            counts.GetProperty("rejected").GetInt32(), counts.GetProperty("escalated").GetInt32(), counts.GetProperty("all").GetInt32()));
        Assert.Equal("Santos", world.Filter!.Text);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.RequestsListed, SubjectTypes.CrewMember), (entry.Event, entry.SubjectType));
        Assert.Equal([401, 402], entry.SubjectIds!.Order());
        Assert.DoesNotContain("Santos", entry.Detail);
    }

    [Theory]
    [InlineData("tab=mine")]
    [InlineData("priority=low")]
    [InlineData("sort=name")]
    [InlineData("tab=pending&sort=decided")]
    [InlineData("page=0")]
    [InlineData("pageSize=1000")]
    [InlineData("from=2026-12-20&to=2026-12-01")]
    [InlineData("department=x")]
    public async Task ABadParameter_Is400_AndReadsNothing(string query)
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.BadRequest, (await AnApprover(host).GetAsync($"{Queue}?{query}")).StatusCode);
        Assert.False(world.Read);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WhenTheAccessLogFails_NoNamesAreSent()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("No database.");
        var client = AnApprover(host);

        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync(Queue)).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync("/api/medical-requests/1/approval")).StatusCode);
    }

    [Fact]
    public async Task TheTilesAndTheFilters_NameNobody_SoAreNotLogged()
    {
        await using var host = Host();
        var client = AnApprover(host);

        var tiles = await Body(await client.GetAsync("/api/approvals/dashboard"), HttpStatusCode.OK);
        var filters = await Body(await client.GetAsync($"{Queue}/filters"), HttpStatusCode.OK);

        Assert.Equal(2, tiles.GetProperty("pending").GetProperty("count").GetInt32());
        Assert.Equal(JsonValueKind.Null, tiles.GetProperty("teamSla").ValueKind);
        Assert.Equal(JsonValueKind.Null, tiles.GetProperty("approvalTime").GetProperty("minutes").ValueKind);
        Assert.Equal("Crewing", filters.GetProperty("departments")[0].GetProperty("name").GetString());
        Assert.Empty(Log(host).Entries);
    }

    // ---- The preview ----

    [Fact]
    public async Task TheSummary_IsForWhoeverCouldDecideNow()
    {
        await using var host = Host();
        var client = AnApprover(host);

        var body = await Body(await client.GetAsync("/api/medical-requests/1/approval/summary"), HttpStatusCode.OK);
        Assert.Equal((World.Version, "Approve"), (body.GetProperty("version").GetUInt32(), body.GetProperty("suggestion").GetProperty("decision").GetString()));
        var viewed = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.MedicalRequestViewed, "request 1: approval summary"), (viewed.Event, viewed.Detail));

        // Reading it again inside the visit isn't another view.
        world.Viewed = true;
        await client.GetAsync("/api/medical-requests/1/approval/summary");
        Assert.Single(Log(host).Entries);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/medical-requests/999/approval/summary")).StatusCode);
        var decided = await Body(await client.GetAsync("/api/medical-requests/3/approval/summary"), HttpStatusCode.Conflict);
        Assert.Equal(DecisionCodes.NotPendingApproval, decided.GetProperty("code").GetString());
        Assert.Single(Log(host).Entries);

        var own = await Body(await As(host, Requester, View, Approve).GetAsync("/api/medical-requests/1/approval/summary"), HttpStatusCode.Forbidden);
        Assert.Equal(DecisionCodes.OwnRequest, own.GetProperty("code").GetString());
        Assert.Equal((AccessEvents.AccessDenied, "request 1: approval summary refused, own-request"), (Log(host).Entries[1].Event, Log(host).Entries[1].Detail));
    }

    [Fact]
    public async Task TheApprovalInfo_NamesTheRolesWhoDecide_WithoutTheAdministrator()
    {
        await using var host = Host();

        var body = await Body(await AnApprover(host).GetAsync("/api/medical-requests/1/approval"), HttpStatusCode.OK);

        Assert.Equal(["Medical Officer"], body.GetProperty("approverRoles").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal(["approve", "reject"], body.GetProperty("allowedActions").EnumerateArray().Select(r => r.GetString()));
        Assert.False(body.GetProperty("ownRequest").GetBoolean());
        Assert.Equal(HttpStatusCode.NotFound, (await AnApprover(host).GetAsync("/api/medical-requests/999/approval")).StatusCode);
    }

    // ---- Bulk ----

    [Fact]
    public async Task ABulkApproval_Answers200WithEachResult_AndLogsTheActionOnce()
    {
        await using var host = Host();
        world.NotPassing.Add(2);

        // 1 passes, 2 doesn't, 3 is decided, 4 is the approver's own, 5 is closed without a decision, 999 isn't theirs.
        var body = await Body(await AnApprover(host).SendAsync(PostBulk(Items("approve", null, 1, 2, 3, 4, 5, 999), NewKey())), HttpStatusCode.OK);

        Assert.Equal(
            [(1, "Decided", null), (2, "Skipped", BulkCodes.ChecklistNotPassed), (3, "Failed", BulkCodes.AlreadyDecided), (4, "Skipped", DecisionCodes.OwnRequest),
                (5, "Failed", ClosedRequests.Code), (999, "Failed", BulkCodes.NotFound)],
            body.GetProperty("results").EnumerateArray().Select(r =>
                (r.GetProperty("requestId").GetInt32(), r.GetProperty("outcome").GetString(), r.TryGetProperty("code", out var code) ? code.GetString() : null)));
        Assert.Equal("Test Officer", body.GetProperty("results")[2].GetProperty("decidedBy").GetString());
        Assert.False(body.GetProperty("results")[3].TryGetProperty("refusal", out _));
        Assert.Equal([1], world.Committed.Select(c => c.RequestId));
        Assert.Equal(
            [
                (AccessEvents.AccessDenied, "request 4: approve refused, own-request"),
                (AccessEvents.ClosedChangeRefused, "request 5: bulk approve refused, request-closed"),
                (AccessEvents.ApprovalsBulkDecided, "bulk approve: 1 decided, 2 skipped, 3 failed"),
            ],
            Log(host).Entries.Select(e => (e.Event, e.Detail)));
    }

    [Fact]
    public async Task TheReason_IsOnTheDecisions_AndNeverInTheLog_WhichCantHideTheResults()
    {
        await using var host = Host();
        var key = NewKey();
        await Body(await AnApprover(host).SendAsync(PostBulk(Items("reject", "Wrong purpose.", 1, 2), key)), HttpStatusCode.OK);

        Assert.Equal(["Wrong purpose.", "Wrong purpose."], world.Committed.Select(c => c.Details.Text));
        Assert.DoesNotContain(Log(host).Entries, e => e.Detail!.Contains("purpose", StringComparison.Ordinal));

        // The same key again, with the log down: the decisions are found, not repeated, and still told.
        Log(host).FailWith = new InvalidOperationException("No database.");
        var again = await Body(await AnApprover(host).SendAsync(PostBulk(Items("reject", "Wrong purpose.", 1, 2), key)), HttpStatusCode.OK);
        Assert.Equal(2, again.GetProperty("counts").GetProperty("decided").GetInt32());
        Assert.Equal(2, world.Committed.Count);
    }

    [Fact]
    public async Task ABadBulkAction_Is400_AndDecidesNothing()
    {
        await using var host = Host();
        var client = AnApprover(host);
        async Task<JsonElement> Refused(object? body, string? key) => await Body(await client.SendAsync(PostBulk(body, key)), HttpStatusCode.BadRequest);

        Assert.Equal(DecisionCodes.IdempotencyKey, (await Refused(Items("approve", null, 1), null)).GetProperty("code").GetString());
        Assert.Equal(BulkCodes.TooManyItems, (await Refused(Items("approve", null, [.. Enumerable.Range(1, 26)]), NewKey())).GetProperty("code").GetString());
        Assert.True((await Refused(Items("escalate", null, 1), NewKey())).GetProperty("errors").TryGetProperty("action", out _));
        Assert.True((await Refused(Items("reject", " ", 1), NewKey())).GetProperty("errors").TryGetProperty(DecisionFields.Reason, out _));
        await Refused(Items("approve", null), NewKey());
        await Refused(Items("approve", null, 1, 1), NewKey());
        await Refused(new { action = "approve", items = new object?[] { null } }, NewKey());
        await Refused(null, NewKey());
        Assert.Empty(world.Committed);
        Assert.Empty(Log(host).Entries);
    }

    // ---- X-17 on the existing endpoints ----

    [Fact]
    public async Task ASingleDecision_TooLate_SaysWhoseCameFirst()
    {
        await using var host = Host();
        async Task<JsonElement> Late(int id)
        {
            var message = new HttpRequestMessage(HttpMethod.Post, $"/api/medical-requests/{id}/approve") { Content = JsonContent.Create(new { version = World.Version }) };
            message.Headers.Add("Idempotency-Key", NewKey());
            return await Body(await AnApprover(host).SendAsync(message), HttpStatusCode.Conflict);
        }

        var decided = await Late(3);
        Assert.Equal((DecisionCodes.NotPendingApproval, "Approved", "Test Officer"),
            (decided.GetProperty("code").GetString(), decided.GetProperty("status").GetString(), decided.GetProperty("decidedBy").GetString()));
        Assert.Equal(World.DecidedAt, decided.GetProperty("decidedAt").GetDateTimeOffset());
        Assert.False((await Late(5)).TryGetProperty("decidedBy", out _));
    }

    /// <summary>
    /// Requests 1 and 2 wait, 3 is approved, 4 waits and is the approver's own, 5 was cancelled before a decision; nothing
    /// else can be opened.
    /// </summary>
    private sealed class World : IApprovalWorklistStore, IApprovalQueueStore, IApprovalSummaryStore, IApprovalsDashboardStore, IRequestDecisionStore, IRequestDetailStore,
        IRequestViewHistory, IWorkingCalendars
    {
        public const uint Version = 41;
        public static readonly DateTimeOffset DecidedAt = new(2026, 12, 20, 2, 0, 0, TimeSpan.Zero);
        private static readonly DateTimeOffset Submitted = new(2026, 12, 18, 2, 0, 0, TimeSpan.Zero);
        private static readonly RequestDecisionFact Earlier = new(true, DecidedAt, 12, "Test Officer");

        private readonly Dictionary<int, MedicalRequestStage> stages = new()
        {
            [1] = MedicalRequestStage.PendingApproval, [2] = MedicalRequestStage.PendingApproval, [3] = MedicalRequestStage.Approved,
            [4] = MedicalRequestStage.PendingApproval, [5] = MedicalRequestStage.Cancelled,
        };

        private readonly Dictionary<(int, Guid), MedicalRequestStage> keys = [];

        public bool Read { get; private set; }
        public bool Viewed { get; set; }
        public ApprovalsFilter? Filter { get; private set; }
        public HashSet<int> NotPassing { get; } = [];
        public List<(int RequestId, DecisionDetails Details)> Committed { get; } = [];

        private static int SubmitterOf(int id) => id == 4 ? Approver : Requester;

        // ---- The queue ----

        public Task<IReadOnlyList<PendingRequestFact>> PendingAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken)
        {
            (Read, Filter) = (true, filter);
            return Task.FromResult<IReadOnlyList<PendingRequestFact>>(
                [.. stages.Select(s => new PendingRequestFact(s.Key, s.Value, MedicalRequestPriority.Standard, SubmitterOf(s.Key), Submitted.AddHours(s.Key), null, []))]);
        }

        public Task<IReadOnlyDictionary<int, MedicalRequestPriority>> PrioritiesAsync(IReadOnlyCollection<int> requestIds, ApprovalsFilter filter, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, MedicalRequestPriority>>(new Dictionary<int, MedicalRequestPriority>());

        public Task<(IReadOnlyList<int> Ids, int Total)> PageAsync(ApprovalsListQuery query, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<(IReadOnlyList<int>, int)>(([3], 1));

        public Task<ApprovalsCounts> CountsAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult(new ApprovalsCounts(0, 4, 3, 2, 9));

        public Task<IReadOnlyList<ApprovalRequestRow>> RowsAsync(IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApprovalRequestRow>>([.. requestIds.Where(stages.ContainsKey).Select(id => new ApprovalRequestRow(
                id, $"IMC-REQ-2026-00000{id}", Version, stages[id], MedicalRequestPriority.Standard, 400 + id, "Santos, Ana", $"CR-{id}", new NamedReference(1, "PEME"),
                new NamedReference(2, "Crewing"), null, null, new DateOnly(2027, 1, 5), SubmitterOf(id), "Test Requester", Submitted, null, [], null,
                id == 3 ? Earlier : null, false, RequestAccess.Act))]);

        public Task<ApprovalsFilterOptionsView> FilterOptionsAsync(RequestScopeViewer viewer, CancellationToken cancellationToken)
        {
            Read = true;
            return Task.FromResult(new ApprovalsFilterOptionsView([new NamedReference(2, "Crewing")], [], []));
        }

        // ---- The change steps: none ----

        public Task<IReadOnlyList<ApprovalQueueFact>> PendingAsync(Approver approver, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ApprovalQueueFact>>([]);

        public Task<IReadOnlyList<EscalationQueueFact>> EscalationsAsync(Approver approver, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<EscalationQueueFact>>([]);

        public Task<IReadOnlyList<ApprovalDecidedItem>> DecidedByAsync(int userId, int limit, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) => Task.FromResult<IReadOnlySet<string>>(new HashSet<string>());

        public Task<WorkingCalendar> CalendarAsync(CancellationToken cancellationToken) => GetAsync(cancellationToken);

        // ---- The summary and the tiles ----

        public Task<ApprovalSummaryFacts?> FactsAsync(int requestId, RequestScopeViewer viewer, bool withClearance, CancellationToken cancellationToken)
        {
            Read = true;
            return Task.FromResult(stages.TryGetValue(requestId, out var stage)
                ? new ApprovalSummaryFacts(
                    requestId, Version, stage, SubmitterOf(requestId), 400 + requestId, CrewActive: true, "PEME", HasDepartment: true, [1], DeploymentStatus.Planned,
                    new DateOnly(2040, 3, 1), CoverageType.CompanyCovered, null, new CoverageDefault(CoverageType.CompanyCovered, null, default),
                    NotPassing.Contains(requestId) ? Clinic with { IsAccredited = false } : Clinic,
                    DateOnly.FromDateTime(DateTime.UtcNow).AddDays(30), new TimeOnly(9, 0), 0, [], [], null)
                : null);
        }

        private static readonly ClinicFacts Clinic = new(
            4, "WellCare", "Manila", IsActive: true, IsAccredited: true, [1],
            new ClinicCalendarFacts(
                "Asia/Manila", 60, 2, Enum.GetValues<DayOfWeek>().ToDictionary(d => d, _ => (IReadOnlyList<OpeningInterval>)[new(new(8, 0), new(17, 0))]), new HashSet<DateOnly>()));

        public Task<bool> HasUnitsAsync(int userId, CancellationToken cancellationToken) => Task.FromResult(false);

        public Task<ApprovalsDashboardFacts> FactsAsync(
            RequestScopeViewer viewer, RequestScope? teamScope, ApprovalsPeriods periods, WorkingCalendar calendar, CancellationToken cancellationToken)
        {
            Read = true;
            return Task.FromResult(new ApprovalsDashboardFacts(0, [], 0, 0, null));
        }

        // ---- Decisions, as the real store makes them ----

        public Task<IRequestDecisionSession?> BeginAsync(int requestId, int viewerUserId, CancellationToken cancellationToken) =>
            Task.FromResult<IRequestDecisionSession?>(stages.ContainsKey(requestId) ? new Session(this, requestId) : null);

        private sealed class Session(World world, int id) : IRequestDecisionSession
        {
            public DecisionState State => new(id, world.stages[id], Version, SubmitterOf(id), 1, 400 + id);

            public Task<MedicalRequestStage?> StatusDecidedByAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
                Task.FromResult(world.keys.TryGetValue((id, idempotencyKey), out var status) ? status : (MedicalRequestStage?)null);

            public Task<RequestDecisionFact?> EarlierDecisionAsync(CancellationToken cancellationToken) => Task.FromResult(id == 3 ? Earlier : null);

            public Task<IReadOnlyList<UnverifiedRequirement>> UnverifiedDocumentsAsync(CancellationToken cancellationToken) =>
                Task.FromResult<IReadOnlyList<UnverifiedRequirement>>([]);

            public Task<uint> CommitAsync(DecisionDetails details, OutboxEvent outbox, CancellationToken cancellationToken)
            {
                world.Committed.Add((id, details));
                world.stages[id] = details.Decision == RequestDecision.Approve ? MedicalRequestStage.Approved : MedicalRequestStage.Rejected;
                world.keys[(id, details.IdempotencyKey)] = world.stages[id];
                return Task.FromResult(Version + 1);
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }

        // ---- The rest ----

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApproverRole>>([new(SystemRoles.Administrator, "Administrator"), new(SystemRoles.MedicalOfficer, "Medical Officer")]);

        public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken) => Task.FromResult(Viewed);

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }
}
