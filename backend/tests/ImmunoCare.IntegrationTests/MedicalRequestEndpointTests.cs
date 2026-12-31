using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Create Medical Request, Module 3: the /api/medical-requests endpoints with the real validation service and a
/// fake store (no database), permission checks, denial logging and access logging of crew members shown.
/// </summary>
public sealed class MedicalRequestEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int Crew = 458;
    private const int Purpose = 1;
    private const int Unit = 1;
    private const int Deployment = 31;
    private const int DraftId = 1012;

    private static readonly DateOnly Today = new(2026, 12, 5);

    private readonly FakeStore store = new();
    private readonly FakeLookups lookups = new();
    private readonly FakeServiceCoverageStore serviceCoverage = new();
    private readonly FakeClinicScheduleStore clinicSchedule = new(DraftId);
    private readonly FakeAttachmentStore attachments = new(DraftId);

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IMedicalRequestDraftStore>(_ => store);
            services.AddScoped<IMedicalRequestLookups>(_ => lookups);
            services.AddScoped<IMedicalRequestRecommendations, FakeRecommendations>();
            services.AddScoped<IServiceCoverageStore>(_ => serviceCoverage);
            services.AddScoped<IClinicScheduleStore>(_ => clinicSchedule);
            services.AddScoped<IAttachmentStore>(_ => attachments);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Creator(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(7, 1, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static object ValidBody(uint? version = null) => new
    {
        requestType = "MedicalService",
        requestTypeOtherText = (string?)null,
        crewMemberId = Crew,
        purposeId = Purpose,
        deploymentId = Deployment,
        priority = "Standard",
        requestingUnitId = Unit,
        targetCompletionDate = "2026-12-20",
        remarks = "  For PEME.  ",
        version,
    };

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/medical-requests/lookups/crew" },
        { "GET", "/api/medical-requests/lookups/purposes" },
        { "GET", "/api/medical-requests/lookups/requesting-units" },
        { "GET", $"/api/medical-requests/lookups/deployments?crewMemberId={Crew}" },
        { "GET", $"/api/medical-requests/recommendations?crewMemberId={Crew}&purposeId={Purpose}" },
        { "POST", "/api/medical-requests/drafts" },
        { "PUT", $"/api/medical-requests/drafts/{DraftId}" },
        { "GET", $"/api/medical-requests/drafts/{DraftId}" },
        { "DELETE", $"/api/medical-requests/drafts/{DraftId}" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task WithoutCreate_IsForbidden_Logged_AndTouchesNothing(string method, string path)
    {
        using var host = Host();
        // A viewer-like user: can see the module, but not create requests.
        using var client = host.CreateClient().SignedInAs(9, 1, Permissions.MedicalRequestsView, Permissions.DashboardView);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(ValidBody(1)) });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, store.Calls + lookups.Calls);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, entry.Event);
        Assert.StartsWith($"{method} api/medical-requests/", entry.Detail);
        Assert.EndsWith("needs medical-requests.create", entry.Detail);
        // The route template is logged, never ids or query values.
        Assert.DoesNotContain(Crew.ToString(), entry.Detail);
    }

    [Fact]
    public async Task WithoutView_IsForbidden()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(9, 1, Permissions.MedicalRequestsCreate);

        var response = await client.GetAsync("/api/medical-requests/lookups/purposes");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.EndsWith("needs medical-requests.view", Assert.Single(Log(host).Entries).Detail);
    }

    [Fact]
    public async Task NotSignedIn_Is401_AndNotLoggedAsDenied()
    {
        using var host = Host();
        using var client = host.CreateClient();

        var response = await client.GetAsync("/api/medical-requests/lookups/purposes");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task Denied_WhenTheLogFails_IsStill403()
    {
        using var host = Host();
        Log(host).FailWith = new InvalidOperationException("log database unreachable");
        using var client = host.CreateClient().SignedInAs(9, 1);

        var response = await client.GetAsync("/api/medical-requests/lookups/purposes");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DenialLogging_CoversOtherEndpoints()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(9, 1, Permissions.DashboardView);

        await client.GetAsync("/api/users");

        Assert.Equal("GET api/users: needs users.manage", Assert.Single(Log(host).Entries).Detail);
    }

    [Fact]
    public async Task CrewSearch_ReturnsAPage_LogsTheCrewShown_ButNotTheSearchText()
    {
        using var host = Host();
        using var client = Creator(host);

        var page = await client.GetFromJsonAsync<JsonElement>("/api/medical-requests/lookups/crew?search=%20santos%20&page=2&pageSize=10");

        Assert.Equal(new CrewSearch("santos", 2, 10), lookups.LastSearch);
        var item = page.GetProperty("items")[0];
        Assert.Equal("Santos, Jhiron (Crew ID: CRW-01458)", item.GetProperty("displayName").GetString());
        Assert.True(page.GetProperty("hasMore").GetBoolean());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.CrewSearched, SubjectTypes.CrewMember), (entry.Event, entry.SubjectType));
        Assert.Equal([Crew], entry.SubjectIds!);
        Assert.DoesNotContain("santos", entry.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task CrewSearch_WhenTheLogFails_ShowsNoCrew()
    {
        using var host = Host();
        Log(host).FailWith = new InvalidOperationException("log database unreachable");
        using var client = Creator(host);

        var response = await client.GetAsync("/api/medical-requests/lookups/crew");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Santos", await response.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("pageSize=51", "pageSize")]
    [InlineData("pageSize=0", "pageSize")]
    [InlineData("page=0", "page")]
    [InlineData("page=abc", "page")]
    public async Task CrewSearch_InvalidQuery_NamesTheParameter(string query, string key)
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.GetAsync($"/api/medical-requests/lookups/crew?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([key], await ErrorKeys(response));
        Assert.Equal(0, lookups.Calls);
    }

    [Fact]
    public async Task CrewSearch_TooLong_IsSearchError()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.GetAsync($"/api/medical-requests/lookups/crew?search={new string('a', 101)}");

        Assert.Equal(["search"], await ErrorKeys(response));
    }

    [Fact]
    public async Task PurposesAndUnits_AreListed()
    {
        using var host = Host();
        using var client = Creator(host);

        var purposes = await client.GetFromJsonAsync<JsonElement>("/api/medical-requests/lookups/purposes");
        var units = await client.GetFromJsonAsync<JsonElement>("/api/medical-requests/lookups/requesting-units");

        Assert.Equal("PEME", purposes[0].GetProperty("code").GetString());
        Assert.Equal("HR-MANNING", units[0].GetProperty("code").GetString());
        // Lists of codes and names show nobody: nothing to log.
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task Deployments_AreListed_WithStatusAsText()
    {
        using var host = Host();
        using var client = Creator(host);

        var deployments = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/lookups/deployments?crewMemberId={Crew}");

        var deployment = deployments[0];
        Assert.Equal(("Planned", "2026-03-15"), (deployment.GetProperty("status").GetString(), deployment.GetProperty("joiningDate").GetString()));
        Assert.Equal(Crew, lookups.LastDeploymentsFor);
    }

    [Fact]
    public async Task Deployments_WithoutCrewMember_IsBadRequest()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.GetAsync("/api/medical-requests/lookups/deployments");

        Assert.Equal(["crewMemberId"], await ErrorKeys(response));
    }

    [Fact]
    public async Task Recommendations_ForAVisibleCrewMember()
    {
        using var host = Host();
        using var client = Creator(host);

        var recommendation = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/recommendations?crewMemberId={Crew}&purposeId={Purpose}");

        Assert.Equal("procedures", recommendation.GetProperty("items")[0].GetProperty("code").GetString());
        Assert.False(recommendation.GetProperty("packageAvailable").GetBoolean());
    }

    [Fact]
    public async Task Recommendations_ForAnInvisibleCrewMember_IsNotFound()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.GetAsync($"/api/medical-requests/recommendations?crewMemberId=999&purposeId={Purpose}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Recommendations_WithoutParameters_NamesBoth()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.GetAsync("/api/medical-requests/recommendations");

        Assert.Equal(["crewMemberId", "purposeId"], await ErrorKeys(response));
    }

    [Fact]
    public async Task CreateDraft_Returns201_WithLocationAndNumber()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.PostAsJsonAsync("/api/medical-requests/drafts", ValidBody());

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/medical-requests/drafts/{DraftId}", response.Headers.Location!.AbsolutePath);
        var saved = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("MR-2026-000123", saved.GetProperty("requestNumber").GetString());
        Assert.Equal("Draft", saved.GetProperty("status").GetString());
        Assert.Equal(884213u, saved.GetProperty("version").GetUInt32());
        Assert.Equal("For PEME.", store.LastDetails!.Remarks);
        Assert.Equal(MedicalRequestType.Peme, store.LastDetails.ReportingType);
    }

    [Fact]
    public async Task CreateDraft_EmptyBody_NamesEveryRequiredField()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.PostAsync("/api/medical-requests/drafts", new StringContent("", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(
            ["crewMemberId", "priority", "purposeId", "requestType", "requestingUnitId", "targetCompletionDate"],
            await ErrorKeys(response));
        Assert.Null(store.LastDetails);
    }

    [Fact]
    public async Task CreateDraft_UnreadableValue_IsReportedUnderItsField()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.PostAsync(
            "/api/medical-requests/drafts",
            new StringContent("""{"requestType":"MedicalService","targetCompletionDate":"next friday"}""", Encoding.UTF8, "application/json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = problem.GetProperty("errors");
        Assert.Equal(["targetCompletionDate"], errors.EnumerateObject().Select(e => e.Name));
        Assert.Equal("This value is not valid.", errors.GetProperty("targetCompletionDate")[0].GetString());
        Assert.True(problem.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task CreateDraft_InvalidReferences_UseTheContractKeys()
    {
        using var host = Host();
        store.CrewAvailable = false;
        using var client = Creator(host);

        var response = await client.PostAsJsonAsync("/api/medical-requests/drafts", ValidBody());

        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        Assert.Equal("This crew member is not available.", errors.GetProperty("crewMemberId")[0].GetString());
    }

    [Fact]
    public async Task CreateDraft_IgnoresAVersion()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.PostAsJsonAsync("/api/medical-requests/drafts", ValidBody(version: 5));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task UpdateDraft_Returns200_WithTheNewVersion()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.PutAsJsonAsync($"/api/medical-requests/drafts/{DraftId}", ValidBody(version: 884213));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(884214u, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("version").GetUInt32());
        Assert.Equal((DraftId, 884213u), (store.LastUpdateId, store.LastUpdateVersion));
    }

    [Fact]
    public async Task UpdateDraft_WithoutVersion_IsBadRequest()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.PutAsJsonAsync($"/api/medical-requests/drafts/{DraftId}", ValidBody());

        Assert.Equal(["version"], await ErrorKeys(response));
    }

    [Theory]
    [InlineData(DraftSaveOutcome.StaleVersion, MedicalRequestsControllerCodes.StaleVersion)]
    [InlineData(DraftSaveOutcome.NotADraft, MedicalRequestsControllerCodes.NotADraft)]
    public async Task UpdateDraft_Conflicts_CarryACode(DraftSaveOutcome outcome, string code)
    {
        using var host = Host();
        store.UpdateOutcome = outcome;
        using var client = Creator(host);

        var response = await client.PutAsJsonAsync($"/api/medical-requests/drafts/{DraftId}", ValidBody(version: 1));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(code, problem.GetProperty("code").GetString());
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        Assert.True(problem.TryGetProperty("traceId", out _));
    }

    [Theory]
    [InlineData(DraftSaveOutcome.Saved, HttpStatusCode.NoContent, null)]
    [InlineData(DraftSaveOutcome.NotFound, HttpStatusCode.NotFound, null)]
    [InlineData(DraftSaveOutcome.NotADraft, HttpStatusCode.Conflict, MedicalRequestsControllerCodes.NotADraft)]
    [InlineData(DraftSaveOutcome.StaleVersion, HttpStatusCode.Conflict, MedicalRequestsControllerCodes.StaleVersion)]
    public async Task DiscardDraft_AnswersEachOutcome(DraftSaveOutcome outcome, HttpStatusCode status, string? code)
    {
        using var host = Host();
        store.UpdateOutcome = outcome;
        using var client = Creator(host);

        var response = await client.DeleteAsync($"/api/medical-requests/drafts/{DraftId}");

        Assert.Equal(status, response.StatusCode);
        if (code is not null)
        {
            Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task UpdateDraft_NotFound_Is404()
    {
        using var host = Host();
        store.UpdateOutcome = DraftSaveOutcome.NotFound;
        using var client = Creator(host);

        var response = await client.PutAsJsonAsync($"/api/medical-requests/drafts/{DraftId}", ValidBody(version: 1));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task GetDraft_ReturnsItWithLabels_AndLogsItsCrewMember()
    {
        using var host = Host();
        serviceCoverage.View = new ServiceCoverageView(
            [new SelectedServiceView(FakeServiceCoverageStore.Peme, "PEME", "PEME")],
            null,
            new NamedReference(FakeServiceCoverageStore.PemePackage, "Standard PEME Package"),
            CoverageType.PartiallyCovered,
            70,
            true,
            true);
        // Friday 27 February 2026: two days before the fake draft's joining date.
        clinicSchedule.Saved = (FakeClinicScheduleStore.HealthFirst, new DateOnly(2026, 2, 27), new TimeOnly(9, 0));
        attachments.Attach(1);
        using var client = Creator(host);

        var draft = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/drafts/{DraftId}");

        Assert.Equal("Santos, Jhiron (Crew ID: CRW-01458)", draft.GetProperty("crewMember").GetProperty("displayName").GetString());
        Assert.Equal("MedicalService", draft.GetProperty("requestType").GetString());
        Assert.Equal("Planned", draft.GetProperty("deployment").GetProperty("status").GetString());
        // Step 2 (section 11.5).
        Assert.Equal("PEME", Assert.Single(draft.GetProperty("services").EnumerateArray()).GetProperty("code").GetString());
        Assert.Equal(FakeServiceCoverageStore.PemePackage, draft.GetProperty("package").GetProperty("id").GetInt32());
        Assert.Equal("PartiallyCovered", draft.GetProperty("coverageType").GetString());
        Assert.Equal(70, draft.GetProperty("companySharePercent").GetInt32());
        Assert.True(draft.GetProperty("coverageOverriddenFromPolicy").GetBoolean());
        Assert.True(draft.GetProperty("serviceCoverageComplete").GetBoolean());
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("otherServiceText").ValueKind);
        // Step 3 (section 12.9).
        Assert.Equal("HealthFirst Medical Center", draft.GetProperty("clinic").GetProperty("name").GetString());
        Assert.Equal(("2026-02-27", "09:00", "Asia/Manila"), (
            draft.GetProperty("appointmentDate").GetString(),
            draft.GetProperty("appointmentStartTime").GetString(),
            draft.GetProperty("appointmentTimeZoneId").GetString()));
        Assert.Equal(ScheduleWarnings.CloseToJoining, Assert.Single(draft.GetProperty("scheduleWarnings").EnumerateArray()).GetProperty("code").GetString());
        Assert.False(draft.GetProperty("scheduleWarningsAcknowledged").GetBoolean());
        Assert.False(draft.GetProperty("clinicScheduleComplete").GetBoolean());
        // Step 4 (section 13.10).
        Assert.Equal("CRW-01458", draft.GetProperty("crewMember").GetProperty("employeeNumber").GetString());
        Assert.Equal("Crew Information Sheet", Assert.Single(draft.GetProperty("attachments").EnumerateArray()).GetProperty("documentType").GetProperty("name").GetString());
        Assert.Equal((1, 4), (draft.GetProperty("requiredDocuments").GetProperty("attachedCount").GetInt32(), draft.GetProperty("requiredDocuments").GetProperty("requiredCount").GetInt32()));
        Assert.False(draft.GetProperty("reviewAttachComplete").GetBoolean());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.MedicalRequestViewed, SubjectTypes.CrewMember), (entry.Event, entry.SubjectType));
        Assert.Equal([Crew], entry.SubjectIds!);
    }

    [Fact]
    public async Task GetDraft_NotFound_Is404_AndNotLogged()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.GetAsync("/api/medical-requests/drafts/5");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task GetDraft_WhenTheLogFails_ShowsNothing()
    {
        using var host = Host();
        Log(host).FailWith = new InvalidOperationException("log database unreachable");
        using var client = Creator(host);

        var response = await client.GetAsync($"/api/medical-requests/drafts/{DraftId}");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Santos", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task OtherEndpoints_NameFieldsInCamelCase()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(1, 1, Permissions.UsersManage);

        var response = await client.PutAsJsonAsync("/api/users/2/active", new { });

        Assert.Equal(["isActive"], await ErrorKeys(response));
    }

    private static async Task<IReadOnlyList<string>> ErrorKeys(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        return problem.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order(StringComparer.Ordinal).ToList();
    }

    private static readonly MedicalRequestDraftView StoredDraft = new(
        DraftId,
        "MR-2026-000123",
        MedicalRequestStage.Draft,
        884213,
        MedicalRequestKind.MedicalService,
        null,
        new CrewReference(Crew, "Santos, Jhiron (Crew ID: CRW-01458)", "CRW-01458"),
        new NamedReference(Purpose, "PEME (Pre-Employment Medical Examination)"),
        new DeploymentReference(Deployment, "MV Ocean Star", new DateOnly(2026, 3, 15), DeploymentStatus.Planned, "MV Ocean Star / Joining – Mar 15, 2026"),
        MedicalRequestPriority.Standard,
        new NamedReference(Unit, "HR – Manning & Deployment"),
        new DateOnly(2026, 12, 20),
        "For PEME.",
        new DateTimeOffset(2026, 12, 5, 9, 14, 0, TimeSpan.FromHours(8)),
        null);

    private sealed class FakeStore : IMedicalRequestDraftStore
    {
        public int Calls { get; private set; }

        public bool CrewAvailable { get; set; } = true;

        public DraftSaveOutcome UpdateOutcome { get; set; } = DraftSaveOutcome.Saved;

        public MedicalRequestDraftDetails? LastDetails { get; private set; }

        public int? LastUpdateId { get; private set; }

        public uint? LastUpdateVersion { get; private set; }

        public Task<DateOnly> GetClientTodayAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(Today);
        }

        public Task<DraftReferenceFacts> CheckReferencesAsync(ParsedDraft draft, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new DraftReferenceFacts(CrewAvailable, MedicalRequestType.Peme, true, true));
        }

        public Task<DraftSaved> CreateAsync(MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken)
        {
            Calls++;
            LastDetails = details;
            return Task.FromResult(new DraftSaved(DraftId, "MR-2026-000123", MedicalRequestStage.Draft, 884213));
        }

        public Task<DraftUpdateOutcome> UpdateAsync(int id, uint version, MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken)
        {
            Calls++;
            (LastUpdateId, LastUpdateVersion, LastDetails) = (id, version, details);
            return Task.FromResult(UpdateOutcome == DraftSaveOutcome.Saved
                ? new DraftUpdateOutcome(DraftSaveOutcome.Saved, new DraftSaved(id, "MR-2026-000123", MedicalRequestStage.Draft, version + 1))
                : new DraftUpdateOutcome(UpdateOutcome));
        }

        public Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(id == DraftId ? StoredDraft : null);
        }

        public Task<DraftDiscardOutcome> DiscardAsync(int id, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new DraftDiscardOutcome(UpdateOutcome, []));
        }
    }

    private sealed class FakeLookups : IMedicalRequestLookups
    {
        public int Calls { get; private set; }

        public CrewSearch? LastSearch { get; private set; }

        public int? LastDeploymentsFor { get; private set; }

        public Task<CrewPage> SearchCrewAsync(CrewSearch search, CancellationToken cancellationToken)
        {
            Calls++;
            LastSearch = search;
            return Task.FromResult(new CrewPage(
                [new CrewOption(Crew, "CRW-01458", "Santos", "Jhiron", "Able Seaman", "Santos, Jhiron (Crew ID: CRW-01458)")],
                search.Page,
                search.PageSize,
                HasMore: true));
        }

        public Task<IReadOnlyList<LookupOption>> ListPurposesAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<LookupOption>>([new LookupOption(Purpose, "PEME", "PEME (Pre-Employment Medical Examination)")]);
        }

        public Task<IReadOnlyList<LookupOption>> ListRequestingUnitsAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<LookupOption>>([new LookupOption(Unit, "HR-MANNING", "HR – Manning & Deployment")]);
        }

        public Task<IReadOnlyList<DeploymentOption>> ListDeploymentsAsync(int crewMemberId, CancellationToken cancellationToken)
        {
            Calls++;
            LastDeploymentsFor = crewMemberId;
            return Task.FromResult<IReadOnlyList<DeploymentOption>>(
                [new DeploymentOption(Deployment, "MV Ocean Star", "Able Seaman", new DateOnly(2026, 3, 15), DeploymentStatus.Planned, "MV Ocean Star / Joining – Mar 15, 2026")]);
        }
    }

    private sealed class FakeRecommendations : IMedicalRequestRecommendations
    {
        public Task<Recommendation?> GetAsync(int crewMemberId, int purposeId, CancellationToken cancellationToken) =>
            Task.FromResult(crewMemberId == Crew ? RecommendationRules.For("PEME") : null);
    }
}

/// <summary>The 409 codes, as constants usable in test attributes.</summary>
internal static class MedicalRequestsControllerCodes
{
    public const string StaleVersion = Api.Controllers.MedicalRequestsController.StaleVersionCode;
    public const string NotADraft = Api.Controllers.MedicalRequestsController.NotADraftCode;
}
