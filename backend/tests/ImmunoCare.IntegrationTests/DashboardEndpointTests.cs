using System.Net;
using System.Text.Json;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.Workforce;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Checks the HTTP contract of GET /api/dashboard with the database replaced by fixed figures.
/// The SQL itself is checked against the seeded development database (see docs/modules/module-07b).
/// </summary>
public sealed class DashboardEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private sealed class FixedDashboardQueries : IDashboardQueries
    {
        public static readonly DashboardResponse Response = new(
            new DashboardPeriod(new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 25)),
            new DateTimeOffset(2026, 6, 25, 1, 0, 0, TimeSpan.Zero),
            new DashboardSummary(1248, 982, 201, 65, 37, 92, 96.6, null, 95),
            new RequestPipelineCounts(316, 298, 201, 112, 982),
            [new DashboardInsight("readiness", "positive", "Readiness at 78.7% (+0.4 pp)", null)],
            new AppointmentDay(
                new DateOnly(2026, 6, 25),
                [new AppointmentSlot("0800-x-Peme", "08:00", 12, "PEME (Pre-Employment)", "HealthFirst Clinic – Pasay")]),
            new CrewForAttention(
                65,
                [new AttentionCrewItem("CRW-00001", "Dela Cruz, Mark", "MV Test", new DateOnly(2026, 6, 28), 3, new WorkforceBlockerView("no-record", null, null, "crewing"), "late")]),
            [new ComplianceRate("medical-certificate", "Medical Certificate", 96.2)],
            [new ReadinessTrendPoint("2026-06", 78.7, 95)],
            new TurnaroundSummary(4.2, null, 30),
            [new RequestTypeCount("peme", "PEME (Pre-Employment)", 423)]);

        public Task<DashboardResponse> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Response);
    }

    private HttpClient CreateClient() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.AddScoped<IDashboardQueries, FixedDashboardQueries>()))
            .CreateClient();

    private sealed class FailingDashboardQueries : IDashboardQueries
    {
        public const string InternalDetail = "connection to db-prod-01 refused";

        public Task<DashboardResponse> GetAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException(InternalDetail);
    }

    [Fact]
    public async Task Get_WhenServerFails_ReturnsProblemWithoutInternalDetails()
    {
        using var client = factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.AddScoped<IDashboardQueries, FailingDashboardQueries>()))
            .CreateClient()
            .SignedInAs(7, 1, Permissions.DashboardView);

        var response = await client.GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain(FailingDashboardQueries.InternalDetail, body);
        using var json = JsonDocument.Parse(body);
        Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task UnknownRoute_ReturnsProblemJson()
    {
        using var client = CreateClient().SignedInAs(7, 1, Permissions.DashboardView);

        var response = await client.GetAsync("/api/does-not-exist");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Get_WithoutAccessToken_IsUnauthorized()
    {
        using var client = CreateClient();

        var response = await client.GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, header => header.Scheme == "Bearer");
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Get_ByUserWithoutClient_IsForbidden()
    {
        using var client = CreateClient().SignedInAs(7, null, Permissions.DashboardView);

        var response = await client.GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Get_ReturnsDashboardAsCamelCaseJson()
    {
        using var client = CreateClient().SignedInAs(7, 1, Permissions.DashboardView);

        var response = await client.GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = json.RootElement;

        Assert.Equal("2026-01-01", root.GetProperty("period").GetProperty("from").GetString());
        Assert.Equal(1248, root.GetProperty("summary").GetProperty("totalCrew").GetInt32());
        Assert.Equal(JsonValueKind.Null, root.GetProperty("summary").GetProperty("medicalComplianceChangePoints").ValueKind);
        Assert.Equal(316, root.GetProperty("pipeline").GetProperty("requested").GetInt32());
        Assert.Equal("08:00", root.GetProperty("appointments").GetProperty("appointments")[0].GetProperty("time").GetString());
        var attention = root.GetProperty("attention").GetProperty("items")[0];
        Assert.Equal(("Dela Cruz, Mark", "2026-06-28", "late"), (attention.GetProperty("name").GetString(), attention.GetProperty("joiningDate").GetString(), attention.GetProperty("progress").GetString()));
        Assert.Equal("no-record", attention.GetProperty("blocker").GetProperty("code").GetString());
        Assert.Equal("2026-06", root.GetProperty("readinessTrend")[0].GetProperty("month").GetString());
        Assert.Equal(4.2, root.GetProperty("turnaround").GetProperty("averageDays").GetDouble());
        Assert.Equal("peme", root.GetProperty("requestTypes")[0].GetProperty("key").GetString());
    }

    [Fact]
    public async Task Get_FromAllowedOrigin_IncludesCorsHeader()
    {
        using var client = CreateClient().SignedInAs(7, 1, Permissions.DashboardView);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/dashboard");
        request.Headers.Add("Origin", ApiFactory.FrontendOrigin);

        var response = await client.SendAsync(request);

        Assert.Equal(ApiFactory.FrontendOrigin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
    }
}
