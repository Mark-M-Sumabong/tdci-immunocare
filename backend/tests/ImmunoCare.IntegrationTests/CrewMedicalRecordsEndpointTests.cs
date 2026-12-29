using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The Crew Medical Records hub over HTTP (crew-medical-records.md, section 4): permissions, parameters, what a status-only
/// viewer never gets, and the access log, with the real services over an in-memory store. The queries themselves are tested
/// in the database tests.
/// </summary>
public sealed class CrewMedicalRecordsEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/crew-medical-records";
    private const string Secret = "Clinical secret";
    private readonly World world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<ICrewRecordStore>(p => new WorldRecords(world, p.GetRequiredService<ICurrentClient>()));
            services.AddScoped<IRecordUpdateStore>(p => new WorldUpdates(world, p.GetRequiredService<ICurrentClient>()));
            services.AddScoped<IWorkingCalendars>(_ => world);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Viewer(WebApplicationFactory<Program> host, params string[] permissions) =>
        host.CreateClient().SignedInAs(World.Requester, 1, [Permissions.CrewRecordsView, .. permissions]);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static HttpRequestMessage Ask(int crewId, string? key = null, int assignee = World.Officer)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{crewId}/update-requests")
        {
            Content = JsonContent.Create(new { reasonCode = "other", assigneeUserId = assignee }),
        };
        request.Headers.Add("Idempotency-Key", key ?? Guid.NewGuid().ToString());
        return request;
    }

    // ---- Who may ask ----

    [Theory]
    [InlineData("GET", "")]
    [InlineData("GET", "/filters")]
    [InlineData("GET", "/dashboard")]
    [InlineData("GET", "/8/preview")]
    [InlineData("GET", "/update-request-options")]
    [InlineData("POST", "/8/update-requests")]
    [InlineData("POST", "/update-requests/1/cancel")]
    [InlineData("POST", "/update-requests/1/fulfil")]
    public async Task EveryEndpoint_NeedsASignIn_AndCrewRecordsView(string method, string path)
    {
        await using var host = Host();
        HttpRequestMessage Request() => new(new HttpMethod(method), Base + path) { Content = method == "POST" ? JsonContent.Create(new { }) : null };

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Request())).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, Permissions.CrewRecordsEdit, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsRequestUpdate)
            .SendAsync(Request())).StatusCode);
        Assert.Equal(0, world.Reads);
        Assert.Equal(AccessEvents.AccessDenied, Assert.Single(Log(host).Entries).Event);
    }

    [Fact]
    public async Task AskingForAnUpdate_NeedsItsOwnPermission()
    {
        await using var host = Host();
        Assert.Equal(HttpStatusCode.Forbidden, (await Viewer(host).GetAsync($"{Base}/update-request-options")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Viewer(host).SendAsync(Ask(World.Crew))).StatusCode);

        Assert.Empty(world.Updates);
        Assert.Equal([AccessEvents.AccessDenied, AccessEvents.CrewRecordRefused], Log(host).Entries.Select(e => e.Event));
        Assert.Equal("POST api/crew-medical-records/{crewId:int}/update-requests: needs crew-records.request-update", Log(host).Entries[1].Detail);
    }

    // ---- The list and the tiles ----

    [Fact]
    public async Task TheList_AnswersItsPage_AndLogsTheCrew_NeverTheSearch()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host).GetAsync($"{Base}?q=Aquino&status=unfit&expiryWithin=30&preset=expiring-soon&sort=-nextExpiry&page=2&pageSize=5"));

        var query = world.Query!;
        Assert.Equal(("Aquino", CrewMedicalStatus.Unfit, CrewRecordPreset.ExpiringSoon), (query.Filter.Text, query.Filter.Status, query.Filter.Preset));
        Assert.Equal((CrewRecordSort.NextExpiry, true, 2, 5), (query.Sort, query.Descending, query.Page, query.PageSize));
        Assert.Equal(30, query.Filter.Expiry!.ExpiresTo.DayNumber - query.Filter.Expiry.ExpiresFrom!.Value.DayNumber);
        Assert.Equal(
            """{"crewId":8,"employeeNumber":"CRW-00815","name":"Aquino, Alvin","rank":"Oiler","vessel":{"id":3,"name":"MV Coral Horizon","assignment":"onboard"},"medicalStatus":"unfit","nextExpiry":"2099-01-15","compliance":"compliant","readiness":"not-ready","updateRequested":false}""",
            body.GetProperty("items")[0].GetRawText());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.CrewRecordsListed, "crew records, page 2, searched: 1 crew"), (entry.Event, entry.Detail));
        Assert.Equal([World.Crew], entry.SubjectIds!);
    }

    [Theory]
    [InlineData("status=healthy", "status")]
    [InlineData("compliance=yes", "compliance")]
    [InlineData("preset=all", "preset")]
    [InlineData("expiryWithin=45", "expiryWithin")]
    [InlineData("sort=salary", "sort")]
    [InlineData("page=0", "page")]
    [InlineData("pageSize=51", "pageSize")]
    public async Task AnUnknownParameter_Answers400_AndReadsNothing(string query, string field)
    {
        await using var host = Host();
        var body = await Body(await Viewer(host).GetAsync($"{Base}?{query}"), HttpStatusCode.BadRequest);

        Assert.True(body.GetProperty("errors").TryGetProperty(field, out _));
        Assert.Equal(0, world.Reads);
    }

    [Fact]
    public async Task WhenTheAccessLogFails_NoRecordIsSent()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("No database.");
        foreach (var path in new[] { "", "/8/preview" })
        {
            var response = await Viewer(host, Permissions.CrewRecordsViewClinical).GetAsync(Base + path);
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.DoesNotContain("Aquino", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheTiles_ArePercentagesOfActiveCrew_AndAreKeptPerCompany()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host).GetAsync($"{Base}/dashboard"));
        await Body(await Viewer(host).GetAsync($"{Base}/dashboard"));
        Assert.Equal((3, 66.7m), (body.GetProperty("totalCrew").GetInt32(), body.GetProperty("validClearances").GetProperty("percent").GetDecimal()));
        Assert.Equal(1, world.Counts);

        await Body(await host.CreateClient().SignedInAs(9, 2, Permissions.CrewRecordsView).GetAsync($"{Base}/dashboard"));
        Assert.Equal(2, world.Counts);
        Assert.Empty(Log(host).Entries);
    }

    // ---- The preview ----

    [Fact]
    public async Task AStatusOnlyViewer_GetsNoClinicalField_InAnyResponse()
    {
        await using var host = Host();
        var client = Viewer(host, Permissions.CrewRecordsEdit, Permissions.CrewRecordsRequestUpdate);
        foreach (var path in new[] { "", "/filters", "/dashboard", "/8/preview", "/8/preview?tab=certificates", "/8/preview?tab=history", "/update-request-options" })
        {
            var response = await client.GetAsync(Base + path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var text = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
            foreach (var field in new[] { "issuer", "restrictionSummary", "physicianName", "notes", "hasProblem", "outcome" })
            {
                Assert.DoesNotContain($"\"{field}\"", text, StringComparison.OrdinalIgnoreCase);
            }
        }

        var history = await Body(await client.GetAsync($"{Base}/8/preview?tab=history"));
        Assert.Equal("""{"restricted":true}""", history.GetProperty("history").GetRawText());
        Assert.False(history.TryGetProperty("certificates", out _));
        Assert.Equal(0, world.HistoryReads);
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.CrewRecordClinicalViewed);
        Assert.Contains(Log(host).Entries, e => e is { Event: AccessEvents.CrewRecordViewed, Detail: "preview: history" } && e.SubjectIds!.SequenceEqual([World.Crew]));
    }

    [Fact]
    public async Task AClinicalViewer_GetsBothTabs_AndIsLogged()
    {
        await using var host = Host();
        var client = Viewer(host, Permissions.CrewRecordsViewClinical);
        var certificates = await Body(await client.GetAsync($"{Base}/8/preview"));
        var history = await Body(await client.GetAsync($"{Base}/8/preview?tab=History"));

        Assert.Equal((Secret, "missing"), (certificates.GetProperty("certificates")[0].GetProperty("clinical").GetProperty("issuer").GetString(), certificates.GetProperty("certificates")[1].GetProperty("status").GetString()));
        Assert.Equal(("Unfit", Secret), (history.GetProperty("history").GetProperty("items")[0].GetProperty("outcome").GetString(), history.GetProperty("history").GetProperty("items")[0].GetProperty("notes").GetString()));
        Assert.Equal([AccessEvents.CrewRecordClinicalViewed, AccessEvents.CrewRecordClinicalViewed], Log(host).Entries.Select(e => e.Event));
    }

    [Fact]
    public async Task AnotherCompanysCrewMember_IsNotFound_LikeOneWhoDoesntExist()
    {
        await using var host = Host();
        var other = host.CreateClient().SignedInAs(9, 2, Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsEdit, Permissions.CrewRecordsRequestUpdate);

        async Task<string> Refusal(HttpResponseMessage response)
        {
            var body = await Body(response, HttpStatusCode.NotFound);
            return $"{body.GetProperty("title")}: {body.GetProperty("detail")}";
        }

        Assert.Equal(await Refusal(await other.GetAsync($"{Base}/999/preview")), await Refusal(await other.GetAsync($"{Base}/8/preview")));
        await Refusal(await other.SendAsync(Ask(World.Crew)));
        await Body(await Viewer(host, Permissions.CrewRecordsRequestUpdate).SendAsync(Ask(World.Crew)));
        await Refusal(await other.PostAsJsonAsync($"{Base}/update-requests/1/cancel", new { version = 0 }));
        await Refusal(await other.PostAsJsonAsync($"{Base}/update-requests/1/fulfil", new { version = 0 }));
        Assert.Empty(Log(host).Entries);
        Assert.Equal(HttpStatusCode.BadRequest, (await other.GetAsync($"{Base}/8/preview?tab=examinations")).StatusCode);
    }

    // ---- Request Record Update ----

    [Fact]
    public async Task AnUpdateRequest_IsMadeOnce_AndClosedByWhoMay()
    {
        await using var host = Host();
        var requester = Viewer(host, Permissions.CrewRecordsRequestUpdate);
        var key = Guid.NewGuid().ToString();

        Assert.Equal(1, (await Body(await requester.SendAsync(Ask(World.Crew, key)))).GetProperty("id").GetInt32());
        var replay = await requester.SendAsync(Ask(World.Crew, key));
        Assert.True(replay.IsSuccessStatusCode && replay.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("update-request-open", (await Body(await requester.SendAsync(Ask(World.Crew)), HttpStatusCode.Conflict)).GetProperty("code").GetString());

        // Marking it done needs edit; without a version nothing happens.
        await Body(await requester.PostAsJsonAsync($"{Base}/update-requests/1/fulfil", new { version = 0 }), HttpStatusCode.Forbidden);
        var refused = Log(host).Entries.Last();
        Assert.Equal((AccessEvents.CrewRecordRefused, World.Crew), (refused.Event, Assert.Single(refused.SubjectIds!)));
        await Body(await requester.PostAsJsonAsync($"{Base}/update-requests/1/cancel", new { }), HttpStatusCode.BadRequest);
        Assert.Equal("stale-version", (await Body(await requester.PostAsJsonAsync($"{Base}/update-requests/1/cancel", new { version = 5 }), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        await Body(await requester.PostAsJsonAsync($"{Base}/update-requests/1/cancel", new { version = 0 }));

        var officer = host.CreateClient().SignedInAs(World.Officer, 1, Permissions.CrewRecordsView, Permissions.CrewRecordsEdit);
        Assert.Equal("update-request-closed", (await Body(await officer.PostAsJsonAsync($"{Base}/update-requests/1/fulfil", new { version = 0 }), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        await Body(await requester.SendAsync(Ask(World.Crew)));
        await Body(await officer.PostAsJsonAsync($"{Base}/update-requests/2/fulfil", new { version = 0 }));
        Assert.Equal([RecordUpdateStatus.Cancelled, RecordUpdateStatus.Fulfilled], world.Updates.Select(u => u.Status));
    }

    [Fact]
    public async Task AnInvalidUpdateRequest_NamesItsFields()
    {
        await using var host = Host();
        var requester = Viewer(host, Permissions.CrewRecordsRequestUpdate);
        var empty = await Body(await requester.PostAsJsonAsync($"{Base}/8/update-requests", new { }), HttpStatusCode.BadRequest);
        var assignee = await Body(await requester.SendAsync(Ask(World.Crew, assignee: World.Requester)), HttpStatusCode.BadRequest);

        Assert.Equal(["assigneeUserId", "idempotencyKey", "reasonCode"], empty.GetProperty("errors").EnumerateObject().Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["assigneeUserId"], assignee.GetProperty("errors").EnumerateObject().Select(e => e.Name));
        Assert.Empty(world.Updates);
    }

    // ---- One crew member of company 1 ----

    private sealed class World : IWorkingCalendars
    {
        public const int Crew = 8;
        public const int Requester = 7;
        public const int Officer = 12;

        public int Reads { get; set; }

        public int Counts { get; set; }

        public int HistoryReads { get; set; }

        public CrewRecordListQuery? Query { get; set; }

        public List<RecordUpdateRequest> Updates { get; } = [];

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), new HashSet<DateOnly>()));
    }

    private sealed class WorldRecords(World world, ICurrentClient client) : ICrewRecordStore
    {
        private static readonly DateOnly Expiry = new(2099, 1, 15);

        private static readonly CrewRecordRow Row = new(
            World.Crew, "CRW-00815", "Aquino", "Alvin", "Oiler", 3, "MV Coral Horizon", DeploymentStatus.Onboard,
            new CrewRecordFacts(CrewMedicalStatus.Unfit, false, false, Expiry, null, Expiry, null), false);

        public Task<CrewRecordPage> ListAsync(CrewRecordListQuery query, DateOnly today, CancellationToken cancellationToken)
        {
            world.Reads++;
            world.Query = query;
            return Task.FromResult(new CrewRecordPage([Row], 1));
        }

        public Task<CrewRecordFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new CrewRecordFilterOptionsView([new NamedReference(3, "MV Coral Horizon")], [new CertificateTypeOption("MEDICAL_CERTIFICATE", "Medical Certificate")]));

        public Task<CrewRecordCounts> CountsAsync(DateOnly today, CancellationToken cancellationToken)
        {
            world.Counts++;
            return Task.FromResult(new CrewRecordCounts(3, 2, 2, 1, 0, 1, 1, 1, 1, 95));
        }

        public Task<CrewRecordRow?> FindAsync(int crewId, CancellationToken cancellationToken)
        {
            world.Reads++;
            return Task.FromResult(client.ClientId == 1 && crewId == World.Crew ? Row : null);
        }

        public Task<CrewCertificateFacts> CertificatesAsync(int crewId, CancellationToken cancellationToken)
        {
            CrewCertificate Certificate(int type, CertificateOutcome? outcome)
            {
                var certificate = new CrewCertificate { CertificateTypeId = type, Issuer = Secret, Number = Secret, IssuedOn = new DateOnly(2098, 1, 15), ExpiresOn = Expiry, Outcome = outcome };
                certificate.File();
                return certificate;
            }

            return Task.FromResult(new CrewCertificateFacts(
                [Certificate(1, null), Certificate(2, CertificateOutcome.NotAcceptable)],
                [new ResolvedRequirement(1, true, true)],
                [
                    new CrewCertificateType { Id = 1, Code = "MEDICAL_CERTIFICATE", Name = "Medical Certificate", SortOrder = 10 },
                    new CrewCertificateType { Id = 2, Code = "DRUG_ALCOHOL_TEST", Name = "Drug & Alcohol Test", SortOrder = 40 },
                ]));
        }

        public Task<IReadOnlyList<RecordHistoryItemView>> HistoryAsync(int crewId, CancellationToken cancellationToken)
        {
            world.HistoryReads++;
            return Task.FromResult<IReadOnlyList<RecordHistoryItemView>>(
            [
                new RecordHistoryItemView(1, "CMR-2098-000001", RecordEntryKind.MedicalRecord, RecordEntrySource.Manual, RecordEntryStatus.Active, RecordPurpose.Peme, null,
                    new DateOnly(2098, 1, 15), Secret, Secret, null, FitnessOutcome.Unfit, Secret, Secret, null, null, null, DateTimeOffset.UnixEpoch, "Officer"),
            ]);
        }

        public Task<OpenRecordUpdateView?> OpenUpdateAsync(int crewId, int viewerUserId, bool canEdit, CancellationToken cancellationToken) => Task.FromResult<OpenRecordUpdateView?>(null);

        public Task<RecordUpdateOptionsView> UpdateOptionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new RecordUpdateOptionsView([new RecordUpdateReasonView("other", "Other")], [new NamedReference(World.Officer, "Officer")]));
    }

    private sealed class WorldUpdates(World world, ICurrentClient client) : IRecordUpdateStore, IRecordUpdateSession
    {
        public Task<IRecordUpdateSession> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<IRecordUpdateSession>(this);

        public Task<int?> LockCrewAsync(int crewMemberId, CancellationToken cancellationToken) =>
            Task.FromResult<int?>(client.ClientId == 1 && crewMemberId == World.Crew ? 1 : null);

        public Task<RecordUpdateRequest?> ByKeyAsync(Guid key, CancellationToken cancellationToken) => Task.FromResult(world.Updates.SingleOrDefault(u => u.IdempotencyKey == key));

        public Task<RecordUpdateRequest?> OpenAsync(int crewMemberId, CancellationToken cancellationToken) => Task.FromResult(world.Updates.SingleOrDefault(u => u.IsOpen));

        public Task<RecordUpdateRequest?> FindAsync(int id, CancellationToken cancellationToken) =>
            Task.FromResult(world.Updates.SingleOrDefault(u => u.Id == id && u.ClientId == client.ClientId));

        public Task<bool> IsActiveReasonAsync(string code, CancellationToken cancellationToken) => Task.FromResult(code == "other");

        public Task<bool> AssignableAsync(int userId, CancellationToken cancellationToken) => Task.FromResult(userId == World.Officer);

        public Task AddAsync(RecordUpdateRequest request, CancellationToken cancellationToken)
        {
            request.Id = world.Updates.Count + 1;
            world.Updates.Add(request);
            return Task.CompletedTask;
        }

        public Task NotifyAsync(RecordUpdateRequest request, OutboxEvent outbox, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<bool> CommitAsync(CancellationToken cancellationToken) => Task.FromResult(true);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
