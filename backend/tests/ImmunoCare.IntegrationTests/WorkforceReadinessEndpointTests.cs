using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Workforce Readiness over HTTP (workforce-readiness.md, sections 4 and 6): permissions, parameters, the access log, and
/// that no answer says Unfit, Pending or anything about a restriction. The real service over an in-memory store.
/// </summary>
public sealed class WorkforceReadinessEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/workforce-readiness";
    private const string Secret = "Clinical secret";
    private readonly World world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IWorkforceStore>(world);
            services.AddSingleton<IWorkingCalendars>(world);
            services.AddSingleton<IRecordRenewals>(world);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Viewer(WebApplicationFactory<Program> host, params string[] permissions) =>
        host.CreateClient().SignedInAs(7, 1, [Permissions.WorkforceView, .. permissions]);

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("/summary")]
    [InlineData("/filters")]
    [InlineData("/8")]
    [InlineData("/8/request-start")]
    [InlineData("/export.csv")]
    public async Task EveryEndpoint_NeedsASignIn_AndWorkforceView(string path)
    {
        await using var host = Host();
        string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != Permissions.WorkforceView)];

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().GetAsync(Base + path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, others).GetAsync(Base + path)).StatusCode);
        Assert.Equal(0, world.Reads);
    }

    [Fact]
    public async Task TheExport_AndStartingARequest_NeedTheirOwnPermission()
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.Forbidden, (await Viewer(host, Permissions.MedicalRequestsCreate).GetAsync($"{Base}/export.csv")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Viewer(host, Permissions.WorkforceExport).GetAsync($"{Base}/8/request-start")).StatusCode);
        Assert.Equal(0, world.Reads);
    }

    [Fact]
    public async Task TheList_AnswersItsPage_AndLogsTheCrew_NeverTheSearchOrAFilter()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host).GetAsync($"{Base}?q=Aquino&blocker=not-cleared"));

        var row = body.GetProperty("items")[0];
        Assert.Equal((1, 8, "not-ready", "none"), (body.GetProperty("total").GetInt32(), row.GetProperty("crewId").GetInt32(), row.GetProperty("readiness").GetString(), row.GetProperty("progress").GetString()));
        Assert.Equal("""{"code":"not-cleared","certificate":null,"expiresOn":null,"actor":"medical"}""", row.GetProperty("mainBlocker").GetRawText());
        Assert.Equal(("overdue", true), (row.GetProperty("joining").GetProperty("readiness").GetString(), row.GetProperty("joining").GetProperty("daysToJoining").GetInt32() < 0));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.WorkforceListed, "workforce readiness, page 1: 1 crew"), (entry.Event, entry.Detail));
        Assert.Equal([8], entry.SubjectIds!);
    }

    [Theory]
    [InlineData("readiness=unfit", "readiness")]
    [InlineData("blocker=pending", "blocker")]
    [InlineData("preset=x", "preset")]
    [InlineData("sort=medicalStatus", "sort")]
    [InlineData("pageSize=51", "pageSize")]
    [InlineData("joiningFrom=2027-01-02&joiningTo=2027-01-01", "joiningTo")]
    public async Task AWrongParameter_IsNamed_AndNothingIsRead(string query, string field)
    {
        await using var host = Host();
        foreach (var path in field == "pageSize" ? [""] : new[] { "", "/export.csv" })
        {
            var response = await Viewer(host, Permissions.WorkforceExport).GetAsync($"{Base}{path}?{query}");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty(field, out _));
        }

        Assert.Equal(0, world.Reads);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task NoAnswer_SaysWhySomeoneWasNotCleared_WhateverTheViewerHolds()
    {
        await using var host = Host();
        string[] everything = [.. Permissions.All.Select(p => p.Code)];
        foreach (var status in new[] { CrewMedicalStatus.Unfit, CrewMedicalStatus.PendingUpdate })
        {
            world.Status = status;
            foreach (var permissions in new[] { [Permissions.WorkforceExport, Permissions.MedicalRequestsCreate], everything })
            {
                foreach (var path in new[] { "", "/8", "/8/request-start", "/filters", "/export.csv", "/summary" })
                {
                    var response = await Viewer(host, permissions).GetAsync(Base + path);
                    Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    var text = await response.Content.ReadAsStringAsync();
                    foreach (var word in new[] { "unfit", "pending", "restriction\"", "outcome", "acceptable", "medicalStatus", "physician", "issuer", Secret, "TEST-1", "recordId" })
                    {
                        Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
                    }
                }
            }
        }

        Assert.All(Log(host).Entries, e => Assert.DoesNotContain("clear", e.Detail!, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task ACrewMember_IsLogged_AndSomeoneElsesAnswers404()
    {
        await using var host = Host();
        Assert.Equal(HttpStatusCode.NotFound, (await Viewer(host).GetAsync($"{Base}/9")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Viewer(host, Permissions.MedicalRequestsCreate).GetAsync($"{Base}/9/request-start")).StatusCode);
        Assert.Empty(Log(host).Entries);

        var body = await Body(await Viewer(host).GetAsync($"{Base}/8"));

        // The certificate with a problem reads as missing, like having none.
        Assert.Equal(["not-cleared", "certificate-missing"], body.GetProperty("blockers").EnumerateArray().Select(b => b.GetProperty("code").GetString()));
        Assert.Equal("""{"name":"Medical Certificate","status":"missing","issuedOn":null,"expiresOn":null,"critical":true,"toBeConfirmed":false}""", body.GetProperty("certificates")[0].GetRawText());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.WorkforceCrewViewed, "readiness", 8), (entry.Event, entry.Detail, Assert.Single(entry.SubjectIds!)));
    }

    [Fact]
    public async Task ARequestsStart_HasTheCrewMemberAndPurposeOnly_AndIsLogged()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host, Permissions.MedicalRequestsCreate).GetAsync($"{Base}/8/request-start"));

        Assert.Equal(["crew", "purposeId"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal((AccessEvents.WorkforceRequestStarted, 8), (Log(host).Entries[0].Event, Assert.Single(Log(host).Entries[0].SubjectIds!)));
    }

    [Fact]
    public async Task TheExport_IsLoggedBeforeItIsSent_WithoutTheFiltersValues()
    {
        await using var host = Host();
        var response = await Viewer(host, Permissions.WorkforceExport).GetAsync($"{Base}/export.csv?blocker=not-cleared&q=Aquino");

        Assert.Equal((HttpStatusCode.OK, "text/csv"), (response.StatusCode, response.Content.Headers.ContentType!.MediaType));
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.StartsWith("workforce-readiness-", response.Content.Headers.ContentDisposition!.FileName, StringComparison.Ordinal);
        Assert.Contains("\"Not medically cleared\"", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.WorkforceExported, "export, filters blocker, search: 1 crew"), (entry.Event, entry.Detail));
    }

    [Fact]
    public async Task AnExportAboveTheLimit_IsRefusedWithTheCount()
    {
        await using var host = Host();
        world.Crew = TrackingExport.MaxRows + 1;
        var response = await Viewer(host, Permissions.WorkforceExport).GetAsync($"{Base}/export.csv");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal((TrackingExport.TooLargeCode, 5001), (problem.GetProperty("code").GetString(), problem.GetProperty("count").GetInt32()));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WithoutTheAccessLog_NothingIsSent()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("down");
        foreach (var path in new[] { "", "/8", "/8/request-start", "/export.csv" })
        {
            var response = await Viewer(host, Permissions.WorkforceExport, Permissions.MedicalRequestsCreate).GetAsync(Base + path);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.DoesNotContain("Aquino", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheSummary_IsKeptForAMinute()
    {
        await using var host = Host();
        var first = await Body(await Viewer(host).GetAsync($"{Base}/summary"));
        await Body(await Viewer(host).GetAsync($"{Base}/summary"));

        Assert.Equal((1, 1, 95), (world.Reads, first.GetProperty("crew").GetInt32(), first.GetProperty("targetPercent").GetInt32()));
        Assert.Empty(Log(host).Entries);
    }

    private sealed class World : IWorkforceStore, IWorkingCalendars, IRecordRenewals
    {
        private static readonly IReadOnlyList<CrewCertificateType> Types =
            [new() { Id = 1, ClientId = 1, Code = StandardCrewRecords.MedicalCertificateCode, Name = "Medical Certificate", SortOrder = 1 }];

        public int Reads { get; private set; }

        public int Crew { get; set; } = 1;

        public CrewMedicalStatus Status { get; set; } = CrewMedicalStatus.Unfit;

        public Task<WorkforceData> LoadAsync(int clientId, int? crewId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(new WorkforceData(
                [.. Enumerable.Range(8, Crew).Where(id => crewId is null || id == crewId).Select(id => new WorkforceCrewRow(
                    id, $"CRW-{id:00000}", "Aquino", "Alvin", "Oiler", new CrewRecordFacts(Status, true, false, null, null, null, null), null,
                    [new PlannedDeployment(1, new NamedReference(3, "MV Coral Horizon"), "Oiler", new DateOnly(2020, 1, 15))]))],
                Array.Empty<int>().ToLookup(i => i, _ => new WorkforceRequest(0, MedicalRequestStage.Draft, "", default)),
                Types, 95, 0));
        }

        public Task<IReadOnlyDictionary<int, WorkforceRecords>> RecordsAsync(int clientId, IReadOnlyCollection<int> crewIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, WorkforceRecords>>(crewIds.ToDictionary(id => id, id =>
            {
                var problem = new CrewCertificate
                {
                    Id = 5, ClientId = 1, CrewMemberId = id, CertificateTypeId = 1, Issuer = Secret, Number = "TEST-1",
                    IssuedOn = new DateOnly(2026, 1, 15), ExpiresOn = new DateOnly(2099, 1, 15), Outcome = CertificateOutcome.NotAcceptable,
                };
                problem.File();
                return new WorkforceRecords([problem], [new ResolvedRequirement(1, IsCritical: true, Applies: true)]);
            }));

        public Task<IReadOnlyDictionary<int, string>> OpenableAsync(IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>());

        public Task<WorkforceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkforceFilterOptionsView([new NamedReference(3, "MV Coral Horizon")], ["Oiler"]));

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), new HashSet<DateOnly>()));

        public Task<RecordRenewalView?> PrefillAsync(int crewId, string? certificateTypeCode, CancellationToken cancellationToken) => Task.FromResult(
            crewId == 8 ? new RecordRenewalView(new CrewOption(8, "CRW-00008", "Aquino", "Alvin", "Oiler", "Aquino, Alvin (Crew ID: CRW-00008)"), 3, 41) : null);
    }
}
