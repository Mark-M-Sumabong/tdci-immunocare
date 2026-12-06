using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Create Medical Request Step 2, Module 3: the Service &amp; Coverage endpoints with the real validation service and
/// fake stores (no database), permission checks and denial logging.
/// </summary>
public sealed class ServiceCoverageEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int Crew = 458;
    private const int Purpose = 1;
    private const int DraftId = 1012;

    private readonly FakeServiceCoverageStore store = new();
    private readonly FakeServiceCoverageLookups lookups = new();
    private readonly FakePackageRecommendations recommendations = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IServiceCoverageStore>(_ => store);
            services.AddScoped<IServiceCoverageLookups>(_ => lookups);
            services.AddScoped<IPackageRecommendations>(_ => recommendations);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Creator(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(7, 1, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static object Body(
        string mode = "advance",
        int[]? services = null,
        string? otherServiceText = null,
        int? packageId = FakeServiceCoverageStore.PemePackage,
        string? coverageType = "CompanyCovered",
        int? companySharePercent = null,
        uint? version = 884213) => new
    {
        version,
        mode,
        serviceTypeIds = services ?? [FakeServiceCoverageStore.Peme],
        otherServiceText,
        packageId,
        coverageType,
        companySharePercent,
    };

    private static Task<HttpResponseMessage> Put(HttpClient client, object body, int id = DraftId) =>
        client.PutAsJsonAsync($"/api/medical-requests/drafts/{id}/service-coverage", body);

    private static async Task<Dictionary<string, string[]>> Errors(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors");
        return errors.EnumerateObject().ToDictionary(e => e.Name, e => e.Value.EnumerateArray().Select(m => m.GetString()!).ToArray());
    }

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/api/medical-requests/lookups/service-types" },
        { "GET", $"/api/medical-requests/lookups/packages?serviceTypeIds=1&purposeId={Purpose}" },
        { "GET", $"/api/medical-requests/lookups/packages/{FakeServiceCoverageStore.PemePackage}" },
        { "GET", $"/api/medical-requests/coverage-default?crewMemberId={Crew}&purposeId={Purpose}" },
        { "GET", $"/api/medical-requests/recommendations/package?crewMemberId={Crew}&purposeId={Purpose}" },
        { "PUT", $"/api/medical-requests/drafts/{DraftId}/service-coverage" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task WithoutCreate_IsForbidden_Logged_AndTouchesNothing(string method, string path)
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(9, 1, Permissions.MedicalRequestsView, Permissions.DashboardView);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(Body()) });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, store.Calls + lookups.Calls + recommendations.Calls);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, entry.Event);
        Assert.EndsWith("needs medical-requests.create", entry.Detail);
        Assert.DoesNotContain(Crew.ToString(), entry.Detail);
    }

    [Fact]
    public async Task WithoutView_IsForbidden_AndLogged()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(9, 1, Permissions.MedicalRequestsCreate);

        var response = await Put(client, Body());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("PUT api/medical-requests/drafts/{id:int}/service-coverage: needs medical-requests.view", Assert.Single(Log(host).Entries).Detail);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Advance_Complete_IsSaved_WithTheNewVersion()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await Put(client, Body());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(884214u, saved.GetProperty("version").GetUInt32());
        Assert.Equal("Draft", saved.GetProperty("status").GetString());
        Assert.Equal((DraftId, 884213u), (store.LastUpdateId, store.LastUpdateVersion));
        var details = store.LastDetails!;
        Assert.Equal(FakeServiceCoverageStore.Peme, Assert.Single(details.Services).ServiceTypeId);
        Assert.Equal((FakeServiceCoverageStore.PemePackage, CoverageType.CompanyCovered), (details.PackageId, details.CoverageType));
        // Company Covered is the client's policy default.
        Assert.False(details.OverriddenFromPolicy);
    }

    [Fact]
    public async Task Draft_SavesAnIncompleteStep()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await Put(client, Body(mode: "draft", services: [FakeServiceCoverageStore.Other], packageId: null, coverageType: null));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var details = store.LastDetails!;
        Assert.Equal(new SelectedService(FakeServiceCoverageStore.Other, null), Assert.Single(details.Services));
        Assert.Null(details.CoverageType);
    }

    [Fact]
    public async Task Advance_MissingValues_UseTheContractKeys()
    {
        using var host = Host();
        using var client = Creator(host);

        var errors = await Errors(await Put(client, Body(services: [FakeServiceCoverageStore.Peme, FakeServiceCoverageStore.Other], packageId: null, coverageType: null)));

        Assert.Equal(["coverageType", "otherServiceText", "packageId"], errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([ServiceCoverageValidator.DescribeOtherService], errors["otherServiceText"]);
        Assert.Equal([ServiceCoverageValidator.ChoosePackage], errors["packageId"]);
        Assert.Equal([ServiceCoverageValidator.ChooseCoverage], errors["coverageType"]);
        Assert.Null(store.LastDetails);
    }

    [Fact]
    public async Task Advance_WithoutServices_AndAnEmptyBody_AreReportedPerField()
    {
        using var host = Host();
        using var client = Creator(host);

        var noServices = await Errors(await Put(client, Body(services: [], packageId: null)));
        Assert.Equal([ServiceCoverageValidator.ChooseService], noServices["serviceTypeIds"]);

        var empty = await Errors(await client.PutAsync($"/api/medical-requests/drafts/{DraftId}/service-coverage", JsonContent.Create(new { })));
        Assert.Equal(["mode", "version"], empty.Keys.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Advance_APackageForOtherServices_IsRefused()
    {
        using var host = Host();
        using var client = Creator(host);

        var errors = await Errors(await Put(client, Body(services: [FakeServiceCoverageStore.Vaccination])));

        Assert.Equal([ServiceCoverageValidator.PackageMismatch], errors["packageId"]);
    }

    [Fact]
    public async Task AnotherClientsPackage_IsUnavailable()
    {
        using var host = Host();
        using var client = Creator(host);

        var errors = await Errors(await Put(client, Body(mode: "draft", packageId: 77)));

        Assert.Equal([ServiceCoverageValidator.PackageUnavailable], errors["packageId"]);
    }

    [Theory]
    [InlineData(null, ServiceCoverageValidator.EnterCompanyShare)]
    [InlineData(0, ServiceCoverageValidator.CompanyShareRange)]
    [InlineData(100, ServiceCoverageValidator.CompanyShareRange)]
    public async Task PartialCoverage_NeedsAShareFrom1To99(int? share, string message)
    {
        using var host = Host();
        using var client = Creator(host);

        var errors = await Errors(await Put(client, Body(coverageType: "PartiallyCovered", companySharePercent: share)));

        Assert.Equal([message], errors["companySharePercent"]);
    }

    [Fact]
    public async Task PartialCoverage_IsSaved_AsAPolicyOverride_AndAShareIsIgnoredForOtherCoverage()
    {
        using var host = Host();
        using var client = Creator(host);

        Assert.Equal(HttpStatusCode.OK, (await Put(client, Body(coverageType: "PartiallyCovered", companySharePercent: 70))).StatusCode);
        Assert.Equal((CoverageType.PartiallyCovered, 70, true), (store.LastDetails!.CoverageType, store.LastDetails.CompanySharePercent, store.LastDetails.OverriddenFromPolicy));

        Assert.Equal(HttpStatusCode.OK, (await Put(client, Body(coverageType: "SelfPay", companySharePercent: 70))).StatusCode);
        Assert.Equal((CoverageType.SelfPay, (int?)null), (store.LastDetails!.CoverageType, store.LastDetails.CompanySharePercent));
    }

    [Theory]
    [InlineData(DraftSaveOutcome.StaleVersion, MedicalRequestsControllerCodes.StaleVersion)]
    [InlineData(DraftSaveOutcome.NotADraft, MedicalRequestsControllerCodes.NotADraft)]
    public async Task Conflicts_CarryACode(DraftSaveOutcome outcome, string code)
    {
        using var host = Host();
        store.UpdateOutcome = outcome;
        using var client = Creator(host);

        var response = await Put(client, Body());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task AnotherClientsOrUsersDraft_IsNotFound()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await Put(client, Body(), id: 5);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Null(store.LastDetails);
    }

    [Fact]
    public async Task ServiceTypes_AreListed()
    {
        using var host = Host();
        using var client = Creator(host);

        var types = await client.GetFromJsonAsync<JsonElement>("/api/medical-requests/lookups/service-types");

        Assert.Equal(["PEME", "VACCINATION", "OTHER"], types.EnumerateArray().Select(t => t.GetProperty("code").GetString()));
        Assert.True(types[2].GetProperty("requiresOtherText").GetBoolean());
    }

    [Fact]
    public async Task Packages_AreFilteredByTheSelectedServicesAndPurpose()
    {
        using var host = Host();
        using var client = Creator(host);

        var packages = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/lookups/packages?serviceTypeIds=1, 4,1&purposeId={Purpose}");

        Assert.Equal(FakeServiceCoverageStore.PemePackage, Assert.Single(packages.EnumerateArray()).GetProperty("id").GetInt32());
        Assert.Equal([1, 4], lookups.LastQuery!.ServiceTypeIds);
        Assert.Equal(Purpose, lookups.LastQuery.PurposeId);

        var none = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/lookups/packages?serviceTypeIds=4&purposeId={Purpose}");
        Assert.Empty(none.EnumerateArray());
    }

    [Theory]
    [InlineData("serviceTypeIds=1,x&purposeId=1", "serviceTypeIds")]
    [InlineData("serviceTypeIds=-1&purposeId=1", "serviceTypeIds")]
    [InlineData("serviceTypeIds=1", "purposeId")]
    public async Task Packages_InvalidQuery_IsReportedUnderItsKey(string query, string key)
    {
        using var host = Host();
        using var client = Creator(host);

        var errors = await Errors(await client.GetAsync($"/api/medical-requests/lookups/packages?{query}"));

        Assert.Equal([key], errors.Keys);
        Assert.Equal(0, lookups.Calls);
    }

    [Fact]
    public async Task APackage_ShowsItsInclusions_OrIsNotFound()
    {
        using var host = Host();
        using var client = Creator(host);

        var package = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/lookups/packages/{FakeServiceCoverageStore.PemePackage}");
        Assert.True(package.GetProperty("inclusions")[1].GetProperty("conditional").GetBoolean());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/medical-requests/lookups/packages/77")).StatusCode);
    }

    [Fact]
    public async Task CoverageDefault_ShowsThePolicy_OrIsNotFound()
    {
        using var host = Host();
        using var client = Creator(host);

        var coverage = await client.GetFromJsonAsync<JsonElement>($"/api/medical-requests/coverage-default?crewMemberId={Crew}&purposeId={Purpose}");
        Assert.Equal("CompanyCovered", coverage.GetProperty("coverageType").GetString());
        Assert.Equal("client", coverage.GetProperty("source").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/medical-requests/coverage-default?crewMemberId=5&purposeId={Purpose}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"/api/medical-requests/coverage-default?crewMemberId={Crew}")).StatusCode);
    }

    [Fact]
    public async Task PackageRecommendation_FollowsThePurpose_AndChecksTheDeployment()
    {
        using var host = Host();
        using var client = Creator(host);

        var recommendation = await client.GetFromJsonAsync<JsonElement>(
            $"/api/medical-requests/recommendations/package?crewMemberId={Crew}&purposeId={Purpose}&deploymentId=31");
        Assert.Equal(FakeServiceCoverageStore.PemePackage, recommendation.GetProperty("package").GetProperty("id").GetInt32());
        Assert.Equal(3, recommendation.GetProperty("highlights").GetArrayLength());
        Assert.Equal(31, recommendations.LastDeploymentId);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(
            $"/api/medical-requests/recommendations/package?crewMemberId={Crew}&purposeId={Purpose}&deploymentId=99")).StatusCode);
    }

    private sealed class FakeServiceCoverageLookups : IServiceCoverageLookups
    {
        public int Calls { get; private set; }

        public PackageQuery? LastQuery { get; private set; }

        public Task<IReadOnlyList<ServiceTypeOption>> ListServiceTypesAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<ServiceTypeOption>>(
            [
                new(FakeServiceCoverageStore.Peme, "PEME", "PEME", "Pre-Employment Medical Examination", false),
                new(FakeServiceCoverageStore.Vaccination, "VACCINATION", "Vaccination", "Immunization", false),
                new(FakeServiceCoverageStore.Other, "OTHER", "Other Medical", "Specify", true),
            ]);
        }

        public Task<IReadOnlyList<PackageOption>> ListPackagesAsync(PackageQuery query, CancellationToken cancellationToken)
        {
            Calls++;
            LastQuery = query;
            IReadOnlyList<PackageOption> packages = query.ServiceTypeIds.Contains(FakeServiceCoverageStore.Peme)
                ? [new(FakeServiceCoverageStore.PemePackage, StandardServiceCoverage.SeafarerPemePackageCode, "Standard PEME Package", [FakeServiceCoverageStore.Peme])]
                : [];
            return Task.FromResult(packages);
        }

        public Task<PackageDetails?> GetPackageAsync(int packageId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(packageId == FakeServiceCoverageStore.PemePackage
                ? new PackageDetails(packageId, StandardServiceCoverage.SeafarerPemePackageCode, "Standard PEME Package", null, Purpose, [FakeServiceCoverageStore.Peme],
                    [new("Medical History & Physical Exam", false), new("Drug & Alcohol Test", true)])
                : null);
        }

        public Task<CoverageDefaultView?> GetCoverageDefaultAsync(int crewMemberId, int purposeId, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(crewMemberId == Crew ? CoverageDefaultView.Of(FakeServiceCoverageStore.Policy) : null);
        }
    }

    private sealed class FakePackageRecommendations : IPackageRecommendations
    {
        public int Calls { get; private set; }

        public int? LastDeploymentId { get; private set; }

        public Task<PackageRecommendation?> GetAsync(int crewMemberId, int purposeId, int? deploymentId, CancellationToken cancellationToken)
        {
            Calls++;
            LastDeploymentId = deploymentId;
            return Task.FromResult(crewMemberId == Crew && deploymentId is null or 31
                ? PackageRecommendationRules.For(new PackageOption(
                    FakeServiceCoverageStore.PemePackage, StandardServiceCoverage.SeafarerPemePackageCode, "Standard PEME Package", [FakeServiceCoverageStore.Peme]))
                : null);
        }
    }
}

