using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Dashboard;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Reports;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>Reports &amp; Analytics over HTTP (reports-analytics.md, sections 4 and 6): permissions, parameters and the access log, over scripted data.</summary>
public sealed class ReportsEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly Script script = new();

    private WebApplicationFactory<Program> Host() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.AddScoped<IReportStore>(_ => script);
        services.AddScoped<IDashboardReadiness>(_ => script);
        services.AddScoped<IWorkingCalendars>(_ => script);
        services.AddSingleton<TimeProvider>(new FixedClock());
    }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Viewer(WebApplicationFactory<Program> host) => host.CreateClient().SignedInAs(7, 1, Permissions.ReportsView);

    private static HttpClient Manager(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(7, 1, Permissions.ReportsView, Permissions.MedicalRequestsViewSlaAnalytics);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Theory]
    [InlineData("options")]
    [InlineData("volume")]
    [InlineData("readiness")]
    public async Task EveryEndpoint_NeedsASignIn_AndReportsView(string path)
    {
        await using var host = Host();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().GetAsync($"/api/reports/{path}")).StatusCode);
        string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != Permissions.ReportsView)];
        Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, others).GetAsync($"/api/reports/{path}")).StatusCode);
        await Body(await Viewer(host).GetAsync($"/api/reports/{path}"));
    }

    [Fact]
    public async Task Clinics_AreOnlyForThoseWhoMayCompareThem()
    {
        await using var host = Host();
        var options = await Body(await Viewer(host).GetAsync("/api/reports/options"));
        Assert.False(options.TryGetProperty("clinics", out _));
        Assert.Equal(("2027-01", "2022-01", 24), (options.GetProperty("thisMonth").GetString(), options.GetProperty("earliestMonth").GetString(), options.GetProperty("maxMonths").GetInt32()));
        Assert.Equal(1, (await Body(await Manager(host).GetAsync("/api/reports/options"))).GetProperty("clinics").GetArrayLength());
        // Choices hold no figures, so they aren't logged.
        Assert.Empty(Log(host).Entries);

        await Body(await Viewer(host).GetAsync("/api/reports/volume?clinic=4"), HttpStatusCode.Forbidden);
        Assert.Null(script.Asked);
        var refusal = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.AccessDenied, "GET api/reports/volume: needs medical-requests.view-sla-analytics"), (refusal.Event, refusal.Detail));
    }

    [Fact]
    public async Task Volume_ReadsItsParameters_AndIsLoggedWithoutTheFiltersValues()
    {
        await using var host = Host();
        var body = await Body(await Manager(host).GetAsync("/api/reports/volume?from=2026-11&to=2026-12&purpose=2&clinic=4"));

        // From the previous two months to the running one.
        Assert.Equal((new DateOnly(2026, 9, 1), new DateOnly(2027, 1, 1), 2, 4), script.Asked);
        Assert.Equal((3, 5), (body.GetProperty("totals").GetProperty("submitted").GetInt32(), body.GetProperty("openNow").GetInt32()));
        Assert.Equal("2026-09", body.GetProperty("period").GetProperty("previousFrom").GetString());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ReportViewed, "volume, 2026-11 to 2026-12, one purpose, one clinic"), (entry.Event, entry.Detail));
        Assert.Null(entry.SubjectIds);

        // A period with this month isn't compared, and the answer says so by leaving the comparison out.
        body = await Body(await Viewer(host).GetAsync("/api/reports/volume?from=2027-01&to=2027-01"));
        Assert.False(body.TryGetProperty("previous", out _));
        Assert.False(body.GetProperty("period").TryGetProperty("previousFrom", out _));
    }

    [Theory]
    [InlineData("volume?from=2026-12", "to")]
    [InlineData("volume?from=x&to=2026-12", "from")]
    [InlineData("volume?purpose=99", "purpose")]
    [InlineData("volume?purpose=x", "purpose")]
    [InlineData("volume?clinic=99", "clinic")]
    [InlineData("readiness?from=2026-12&to=2027-02", "to")]
    public async Task AWrongQuestion_NamesItsField_AndIsntLogged(string path, string field)
    {
        await using var host = Host();
        var body = await Body(await Manager(host).GetAsync($"/api/reports/{path}"), HttpStatusCode.BadRequest);
        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task Readiness_AsksTheDashboardForEnoughMonths()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host).GetAsync("/api/reports/readiness?from=2026-11&to=2026-12"));

        // October, the end of the previous period, to January.
        Assert.Equal(4, script.Months);
        Assert.Equal((50, 90), (body.GetProperty("readyPercent").GetDouble(), body.GetProperty("targetPercent").GetDouble()));
        Assert.False(body.GetProperty("months")[0].TryGetProperty("readyPercent", out _));
        Assert.Equal("readiness, 2026-11 to 2026-12", Assert.Single(Log(host).Entries).Detail);
    }

    [Fact]
    public async Task WithoutTheLog_NothingIsShown()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("down");
        Assert.Equal(HttpStatusCode.InternalServerError, (await Viewer(host).GetAsync("/api/reports/volume")).StatusCode);
    }

    private sealed class FixedClock : TimeProvider
    {
        // 1 January, 01:00 in Manila: still December in UTC.
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 31, 17, 0, 0, TimeSpan.Zero);
    }

    private sealed class Script : IReportStore, IDashboardReadiness, IWorkingCalendars
    {
        public (DateOnly From, DateOnly To, int? Purpose, int? Clinic)? Asked { get; private set; }

        public int Months { get; private set; }

        public Task<IReadOnlyList<NamedReference>> PurposesAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<NamedReference>>([new(2, "PEME")]);

        public Task<IReadOnlyList<NamedReference>> ClinicsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<NamedReference>>([new(4, "Harbor")]);

        public Task<IReadOnlyList<ReportVolumeCount>> VolumeAsync(
            DateOnly from, DateOnly to, int? purposeId, int? clinicId, WorkingCalendar calendar, CancellationToken cancellationToken)
        {
            Asked = (from, to, purposeId, clinicId);
            return Task.FromResult<IReadOnlyList<ReportVolumeCount>>([new(new(2026, 12, 1), 2, null, 3), new(new(2026, 12, 1), 2, RequestSlaOutcome.Completed, 1)]);
        }

        public Task<int> OpenAsync(int? purposeId, int? clinicId, CancellationToken cancellationToken) => Task.FromResult(5);

        public Task<DashboardReadinessFigures> GetAsync(DateOnly today, int months, CancellationToken cancellationToken)
        {
            Months = months;
            return Task.FromResult(new DashboardReadinessFigures(
                2, new HashSet<int>(), 0, 2, 0, null, 0, null, [], [new("2026-12", 50, 90), new("2027-01", 0, 90)], 90));
        }

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }
}
