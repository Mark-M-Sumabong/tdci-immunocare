using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>Record Requests over HTTP (record-requests.md, section 5): permissions, parameters and the access log, with a scripted service.</summary>
public sealed class RecordRequestsEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/crew-medical-records/record-requests";
    private readonly Script script = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddScoped<IRecordRequestQueries>(_ => script)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Reader(WebApplicationFactory<Program> host) => host.CreateClient().SignedInAs(7, 1, Permissions.CrewRecordsView);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Theory]
    [InlineData("")]
    [InlineData("/filters")]
    public async Task EveryEndpoint_NeedsASignIn_AndCrewRecordsView(string path)
    {
        await using var host = Host();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().GetAsync(Base + path)).StatusCode);
        string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != Permissions.CrewRecordsView)];
        Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, others).GetAsync(Base + path)).StatusCode);
        Assert.Equal(0, script.Calls);

        await Body(await Reader(host).GetAsync(Base + path));
        Assert.Equal(1, script.Calls);
    }

    [Fact]
    public async Task APage_ReadsItsParameters_AndIsLoggedWithoutTheSearchText()
    {
        await using var host = Host();
        var body = await Body(await Reader(host).GetAsync($"{Base}?view=open&kind=request&reason=other&assignee=4&vessel=none&overdue=true&q=aquino&page=2&pageSize=50"));

        Assert.Equal(
            new RecordRequestInput { View = "open", Kind = "request", Reason = "other", Assignee = 4, Vessel = "none", Overdue = true, Q = "aquino", Page = 2, PageSize = 50 },
            script.Input);
        var row = body.GetProperty("items")[0];
        Assert.Equal(("request", "open", "Omar"), (row.GetProperty("kind").GetString(), row.GetProperty("status").GetString(), row.GetProperty("assignee").GetProperty("name").GetString()));
        // What an update request doesn't have is left out.
        Assert.All(new[] { "number", "about", "subject", "changeType", "priority" }, name => Assert.False(row.TryGetProperty(name, out _)));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.CrewRecordsListed, "record requests, open, searched, page 2: 2 rows"), (entry.Event, entry.Detail));
        Assert.Equal([8], entry.SubjectIds!);
    }

    [Fact]
    public async Task ARefusal_IsLogged_AndAWrongQuestionIsnt()
    {
        await using var host = Host();
        script.Answer = new RecordRequestAnswer(null, MissingPermission: Permissions.CrewRecordsViewClinical);
        await Body(await Reader(host).GetAsync($"{Base}?kind=update"), HttpStatusCode.Forbidden);
        Assert.Equal(
            (AccessEvents.CrewRecordRefused, "GET api/crew-medical-records/record-requests: needs crew-records.view-clinical"),
            Log(host).Entries.Select(e => (e.Event, e.Detail!)).Single());

        script.Answer = new RecordRequestAnswer(null, new Dictionary<string, string[]> { ["view"] = ["No."] });
        Assert.True((await Body(await Reader(host).GetAsync(Base), HttpStatusCode.BadRequest)).GetProperty("errors").TryGetProperty("view", out _));
        Assert.Single(Log(host).Entries);
    }

    [Fact]
    public async Task TheFilters_NameNoCrew_AndArentLogged()
    {
        await using var host = Host();
        var body = await Body(await Reader(host).GetAsync($"{Base}/filters"));

        Assert.Equal((1, 2, 3, 4), (body.GetProperty("counts").GetProperty("mine").GetInt32(), body.GetProperty("counts").GetProperty("open").GetInt32(),
            body.GetProperty("counts").GetProperty("overdue").GetInt32(), body.GetProperty("waitingForMyApproval").GetInt32()));
        Assert.Empty(Log(host).Entries);
    }

    private sealed class Script : IRecordRequestQueries
    {
        private static readonly RecordRequestRowView Row = new(
            "request", 5, null, 8, "CRW-00008", "Aquino, Alvin", true, null, null, null, null, "Other", null, "open", false, null, "Ana", DateTimeOffset.UnixEpoch,
            new NamedReference(4, "Omar"), null, null, 3, false, false, false, false, false);

        public int Calls { get; private set; }

        public RecordRequestInput? Input { get; private set; }

        public RecordRequestAnswer Answer { get; set; } = new(new RecordRequestListView([Row, Row], 52, 2, 50), Used: "open, searched");

        public Task<RecordRequestAnswer> ListAsync(RecordRequestInput input, CancellationToken cancellationToken)
        {
            Calls++;
            Input = input;
            return Task.FromResult(Answer);
        }

        public Task<RecordRequestOptionsView> OptionsAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new RecordRequestOptionsView(new RecordRequestCountsView(1, 2, 3), 4, ["request"], [], [], [], []));
        }
    }
}
