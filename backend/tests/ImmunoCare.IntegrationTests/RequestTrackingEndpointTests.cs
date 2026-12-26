using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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
/// Team Requests over HTTP (medical-request-tracking.md, section 4): the parameters, the permissions, the answers and the
/// access log, with the real query service over an in-memory store. Scoping is tested for real in the database tests.
/// </summary>
public sealed class RequestTrackingEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private readonly World world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestTrackingStore>(_ => world);
            services.AddScoped<ITrackingCommands>(_ => world);
            services.AddScoped<IAssignableUsers>(_ => world);
            services.AddScoped<IRequestingUnitTeams>(_ => world);
            services.AddScoped<IRequestViewHistory>(_ => world);
            services.AddScoped<IWorkingCalendars>(_ => world);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Client(WebApplicationFactory<Program> host, params string[] permissions) =>
        host.CreateClient().SignedInAs(7, 1, [Permissions.MedicalRequestsView, .. permissions]);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage Command(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, $"{Base}/{path}") { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Add("Idempotency-Key", World.Key);
        return request;
    }

    // ---- Who may ask ----

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", $"{Base}/tracking" }, { "GET", $"{Base}/tracking/filters" }, { "GET", $"{Base}/dashboard" }, { "GET", $"{Base}/quick-track" }, { "GET", $"{Base}/search?mine=true" },
        { "GET", $"{Base}/export.csv" },
        { "GET", $"{Base}/5/tracking" }, { "GET", $"{Base}/5/assignable-users" }, { "PUT", $"{Base}/5/assignee" }, { "POST", $"{Base}/5/reminders/crew" },
        { "POST", $"{Base}/5/links" }, { "DELETE", $"{Base}/5/links/3" },
        { "GET", "/api/requesting-units" }, { "GET", "/api/users/9/requesting-units" }, { "PUT", "/api/users/9/requesting-units" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task EveryEndpoint_NeedsASignIn_AndItsPermission(string method, string path)
    {
        await using var host = Host();
        HttpRequestMessage Request() => new(new HttpMethod(method), path) { Content = method is "PUT" or "POST" ? JsonContent.Create(new { }) : null };

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Request())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, "none").SendAsync(Request())).StatusCode);
        Assert.Empty(world.Calls);
    }

    [Theory]
    [InlineData("tracking", "team", Permissions.MedicalRequestsViewTeam)]
    [InlineData("tracking", "all", Permissions.MedicalRequestsViewAll)]
    [InlineData("dashboard", "team", Permissions.MedicalRequestsViewTeam)]
    [InlineData("dashboard", "all", Permissions.MedicalRequestsViewAll)]
    [InlineData("quick-track", "team", Permissions.MedicalRequestsViewTeam)]
    [InlineData("quick-track", "all", Permissions.MedicalRequestsViewAll)]
    public async Task AScope_WithoutItsPermission_Answers403_ReadsNothing_AndIsLogged(string path, string scope, string permission)
    {
        await using var host = Host();

        // Approving isn't viewing all: that would open the hub's All scope to every approver.
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(host, Permissions.MedicalRequestsApprove).GetAsync($"{Base}/{path}?scope={scope}")).StatusCode);

        Assert.Empty(world.Calls);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.AccessDenied, $"GET api/medical-requests/{path}: needs {permission}"), (entry.Event, entry.Detail));
        Assert.Equal(HttpStatusCode.OK, (await Client(host, permission).GetAsync($"{Base}/{path}?scope={scope}")).StatusCode);
    }

    // ---- The lists ----

    [Fact]
    public async Task TheList_AnswersItsPage_AndLogsTheCrew_NeverTheSearch()
    {
        await using var host = Host();
        var client = Client(host, Permissions.MedicalRequestsViewTeam);

        var body = await Body(await client.GetAsync($"{Base}/tracking?scope=team&status=in-progress&q=Santos&sort=-crew&page=2&pageSize=5"), HttpStatusCode.OK);

        Assert.Equal((RequestScope.Team, "Santos"), (world.Filter!.Scope, world.Filter.Text));
        Assert.Equal(2, body.GetProperty("total").GetInt32());
        var item = body.GetProperty("items")[0];
        Assert.Equal(("IMC-REQ-2026-000005", "PendingApproval", "Santos, Ana", "09:30"), (
            item.GetProperty("requestNumber").GetString(), item.GetProperty("status").GetString(),
            item.GetProperty("crew").GetProperty("name").GetString(), item.GetProperty("clinic").GetProperty("appointmentTime").GetString()));
        Assert.Equal(JsonValueKind.Null, body.GetProperty("groups").ValueKind);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.RequestsListed, "tracking, team, in-progress, page 2, searched: 2 requests"), (entry.Event, entry.Detail));
        Assert.Equal([458, 459], entry.SubjectIds!);
    }

    [Fact]
    public async Task Groups_LogTheCrewTheyName_AndClinicsNobody()
    {
        await using var host = Host();
        await Body(await Client(host).GetAsync($"{Base}/tracking?groupBy=crew"), HttpStatusCode.OK);
        await Body(await Client(host).GetAsync($"{Base}/tracking?groupBy=clinic"), HttpStatusCode.OK);

        Assert.Equal(["tracking, my, grouped, page 1: 1 group", "tracking, my, grouped, page 1: 1 group"], Log(host).Entries.Select(e => e.Detail));
        Assert.Equal([458], Log(host).Entries[0].SubjectIds!);
        Assert.Null(Log(host).Entries[1].SubjectIds);
    }

    [Fact]
    public async Task TheFiltersChoices_ComeFromEverythingTheViewerCanOpen_AndNameNobody()
    {
        await using var host = Host();
        var body = await Body(await Client(host).GetAsync($"{Base}/tracking/filters"), HttpStatusCode.OK);

        Assert.Equal(RequestScope.Accessible, world.Filter!.Scope);
        Assert.Equal((1, "PEME"), (body.GetProperty("serviceTypes")[0].GetProperty("id").GetInt32(), body.GetProperty("serviceTypes")[0].GetProperty("name").GetString()));
        Assert.Equal((4, "WellCare"), (body.GetProperty("clinics")[0].GetProperty("id").GetInt32(), body.GetProperty("clinics")[0].GetProperty("name").GetString()));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WrongParameters_Answer400_WithTheirFields()
    {
        await using var host = Host();
        var body = await Body(await Client(host).GetAsync($"{Base}/tracking?scope=everyone&sort=age"), HttpStatusCode.BadRequest);
        Assert.Equal(["scope", "sort"], body.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order());
        await Body(await Client(host).GetAsync($"{Base}/dashboard?from=2026-02-02&to=2026-01-01"), HttpStatusCode.BadRequest);
        await Body(await Client(host).GetAsync($"{Base}/quick-track?scope=x"), HttpStatusCode.BadRequest);
        await Body(await Client(host).GetAsync($"{Base}/search"), HttpStatusCode.BadRequest);
        Assert.Empty(world.Calls);
    }

    [Theory]
    [InlineData("tracking")]
    [InlineData("search?by=crewId&value=CR-1")]
    [InlineData("export.csv")]
    public async Task WithoutTheAccessLog_NoNamesAreSent(string path)
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("down");
        var response = await Client(host, Permissions.MedicalRequestsExport).GetAsync($"{Base}/{path}");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Santos", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Counts_AreNotLogged_AndReadyForDeploymentShowsOnlyWithTheOutcome()
    {
        await using var host = Host();
        await Body(await Client(host).GetAsync($"{Base}/dashboard"), HttpStatusCode.OK);
        static IEnumerable<string?> Keys(JsonElement body) => body.GetProperty("presets").EnumerateArray().Select(p => p.GetProperty("key").GetString());
        Assert.DoesNotContain("ready-for-deployment", Keys(await Body(await Client(host).GetAsync($"{Base}/quick-track"), HttpStatusCode.OK)));
        Assert.Contains("ready-for-deployment", Keys(await Body(await Client(host, Permissions.MedicalRequestsViewClearance).GetAsync($"{Base}/quick-track"), HttpStatusCode.OK)));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task ASingleMatch_CountsAsAView_UnlessViewedJustNow()
    {
        await using var host = Host();
        world.Rows = world.Rows[..1];

        var body = await Body(await Client(host).GetAsync($"{Base}/search?by=requestId&value=000005"), HttpStatusCode.OK);
        Assert.Equal("Able Seaman", body.GetProperty("match").GetProperty("position").GetString());
        Assert.Equal(6, body.GetProperty("match").GetProperty("steps").GetArrayLength());
        Assert.Equal(["tracking, search, page 1, searched: 1 request", "request 5: search"], Log(host).Entries.Select(e => e.Detail));
        Assert.Equal(AccessEvents.MedicalRequestViewed, Log(host).Entries[1].Event);

        world.Viewed = true;
        await Client(host).GetAsync($"{Base}/search?by=requestId&value=000005");
        Assert.Equal(3, Log(host).Entries.Count);
    }

    // ---- The export (decision 9) ----

    private static HttpClient Exporter(WebApplicationFactory<Program> host, params string[] extra) => Client(host, [Permissions.MedicalRequestsExport, .. extra]);

    [Fact]
    public async Task TheExport_IsAFile_LoggedBeforeWithItsFiltersAndRows_NeverTheSearch()
    {
        await using var host = Host();
        world.Rows[1] = world.Rows[1] with { CrewFamilyName = "=HYPERLINK(\"http://x\")" };

        var response = await Exporter(host, Permissions.MedicalRequestsViewTeam)
            .GetAsync($"{Base}/export.csv?scope=team&status=in-progress&serviceType=1&clinicId=4&from=2026-12-01&to=2026-12-31&q=Santos&sort=crew");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/csv", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Matches(@"^medical-requests-\d{4}-\d{2}-\d{2}\.csv$", response.Content.Headers.ContentDisposition.FileName);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal([0xEF, 0xBB, 0xBF], bytes[..3]);
        var lines = System.Text.Encoding.UTF8.GetString(bytes[3..]).Split("\r\n");
        Assert.Equal(4, lines.Length);
        Assert.Equal(string.Join(',', TrackingExport.Columns.Select(c => $"\"{c}\"")), lines[0]);
        Assert.StartsWith("\"IMC-REQ-2026-000005\",\"CR-458\",\"Santos, Ana\",\"PEME\",\"HR\",\"WellCare\",\"2027-01-05\",\"09:30\",\"Pending Approval\",", lines[1]);
        Assert.Contains("\"'=HYPERLINK(\"\"http://x\"\"), Ana\"", lines[2]);

        Assert.Equal((RequestScope.Team, "Santos"), (world.Filter!.Scope, world.Filter.Text));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.RequestsExported, entry.Event);
        Assert.Equal("export, scope team, status in-progress, service type 1, clinic 4, from 2026-12-01, to 2026-12-31, search: yes: 2 requests", entry.Detail);
        Assert.Equal([458, 459], entry.SubjectIds!);
    }

    [Fact]
    public async Task SelectedRows_ReplaceTheFilters_AndStayInTheScope()
    {
        await using var host = Host();
        world.Rows = world.Rows[..1];

        await (await Exporter(host).GetAsync($"{Base}/export.csv?ids=5,6,5&scope=accessible")).Content.ReadAsStringAsync();

        Assert.Equal(RequestScope.Accessible, world.Filter!.Scope);
        Assert.Equal([5, 6], world.Filter.Ids!.Order());
        Assert.Equal("export, scope accessible, 2 selected: 1 request", Assert.Single(Log(host).Entries).Detail);

        foreach (var wrong in new[] { "ids=", "ids=5,x", "ids=0", "ids=-1", $"ids={string.Join(',', Enumerable.Range(1, 201))}", "ids=5&status=closed", "ids=5&q=santos", "scope=x" })
        {
            await Body(await Exporter(host).GetAsync($"{Base}/export.csv?{wrong}"), HttpStatusCode.BadRequest);
        }

        Assert.Single(Log(host).Entries);
    }

    [Fact]
    public async Task ATooLargeExport_Answers400_WithTheCount_AndSendsNothing()
    {
        await using var host = Host();
        world.Total = TrackingExport.MaxRows + 1;
        var body = await Body(await Exporter(host).GetAsync($"{Base}/export.csv"), HttpStatusCode.BadRequest);
        Assert.Equal((TrackingExport.TooLargeCode, 5001), (body.GetProperty("code").GetString(), body.GetProperty("count").GetInt32()));
        Assert.DoesNotContain("Santos", body.GetRawText());
        Assert.Empty(Log(host).Entries);

        world.Total = TrackingExport.MaxRows;
        Assert.Equal(HttpStatusCode.OK, (await Exporter(host).GetAsync($"{Base}/export.csv")).StatusCode);
    }

    [Fact]
    public async Task ReadyForDeployment_CantBeExported_EvenWithTheOutcome()
    {
        await using var host = Host();
        var body = await Body(await Exporter(host, Permissions.MedicalRequestsViewClearance).GetAsync($"{Base}/export.csv?preset=ready-for-deployment"), HttpStatusCode.BadRequest);
        Assert.True(body.GetProperty("errors").TryGetProperty("preset", out _));
        Assert.Empty(world.Calls);
        Assert.Equal(HttpStatusCode.OK, (await Exporter(host).GetAsync($"{Base}/export.csv?preset=my-recent")).StatusCode);
    }

    [Fact]
    public async Task TheExport_NeedsItsPermission_AndItsScopes_AndTheRefusalIsLogged()
    {
        await using var host = Host();
        await Body(await Client(host, Permissions.MedicalRequestsViewAll).GetAsync($"{Base}/export.csv?scope=all"), HttpStatusCode.Forbidden);
        await Body(await Exporter(host).GetAsync($"{Base}/export.csv?scope=all"), HttpStatusCode.Forbidden);
        Assert.Empty(world.Calls);
        Assert.Equal(
            [$"GET api/medical-requests/export.csv: needs {Permissions.MedicalRequestsExport}", $"GET api/medical-requests/export.csv: needs {Permissions.MedicalRequestsViewAll}"],
            Log(host).Entries.Select(e => e.Detail));
    }

    // ---- The commands ----

    [Fact]
    public async Task ACommand_PassesItsKeyAndBody_AndAReplaySaysSo()
    {
        await using var host = Host();
        var client = Client(host);
        world.Result = new TrackingResult(TrackingOutcome.Done, 31);

        Assert.Equal(31, (await Body(await client.SendAsync(Command(HttpMethod.Put, "5/assignee", new { assigneeUserId = 9, previousAssigneeUserId = 8, note = "n" })), HttpStatusCode.OK)).GetProperty("id").GetInt32());
        await Body(await client.SendAsync(Command(HttpMethod.Post, "5/reminders/crew", new { template = "documents" })), HttpStatusCode.OK);
        await Body(await client.SendAsync(Command(HttpMethod.Post, "5/links", new { requestId = 6, type = "Related" })), HttpStatusCode.OK);
        world.Result = new TrackingResult(TrackingOutcome.Replayed, 3);
        var replay = await client.SendAsync(Command(HttpMethod.Delete, "5/links/3"));

        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());
        Assert.Equal(
            [$"assign 5 {new AssignInput(9, 8, "n")}", $"remind 5 {new CrewReminderInput("documents", null)}", $"link 5 {new LinkInput(6, "Related")}", "unlink 5 3"],
            world.Calls);
    }

    [Theory]
    [InlineData(TrackingCodes.Stale)]
    [InlineData(TrackingCodes.RequestClosed)]
    [InlineData(TrackingCodes.ReminderLimit)]
    [InlineData(TrackingCodes.TemplateNotApplicable)]
    [InlineData(TrackingCodes.AlreadyLinked)]
    public async Task AConflict_Answers409_WithItsCode(string code)
    {
        await using var host = Host();
        world.Result = new TrackingResult(TrackingOutcome.Conflict, Code: code, NextReminderAt: code == TrackingCodes.ReminderLimit ? World.Next : null);

        var body = await Body(await Client(host).SendAsync(Command(HttpMethod.Post, "5/reminders/crew", new { template = "contact-us" })), HttpStatusCode.Conflict);

        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.NotEqual("Conflict", body.GetProperty("title").GetString());
        Assert.Equal(code == TrackingCodes.ReminderLimit, body.TryGetProperty("nextReminderAt", out _));
    }

    [Fact]
    public async Task ARefusal_NotFound_AndErrors_AnswerAsTheyShould()
    {
        await using var host = Host();
        var client = Client(host);
        world.Result = new TrackingResult(TrackingOutcome.Refused, MissingPermission: Permissions.MedicalRequestsLink);
        await Body(await client.SendAsync(Command(HttpMethod.Post, "5/links", new { requestId = 6, type = "Related" })), HttpStatusCode.Forbidden);
        // The route's pattern, not the request.
        Assert.Equal($"POST api/medical-requests/{{id:int}}/links: needs {Permissions.MedicalRequestsLink}", Assert.Single(Log(host).Entries).Detail);

        world.Result = TrackingResult.NotFound;
        await Body(await client.SendAsync(Command(HttpMethod.Delete, "5/links/3")), HttpStatusCode.NotFound);

        var errors = new FieldErrors();
        errors.Add(TrackingFields.OtherRequest, "x");
        world.Result = TrackingResult.Invalid(errors);
        var body = await Body(await client.SendAsync(Command(HttpMethod.Post, "5/links", new { })), HttpStatusCode.BadRequest);
        Assert.True(body.GetProperty("errors").TryGetProperty(TrackingFields.OtherRequest, out _));
    }

    [Fact]
    public async Task AssignableUsers_NeedAssign_AndAnOpenableRequest()
    {
        await using var host = Host();
        await Body(await Client(host).GetAsync($"{Base}/5/assignable-users"), HttpStatusCode.Forbidden);
        Assert.Empty(world.Calls);
        var allowed = Client(host, Permissions.MedicalRequestsAssign);
        Assert.Equal("Bea", (await Body(await allowed.GetAsync($"{Base}/5/assignable-users?q=be"), HttpStatusCode.OK)).GetProperty("items")[0].GetProperty("name").GetString());
        await Body(await allowed.GetAsync($"{Base}/6/assignable-users"), HttpStatusCode.NotFound);
    }

    // ---- Teams ----

    [Fact]
    public async Task Teams_AreReadAndReplaced_ByUserAdministrators()
    {
        await using var host = Host();
        var admin = host.CreateClient().SignedInAs(1, 1, Permissions.UsersManage);
        Task<HttpResponseMessage> Put(int user, object body) => admin.PutAsJsonAsync($"/api/users/{user}/requesting-units", body);

        Assert.Equal(1, (await Body(await admin.GetAsync("/api/requesting-units"), HttpStatusCode.OK)).GetArrayLength());
        Assert.Equal(2, (await Body(await admin.GetAsync("/api/users/9/requesting-units"), HttpStatusCode.OK)).GetProperty("requestingUnitIds")[0].GetInt32());
        await Body(await admin.GetAsync("/api/users/404/requesting-units"), HttpStatusCode.NotFound);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(9, new { requestingUnitIds = new[] { 2 } })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Put(9, new { requestingUnitIds = Array.Empty<int>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(9, new { requestingUnitIds = new[] { 77 } })).StatusCode);
        // Leaving the list out isn't "no teams".
        Assert.Equal(HttpStatusCode.BadRequest, (await Put(9, new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Put(404, new { requestingUnitIds = new[] { 2 } })).StatusCode);
    }

    private sealed class World : IRequestTrackingStore, ITrackingCommands, IAssignableUsers, IRequestingUnitTeams, IRequestViewHistory, IWorkingCalendars
    {
        public static readonly string Key = Guid.NewGuid().ToString();
        public static readonly DateTimeOffset Next = new(2026, 12, 27, 1, 0, 0, TimeSpan.Zero);

        public List<string> Calls { get; } = [];
        public TrackingFilter? Filter { get; private set; }
        public bool Viewed { get; set; }
        public int? Total { get; set; }
        public TrackingResult Result { get; set; } = TrackingResult.NotFound;
        public List<TrackingRow> Rows { get; set; } = [Row(5, 458), Row(6, 459)];

        private static TrackingRow Row(int id, int crew) => new(
            id, $"IMC-REQ-2026-00000{id}", MedicalRequestStage.PendingApproval, crew, "Santos", "Ana", $"CR-{crew}", 1, "PEME", 4, "WellCare",
            new DateOnly(2027, 1, 5), new TimeOnly(9, 30), null, null, new DateTimeOffset(2026, 12, 24, 1, 0, 0, TimeSpan.Zero));

        private T Read<T>(TrackingFilter filter, T value)
        {
            Filter = filter;
            Calls.Add("read");
            return value;
        }

        public Task<TrackingPage> ListAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingSort sort, bool descending, int page, int pageSize, CancellationToken cancellationToken) =>
            Task.FromResult(Read(filter, new TrackingPage(Rows, Total ?? Rows.Count)));

        public Task<TrackingGroupPage> GroupsAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, int page, int pageSize, CancellationToken cancellationToken) =>
            Task.FromResult(Read(filter, new TrackingGroupPage(
                [new TrackingGroupRow(group == TrackingGroup.Crew ? 458 : 4, "One", null, new Dictionary<MedicalRequestStage, int> { [MedicalRequestStage.Completed] = 1 })], 1)));

        public Task<IReadOnlyDictionary<int, int>> GroupMembersAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, IReadOnlyCollection<int> keys, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, int>>(Read(filter, new Dictionary<int, int>()));

        public Task<IReadOnlyList<int>> IdsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<int>>(Read(filter, Array.Empty<int>()));

        public Task<TrackingFilterOptionsView> FilterOptionsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult(Read(filter, new TrackingFilterOptionsView([new NamedReference(1, "PEME")], [new NamedReference(4, "WellCare")])));

        public Task<IReadOnlyDictionary<MedicalRequestStage, int>> StageCountsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<MedicalRequestStage, int>>(Read(filter, new Dictionary<MedicalRequestStage, int> { [MedicalRequestStage.Completed] = 2 }));

        public Task<IReadOnlyList<decimal>> TurnaroundDaysAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<decimal>>(Read(filter, Array.Empty<decimal>()));

        public Task<IReadOnlyList<ClearedRequest>> ClearedAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClearedRequest>>(Read(filter, Array.Empty<ClearedRequest>()));

        public Task<IReadOnlyList<TrackingFacts>> FactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TrackingFacts>>([.. Rows.Where(r => requestIds.Contains(r.Id)).Select(r => new TrackingFacts(r.Id, r.RequestedAt, [], new RequestIssueFacts(
                new SlaFacts(r.Stage, null, r.RequestedAt, null, 5), r.AppointmentDate, "Asia/Manila", EscalationOpen: false, Steps: null, [], [])))]);

        public Task<IReadOnlyList<TrackingExportFacts>> ExportFactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TrackingExportFacts>>([.. requestIds.Select(id => new TrackingExportFacts(id, "HR", new DateOnly(2027, 1, 15), null, null))]);

        public Task<TrackingMatchData> MatchAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult(new TrackingMatchData("Able Seaman", null, "HR"));

        private Task<TrackingResult> Did(string call)
        {
            Calls.Add(call);
            return Task.FromResult(Result);
        }

        private Task<TrackingResult> Did(string call, string? key)
        {
            Assert.Equal(Key, key);
            return Did(call);
        }

        public Task<TrackingResult> AssignAsync(int requestId, AssignInput input, string? idempotencyKey, CancellationToken cancellationToken) => Did($"assign {requestId} {input}", idempotencyKey);

        public Task<TrackingResult> RemindCrewAsync(int requestId, CrewReminderInput input, string? idempotencyKey, CancellationToken cancellationToken) => Did($"remind {requestId} {input}", idempotencyKey);

        public Task<TrackingResult> LinkAsync(int requestId, LinkInput input, string? idempotencyKey, CancellationToken cancellationToken) => Did($"link {requestId} {input}", idempotencyKey);

        public Task<TrackingResult> UnlinkAsync(int requestId, int linkId, string? idempotencyKey, CancellationToken cancellationToken) => Did($"unlink {requestId} {linkId}", idempotencyKey);

        public Task<AssignableUsersView?> FindAsync(int requestId, RequestScopeViewer viewer, string? search, CancellationToken cancellationToken)
        {
            Calls.Add($"assignable {requestId} {search}");
            return Task.FromResult(requestId == 5 ? new AssignableUsersView([new AssignableUserView(9, "Bea", ["Crewing Officer"])], false) : null);
        }

        public Task<IReadOnlyList<RequestingUnitView>> UnitsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RequestingUnitView>>([new RequestingUnitView(2, "HR", "HR", true)]);

        public Task<UserRequestingUnitsView?> OfUserAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult(userId == 404 ? null : new UserRequestingUnitsView(userId, [2]));

        public Task<TeamChangeOutcome> SetAsync(int userId, IReadOnlyCollection<int> requestingUnitIds, CancellationToken cancellationToken) =>
            Task.FromResult(userId == 404 ? TeamChangeOutcome.UserNotFound : requestingUnitIds.Contains(77) ? TeamChangeOutcome.UnitNotFound : TeamChangeOutcome.Done);

        public Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken) => Task.FromResult(Viewed);

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }
}