/// <summary>Step 2's store without a database: draft 1012 is the caller's, with purpose PEME and the demo policy.</summary>
internal sealed class FakeServiceCoverageStore : IServiceCoverageStore
{
    public const int Peme = 1;
    public const int Vaccination = 4;
    public const int Other = 6;
    public const int PemePackage = 3;
    private const int OwnDraft = 1012;

    public static readonly CoverageDefault Policy = new(CoverageType.CompanyCovered, null, CoveragePolicySource.Client);

    private static readonly Dictionary<int, bool> ActiveTypes = new() { [Peme] = false, [Vaccination] = false, [Other] = true };

    public int Calls { get; private set; }

    public DraftSaveOutcome UpdateOutcome { get; set; } = DraftSaveOutcome.Saved;

    public ServiceCoverageDetails? LastDetails { get; private set; }

    public int? LastUpdateId { get; private set; }

    public uint? LastUpdateVersion { get; private set; }

    public ServiceCoverageView View { get; set; } = ServiceCoverageView.Empty;

    public Task<ServiceCoverageFacts?> GetFactsAsync(int draftId, ParsedServiceCoverage parsed, CancellationToken cancellationToken)
    {
        Calls++;
        if (draftId != OwnDraft)
        {
            return Task.FromResult<ServiceCoverageFacts?>(null);
        }

        var active = parsed.ServiceTypeIds.Where(ActiveTypes.ContainsKey).ToDictionary(id => id, id => ActiveTypes[id]);
        var package = parsed.PackageId == PemePackage ? new PackageFacts(PemePackage, true, 1, [Peme]) : null;
        return Task.FromResult<ServiceCoverageFacts?>(new ServiceCoverageFacts(1, active, package, parsed.ServiceTypeIds.Contains(Peme), Policy));
    }

    public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ServiceCoverageDetails details, CancellationToken cancellationToken)
    {
        Calls++;
        (LastUpdateId, LastUpdateVersion, LastDetails) = (draftId, version, details);
        return Task.FromResult(UpdateOutcome == DraftSaveOutcome.Saved
            ? new DraftUpdateOutcome(DraftSaveOutcome.Saved, new DraftSaved(draftId, "MR-2026-000123", MedicalRequestStage.Draft, version + 1))
            : new DraftUpdateOutcome(UpdateOutcome));
    }

    public Task<ServiceCoverageView?> GetViewAsync(int draftId, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(draftId == OwnDraft ? View : null);
    }
}
