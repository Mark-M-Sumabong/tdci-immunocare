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
/// The My Requests list (medical-request-list.md, Module 3): the real service and permission claims over an in-memory
/// store, the parameters, the JSON shape, the permission and the access log. Scoping is tested for real in the
/// database tests.
/// </summary>
public sealed class RequestListEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Requester = 7;

    private readonly ListWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestListStore>(_ => world);
            services.AddScoped<IWorkingCalendars>(_ => new ManilaCalendars());
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsRequester(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static RequestListRow Row(int id, MedicalRequestStage stage, int crewMemberId, string? clinic = null) => new(
        id,
        stage,
        $"MR-2026-00{id}",
        stage == MedicalRequestStage.Draft ? null : $"IMC-REQ-2026-00{id}",
        MedicalRequestKind.MedicalService,
        null,
        crewMemberId,
        "Santos",
        "Jhiron",
        "CR-10456",
        "PEME (Pre-Employment Medical Examination)",
        5,
        "MV Ocean Star",
        clinic,
        clinic is null ? null : new DateOnly(2026, 12, 17),
        clinic is null ? null : new TimeOnly(10, 15),
        stage == MedicalRequestStage.Draft ? null : new DateTimeOffset(2026, 12, 4, 9, 0, 0, TimeSpan.FromHours(8)),
        stage is MedicalRequestStage.Draft or MedicalRequestStage.PendingApproval ? null : new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.FromHours(8)),
        null,
        null,
        new DateOnly(2026, 12, 21),
        new DateTimeOffset(2026, 12, 8, 11, 0, 0, TimeSpan.FromHours(8)));

    [Fact]
    public async Task TheList_AnswersThePage_WithItsCounts_AndLogsTheCrewShown()
    {
        await using var host = Host();
        world.Rows = [Row(1951, MedicalRequestStage.Draft, 458), Row(1950, MedicalRequestStage.Scheduled, 459, "WellCare Medical Clinic"), Row(1949, MedicalRequestStage.Approved, 458)];
        world.HasMore = true;
        world.Counts = new() { [MedicalRequestStage.Draft] = 1, [MedicalRequestStage.Scheduled] = 1, [MedicalRequestStage.Approved] = 2, [MedicalRequestStage.Rejected] = 1 };

        var body = await Body(await AsRequester(host).GetAsync($"{Base}?scope=mine&page=1&pageSize=3"), HttpStatusCode.OK);

        Assert.Equal(new RequestListQuery(RequestListScope.Mine, RequestListStatus.All, null, RequestListSort.Updated, 1, 3), world.Asked?.Query);
        Assert.Equal(Requester, world.Asked?.UserId);
        Assert.Equal((1, 3, true), (body.GetProperty("page").GetInt32(), body.GetProperty("pageSize").GetInt32(), body.GetProperty("hasMore").GetBoolean()));
        var counts = body.GetProperty("counts");
        Assert.Equal((5, 1, 3, 0, 1), (
            counts.GetProperty("all").GetInt32(), counts.GetProperty("drafts").GetInt32(), counts.GetProperty("active").GetInt32(),
            counts.GetProperty("completed").GetInt32(), counts.GetProperty("closed").GetInt32()));

        var items = body.GetProperty("items").EnumerateArray().ToList();
        Assert.Equal(3, items.Count);
        var draft = items[0];
        Assert.True(draft.GetProperty("isDraft").GetBoolean());
        Assert.Equal("MR-2026-001951", draft.GetProperty("number").GetString());
        Assert.Equal("Draft", draft.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("sla").ValueKind);
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("clinic").ValueKind);

        var scheduled = items[1];
        Assert.False(scheduled.GetProperty("isDraft").GetBoolean());
        Assert.Equal("IMC-REQ-2026-001950", scheduled.GetProperty("number").GetString());
        Assert.Equal("MedicalService", scheduled.GetProperty("requestType").GetProperty("kind").GetString());
        Assert.Equal(("Santos, Jhiron", "CR-10456", 459), (
            scheduled.GetProperty("crew").GetProperty("name").GetString(),
            scheduled.GetProperty("crew").GetProperty("code").GetString(),
            scheduled.GetProperty("crew").GetProperty("id").GetInt32()));
        Assert.Equal("Scheduled", scheduled.GetProperty("status").GetString());
        Assert.Equal(("WellCare Medical Clinic", "2026-12-17", "10:15:00"), (
            scheduled.GetProperty("clinic").GetProperty("name").GetString(),
            scheduled.GetProperty("clinic").GetProperty("appointmentDate").GetString(),
            scheduled.GetProperty("clinic").GetProperty("appointmentTime").GetString()));
        Assert.Contains(scheduled.GetProperty("sla").GetProperty("status").GetString(), new[] { "OnTrack", "AtRisk", "Breached" });
        Assert.Equal("2026-12-21", scheduled.GetProperty("targetDate").GetString());

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.RequestsListed, SubjectTypes.CrewMember), (entry.Event, entry.SubjectType));
        Assert.Equal([458, 459], entry.SubjectIds);
        Assert.Equal("mine, all, page 1: 3 requests", entry.Detail);
    }

    [Fact]
    public async Task TheParameters_AreRead_AndTheSearchTextIsNeverLogged()
    {
        await using var host = Host();
        world.Rows = [Row(1950, MedicalRequestStage.Completed, 458)];
        world.Counts = new() { [MedicalRequestStage.Completed] = 1 };

        var response = await AsRequester(host).GetAsync($"{Base}?status=Completed&search=%20Santos%20&sort=target&page=2&pageSize=10");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new RequestListQuery(RequestListScope.Mine, RequestListStatus.Completed, "Santos", RequestListSort.Target, 2, 10), world.Asked?.Query);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal("mine, completed, page 2, searched: 1 request", entry.Detail);
        Assert.DoesNotContain("Santos", entry.Detail);
    }

    [Fact]
    public async Task AnEmptyPage_IsLogged_WithoutSubjects()
    {
        await using var host = Host();

        var body = await Body(await AsRequester(host).GetAsync(Base), HttpStatusCode.OK);

        Assert.Empty(body.GetProperty("items").EnumerateArray());
        Assert.Equal(0, body.GetProperty("counts").GetProperty("all").GetInt32());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Null(entry.SubjectType);
        Assert.Null(entry.SubjectIds);
        Assert.Equal("mine, all, page 1: 0 requests", entry.Detail);
    }

    [Fact]
    public async Task BadParameters_Answer400_WithTheirFields_AndNothingIsRead()
    {
        await using var host = Host();

        var body = await Body(
            await AsRequester(host).GetAsync($"{Base}?scope=everyone&status=open&sort=name&search=x&page=0&pageSize=51"), HttpStatusCode.BadRequest);

        var fields = body.GetProperty("errors").EnumerateObject().Select(p => p.Name).Order().ToList();
        Assert.Equal(new[] { "page", "pageSize", "scope", "search", "sort", "status" }, fields);
        Assert.Null(world.Asked);
        Assert.Empty(Log(host).Entries);
    }

    [Theory]
    [InlineData("team")]
    [InlineData("approvals")]
    public async Task TheListsNotBuiltYet_Answer400(string scope)
    {
        await using var host = Host();

        var body = await Body(await AsRequester(host).GetAsync($"{Base}?scope={scope}"), HttpStatusCode.BadRequest);

        Assert.Equal("This list isn't available yet.", body.GetProperty("errors").GetProperty("scope")[0].GetString());
        Assert.Null(world.Asked);
    }

    [Fact]
    public async Task WithoutTheViewPermission_TheListIsForbidden_AndTheRefusalLogged()
    {
        await using var host = Host();
        var client = host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsCreate);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(Base)).StatusCode);
        Assert.Null(world.Asked);
        Assert.Equal(AccessEvents.AccessDenied, Assert.Single(Log(host).Entries).Event);
    }

    [Fact]
    public async Task WithoutSigningIn_TheListIsRefused()
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().GetAsync(Base)).StatusCode);
        Assert.Null(world.Asked);
    }

    [Fact]
    public async Task WhenTheLogCantBeWritten_NothingIsShown()
    {
        await using var host = Host();
        world.Rows = [Row(1950, MedicalRequestStage.Scheduled, 458, "WellCare Medical Clinic")];
        world.Counts = new() { [MedicalRequestStage.Scheduled] = 1 };
        Log(host).FailWith = new InvalidOperationException("The database is unreachable.");

        var response = await AsRequester(host).GetAsync(Base);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Santos", await response.Content.ReadAsStringAsync());
    }

    private sealed class ListWorld : IRequestListStore
    {
        public List<RequestListRow> Rows { get; set; } = [];

        public bool HasMore { get; set; }

        public Dictionary<MedicalRequestStage, int> Counts { get; set; } = [];

        public (RequestListQuery Query, int UserId)? Asked { get; private set; }

        public Task<RequestListPage> ListAsync(RequestListQuery query, int userId, CancellationToken cancellationToken)
        {
            Asked = (query, userId);
            return Task.FromResult(new RequestListPage(Rows, HasMore, Counts));
        }
    }

    private sealed class ManilaCalendars : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }
}
