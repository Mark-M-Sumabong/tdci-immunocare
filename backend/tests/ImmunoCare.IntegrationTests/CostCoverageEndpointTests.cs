using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The Cost &amp; Coverage tab, Module 3 (medical-request-detail.md, section 17.3): the endpoint with the real service and
/// permission claims over in-memory stores. The ViewCost gate (404, the refusal logged without an id), the tab in
/// <c>visibleTabs</c> only with ViewCost, amounts as strings, the empty state, cross-client and draft answers, and the
/// access log. The snapshot reads and "no other response carries an amount" are checked against a real database
/// (DatabaseTests, CostCoverageTests).
/// </summary>
public sealed class CostCoverageEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int OtherClient = 2;
    private const int Requester = 7;
    private const int CrewMemberId = 458;

    private const int PricedId = 4001;
    private const int UnpricedId = 4002;
    private const int DraftId = 4003;

    private static readonly DateTimeOffset Submitted = new(2026, 12, 7, 9, 30, 0, TimeSpan.FromHours(8));

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestDetailStore>(sp => new WorldStore(sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<ICostCoverageStore>(sp => new WorldCosts(sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<IRequestViewHistory>(sp => new LoggedViews(sp.GetRequiredService<RecordingAccessLog>()));
            services.AddScoped<IWorkingCalendars>(_ => new ManilaCalendar());
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient WithCost(WebApplicationFactory<Program> host, int client = Client) =>
        host.CreateClient().SignedInAs(Requester, client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewCost);

    private static HttpClient WithoutCost(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static async Task<JsonElement> Tab(HttpClient client, int id)
    {
        var response = await client.GetAsync($"{Base}/{id}/cost-coverage");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static JsonElement Section(JsonElement tab, string type) =>
        tab.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("type").GetString() == type).GetProperty("data");

    // ---- The tab ----

    [Fact]
    public async Task WithViewCost_TheTabHasEverySection_WithAmountsAsStrings()
    {
        await using var host = Host();

        var tab = await Tab(WithCost(host), PricedId);

        Assert.Equal(("default", "estimated", "PHP"), (tab.GetProperty("layout").GetString(), tab.GetProperty("basis").GetString(), tab.GetProperty("currency").GetString()));
        Assert.Equal(CostTabSectionTypes.Default, tab.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString()));
        Assert.All(tab.GetProperty("sections").EnumerateArray(), s => Assert.False(s.TryGetProperty("error", out _)));
        Assert.False(tab.TryGetProperty("crewMemberId", out _));

        var estimated = Section(tab, "costOverview").GetProperty("estimated");
        Assert.Equal((JsonValueKind.String, "7800.00", "PHP"), (estimated.GetProperty("amount").ValueKind, estimated.GetProperty("amount").GetString(), estimated.GetProperty("currency").GetString()));
        Assert.Equal(JsonValueKind.Null, Section(tab, "costOverview").GetProperty("actual").ValueKind);
        var coverage = Section(tab, "coverageDetails");
        Assert.Equal(("Covered", "10000.00", "2200.00"),
            (coverage.GetProperty("status").GetString(), coverage.GetProperty("limitPerRequest").GetProperty("amount").GetString(), coverage.GetProperty("remainingLimit").GetProperty("amount").GetString()));
        var rows = Section(tab, "costBreakdown").GetProperty("rows");
        Assert.Equal(["6500.00", "800.00", "500.00", "0.00"], rows.EnumerateArray().Select(r => r.GetProperty("estimated").GetProperty("amount").GetString()));
        Assert.Equal("HealthFirst Medical Center", rows[0].GetProperty("provider").GetString());
        Assert.Equal("83.3", Section(tab, "costDistribution").GetProperty("slices")[0].GetProperty("percent").GetString());
    }

    [Fact]
    public async Task ARequestWithoutASnapshot_SendsEverySectionWithoutData()
    {
        await using var host = Host();

        var tab = await Tab(WithCost(host), UnpricedId);

        Assert.All(tab.GetProperty("sections").EnumerateArray(), s => Assert.False(s.TryGetProperty("data", out _)));
    }

    [Fact]
    public async Task TheTab_IsInVisibleTabs_OnlyWithViewCost()
    {
        await using var host = Host();

        static async Task<string[]> TabsOf(HttpClient client)
        {
            var frame = await (await client.GetAsync($"{Base}/{PricedId}")).Content.ReadFromJsonAsync<JsonElement>();
            return [.. frame.GetProperty("visibleTabs").EnumerateArray().Select(t => t.GetString()!)];
        }

        Assert.Contains(RequestDetailTabs.CostCoverage, await TabsOf(WithCost(host)));
        Assert.DoesNotContain(RequestDetailTabs.CostCoverage, await TabsOf(WithoutCost(host)));
    }

    // ---- Access ----

    [Fact]
    public async Task WithoutViewCost_TheTabIsNotFound_AndTheRefusalIsLoggedWithoutTheRequest()
    {
        await using var host = Host();

        var response = await WithoutCost(host).GetAsync($"{Base}/{PricedId}/cost-coverage");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("7800", text, StringComparison.Ordinal);
        var denial = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, denial.Event);
        Assert.Equal($"GET api/medical-requests/{{id:int}}/cost-coverage: needs {Permissions.MedicalRequestsViewCost}", denial.Detail);
        Assert.DoesNotContain(PricedId.ToString(CultureInfo.InvariantCulture), denial.Detail, StringComparison.Ordinal);
        Assert.Null(denial.SubjectIds);
    }

    [Fact]
    public async Task WithoutTheViewPermission_TheTabIsForbidden_AndTheDenialLogged()
    {
        await using var host = Host();
        var client = host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewCost);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{PricedId}/cost-coverage")).StatusCode);
        var denial = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, denial.Event);
        Assert.Contains(Permissions.MedicalRequestsView, denial.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherClientsRequest_ADraft_AndAnUnknownRequest_AreNotFound_AndNotLogged()
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.NotFound, (await WithCost(host, OtherClient).GetAsync($"{Base}/{PricedId}/cost-coverage")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await WithCost(host).GetAsync($"{Base}/{DraftId}/cost-coverage")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await WithCost(host).GetAsync($"{Base}/9999/cost-coverage")).StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task OpeningTheTab_IsAViewOnceInTheWindow_AndACostViewEveryTime()
    {
        await using var alone = Host();
        var client = WithCost(alone);
        await Tab(client, PricedId);
        await Tab(client, PricedId);

        var entries = Log(alone).Entries;
        Assert.Equal(
            [(AccessEvents.MedicalRequestViewed, $"request {PricedId}: cost-coverage"), (AccessEvents.CostViewed, $"request {PricedId}: cost"), (AccessEvents.CostViewed, $"request {PricedId}: cost")],
            entries.Select(e => (e.Event, e.Detail)));
        Assert.All(entries, e => Assert.Equal([CrewMemberId], e.SubjectIds!));

        // After the page frame: no second view, but the costs are still recorded.
        await using var afterFrame = Host();
        var viewer = WithCost(afterFrame);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"{Base}/{PricedId}")).StatusCode);
        await Tab(viewer, PricedId);
        Assert.Equal([$"request {PricedId}: detail", $"request {PricedId}: cost"], Log(afterFrame).Entries.Select(e => e.Detail));
    }

    [Fact]
    public async Task ARefusalOrAnEmptyNotFound_IsNeverACostView()
    {
        await using var host = Host();

        await WithoutCost(host).GetAsync($"{Base}/{PricedId}/cost-coverage");
        await WithCost(host).GetAsync($"{Base}/{DraftId}/cost-coverage");

        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.CostViewed);
    }

    [Fact]
    public async Task IfTheLogCantBeWritten_NothingIsServed()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("The database is unreachable.");

        var response = await WithCost(host).GetAsync($"{Base}/{PricedId}/cost-coverage");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("costOverview", text, StringComparison.Ordinal);
        Assert.DoesNotContain("7800", text, StringComparison.Ordinal);
    }

    // ---- The world ----

    private static RequestDetailData Request(int id, MedicalRequestStage stage) => new(
        id, stage, "MR-2026-004000", stage == MedicalRequestStage.Draft ? null : "IMC-REQ-2026-004000",
        Requester, stage == MedicalRequestStage.Draft ? null : Requester,
        new CrewSummaryData(CrewMemberId, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
        new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), 5, [new NamedReference(1, "PEME")],
        null, "HR – Manning & Deployment", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Standard, CoverageType.CompanyCovered, null,
        stage == MedicalRequestStage.Draft ? null : Submitted, new DateOnly(2027, 2, 26), new DateOnly(2026, 12, 10), "HealthFirst Medical Center", 3,
        null, null,
        stage == MedicalRequestStage.Draft ? [] : [new StatusChangeView(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester, null)],
        new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 41));

    private static readonly Dictionary<int, RequestDetailData> Requests = new()
    {
        [PricedId] = Request(PricedId, MedicalRequestStage.PendingApproval),
        [UnpricedId] = Request(UnpricedId, MedicalRequestStage.PendingApproval),
        [DraftId] = Request(DraftId, MedicalRequestStage.Draft),
    };

    /// <summary>The seed's HealthFirst PEME prices (C3.1), company covered up to ₱10,000.00.</summary>
    private static MedicalRequestCostEstimate Estimate()
    {
        (string Code, string Name, decimal Price, bool Conditional)[] rows =
        [
            ("PEME-BASIC", "PEME Examination (Basic)", 6500m, false), ("DRUG-ALCOHOL", "Drug & Alcohol Test", 800m, true),
            ("SEAFARER-CERT", "Seafarer Medical Certificate", 500m, false), ("DIGITAL-RESULTS", "Digital Results to ImmunoCare", 0m, false),
        ];
        return new MedicalRequestCostEstimate
        {
            ClientId = Client, MedicalRequestId = PricedId, Sequence = 1, Reason = CostEstimateReason.Submitted, TakenAt = Submitted, TakenBy = Requester,
            PricedOn = new DateOnly(2026, 12, 7), ClinicId = 41, ClinicName = "HealthFirst Medical Center", PackageId = 1,
            CoverageType = CoverageType.CompanyCovered, PolicyName = "Company Medical (PEME)", PolicyVersion = 1, LimitPerRequest = 10000m,
            Total = 7800m, CompanyTotal = 7800m, CrewTotal = 0m,
            Items = [.. rows.Select((r, i) => new MedicalRequestCostEstimateItem
            {
                ClientId = Client, Position = i + 1, ItemCode = r.Code, ItemName = r.Name, IsConditional = r.Conditional,
                Price = r.Price, CompanyAmount = r.Price, CrewAmount = 0m,
            })],
        };
    }

    /// <summary>Client 1's requests, opened by their creator (decision 8); another client sees none.</summary>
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

    /// <summary>Client 1's snapshot of the priced request and its PEME benchmark; the other request has none.</summary>
    private sealed class WorldCosts(ICurrentClient currentClient) : ICostCoverageStore
    {
        public Task<IReadOnlyList<MedicalRequestCostEstimate>> EstimatesAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<MedicalRequestCostEstimate>>(currentClient.ClientId == Client && requestId == PricedId ? [Estimate()] : []);

        public Task<CostBenchmarkRange?> BenchmarkAsync(int purposeId, string currency, CancellationToken cancellationToken) =>
            Task.FromResult(currentClient.ClientId == Client ? new CostBenchmarkRange(7500m, 9000m) : null);
    }

    private sealed class ManilaCalendar : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }

    private sealed class LoggedViews(RecordingAccessLog log) : IRequestViewHistory
    {
        public Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken) =>
            Task.FromResult(log.Entries.Any(e =>
                e.Event == AccessEvents.MedicalRequestViewed && e.Detail?.StartsWith($"request {requestId}:", StringComparison.Ordinal) == true));
    }
}
