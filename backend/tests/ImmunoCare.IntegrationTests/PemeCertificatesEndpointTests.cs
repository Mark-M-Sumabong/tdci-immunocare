using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// PEME &amp; Certificates over HTTP (peme-certificates.md, sections 4 and 6): permissions, parameters, the access log, and what
/// each viewer's answers leave out. The real service over an in-memory store.
/// </summary>
public sealed class PemeCertificatesEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/peme-certificates";
    private const string Secret = "Clinical secret";
    private const string RequestStart = "/certificates/crew/8/request-start?type=MEDICAL_CERTIFICATE";
    private readonly World world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IWorkforceStore>(world);
            services.AddSingleton<IPemeStore>(world);
            services.AddSingleton<IWorkingCalendars>(world);
            services.AddSingleton<IRecordRenewals>(world);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Viewer(WebApplicationFactory<Program> host, params string[] permissions) =>
        host.CreateClient().SignedInAs(7, 1, [Permissions.PemeView, .. permissions]);

    private static async Task<JsonElement> Body(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Theory]
    [InlineData("/certificates")]
    [InlineData("/certificates/summary")]
    [InlineData("/certificates/crew/8")]
    [InlineData(RequestStart, Permissions.MedicalRequestsCreate)]
    [InlineData("/certificates/export.csv", Permissions.PemeExport)]
    [InlineData("/requests", Permissions.MedicalRequestsView)]
    [InlineData("/requests/export.csv", Permissions.PemeExport, Permissions.MedicalRequestsView)]
    [InlineData("/filters")]
    [InlineData("/rules", Permissions.PemeManage)]
    public async Task EachEndpoint_NeedsASignIn_AndEveryOneOfItsPermissions(string path, params string[] needed)
    {
        await using var host = Host();
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().GetAsync(Base + path)).StatusCode);
        foreach (var missing in needed.Append(Permissions.PemeView))
        {
            string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != missing)];
            Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, others).GetAsync(Base + path)).StatusCode);
        }

        Assert.Equal(0, world.Reads);
        Assert.Equal(HttpStatusCode.OK, (await Viewer(host, needed).GetAsync(Base + path)).StatusCode);
    }

    [Fact]
    public async Task TheCertificates_AnswerTheirPage_AndLogTheCrew_NeverTheSearchOrAFilter()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host).GetAsync($"{Base}/certificates?q=Aquino&preset=expired"));

        var row = body.GetProperty("items")[0];
        Assert.Equal((1, 8, "Aquino, Alvin"), (body.GetProperty("total").GetInt32(), row.GetProperty("crew").GetProperty("crewId").GetInt32(), row.GetProperty("crew").GetProperty("name").GetString()));
        Assert.Equal(
            """{"type":"MEDICAL_CERTIFICATE","name":"Medical Certificate","status":"expired","issuedOn":"2019-01-15","expiresOn":"2020-01-15"}""",
            JsonSerializer.Serialize(row.GetProperty("certificate").EnumerateObject().Take(5).ToDictionary(p => p.Name, p => p.Value)));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.CertificatesListed, "certificates, page 1: 1 certificates"), (entry.Event, entry.Detail));
        Assert.Equal([8], entry.SubjectIds!);
    }

    [Fact]
    public async Task ACertificateThatIsntRequired_NeedsAccessToRecords()
    {
        await using var host = Host();
        async Task<string> Text(string path, params string[] permissions)
        {
            var response = await Viewer(host, [Permissions.PemeExport, .. permissions]).GetAsync(Base + path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return await response.Content.ReadAsStringAsync();
        }

        foreach (var path in new[] { "/certificates", "/certificates/crew/8", "/certificates/export.csv", "/filters", "/certificates/summary" })
        {
            Assert.DoesNotContain("Special", await Text(path), StringComparison.OrdinalIgnoreCase);
            Assert.Equal(!path.EndsWith("summary", StringComparison.Ordinal), (await Text(path, Permissions.CrewRecordsView)).Contains("Special", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Theory]
    [InlineData("/certificates", "status=unfit", "status")]
    [InlineData("/certificates", "renewal=x", "renewal")]
    [InlineData("/certificates", "type=X", "type")]
    [InlineData("/certificates", "preset=x", "preset")]
    [InlineData("/certificates", "sort=outcome", "sort")]
    [InlineData("/certificates", "expiresFrom=2027-01-02&expiresTo=2027-01-01", "expiresTo")]
    [InlineData("/certificates", "pageSize=51", "pageSize")]
    [InlineData("/requests", "waiting=approval,release", "waiting")]
    [InlineData("/requests", "sort=outcome", "sort")]
    [InlineData("/requests", "appointmentFrom=2027-01-02&appointmentTo=2027-01-01", "appointmentTo")]
    [InlineData("/requests", "page=0", "page")]
    public async Task AWrongParameter_IsNamed_AndNothingIsRead(string list, string query, string field)
    {
        await using var host = Host();
        foreach (var path in field is "pageSize" or "page" ? [list] : new[] { list, $"{list}/export.csv" })
        {
            var response = await Viewer(host, Permissions.PemeExport, Permissions.MedicalRequestsView).GetAsync($"{Base}{path}?{query}");

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty(field, out _));
        }

        Assert.Equal(0, world.Reads);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task ARequestsStart_NeedsAKnownCertificate_AndIsLogged()
    {
        await using var host = Host();
        var viewer = Viewer(host, Permissions.MedicalRequestsCreate);
        foreach (var query in new[] { "", "?type=", "?type=X" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await viewer.GetAsync($"{Base}/certificates/crew/8/request-start{query}")).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"{Base}/certificates/crew/9/request-start?type=MEDICAL_CERTIFICATE")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await viewer.GetAsync($"{Base}/certificates/crew/9")).StatusCode);
        Assert.Empty(Log(host).Entries);

        var body = await Body(await viewer.GetAsync($"{Base}/certificates/crew/8/request-start?type=medical_certificate"));
        Assert.Equal(["crew", "purposeId"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("MEDICAL_CERTIFICATE", world.RenewedType);
        Assert.Equal((AccessEvents.CertificateRequestStarted, 8), (Log(host).Entries[0].Event, Assert.Single(Log(host).Entries[0].SubjectIds!)));
    }

    [Fact]
    public async Task ThePemes_SayWhatEachWaitsFor_AndTheCrewIsLogged()
    {
        await using var host = Host();
        var body = await Body(await Viewer(host, Permissions.MedicalRequestsView).GetAsync($"{Base}/requests?waiting=under-review"));

        var row = body.GetProperty("items")[0];
        Assert.Equal(("under-review", "ForReview", 1), (row.GetProperty("waitingFor").GetString(), row.GetProperty("stage").GetString(), body.GetProperty("counts").GetProperty("review").GetInt32()));
        Assert.Equal((AccessEvents.PemesListed, "PEME, page 1: 1 requests", 8), (Log(host).Entries[0].Event, Log(host).Entries[0].Detail, Assert.Single(Log(host).Entries[0].SubjectIds!)));
    }

    /// <summary>The same words for every open request under review, so neither a row, a count nor a column tells a result.</summary>
    [Fact]
    public async Task WithoutOutcomeAccess_NoAnswerTellsAnOutcome()
    {
        await using var host = Host();
        var answers = new List<string>();
        foreach (var clearance in new[] { MedicalClearance.Pending, MedicalClearance.NotCleared, MedicalClearance.ConditionallyCleared })
        {
            world.Clearance = clearance;
            var text = "";
            foreach (var path in new[] { "/requests", "/requests?completed=true", "/requests/export.csv", "/requests/export.csv?completed=true", "/certificates", "/certificates/crew/8", "/filters" })
            {
                var response = await Viewer(host, Permissions.MedicalRequestsView, Permissions.PemeExport, Permissions.CrewRecordsView).GetAsync(Base + path);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                text += await response.Content.ReadAsStringAsync();
            }

            foreach (var word in new[] { "outcome", "validUntil", "Valid Until", "cleared", "evaluation", "release", "finalize", "acceptable", Secret, "TEST-1", "issuer", "physician", "recordId" })
            {
                Assert.DoesNotContain(word, text, StringComparison.OrdinalIgnoreCase);
            }

            answers.Add(text);
        }

        Assert.Single(answers.Distinct());
        Assert.Contains("\"outcome\":\"conditionally-cleared\",\"validUntil\":\"2099-01-15\"",
            await (await Viewer(host, Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewClearance).GetAsync($"{Base}/requests?completed=true")).Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheExports_AreLoggedBeforeTheyAreSent_WithoutTheFiltersValues()
    {
        await using var host = Host();
        var viewer = Viewer(host, Permissions.PemeExport, Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewClearance);
        foreach (var (path, file, accessEvent, detail) in new[]
            {
                ("/certificates/export.csv?status=expired&q=Aquino", "certificates-", AccessEvents.CertificatesExported, "export, filters status, search: 1 certificates"),
                ("/requests/export.csv?waiting=release&q=Aquino", "peme-", AccessEvents.PemesExported, "export, filters waiting for, search: 1 PEMEs"),
            })
        {
            var response = await viewer.GetAsync(Base + path);

            Assert.Equal((HttpStatusCode.OK, "text/csv"), (response.StatusCode, response.Content.Headers.ContentType!.MediaType));
            Assert.True(response.Headers.CacheControl!.NoStore);
            Assert.StartsWith(file, response.Content.Headers.ContentDisposition!.FileName, StringComparison.Ordinal);
            Assert.Equal((accessEvent, detail), (Log(host).Entries[^1].Event, Log(host).Entries[^1].Detail));
        }
    }

    [Fact]
    public async Task AnExportAboveTheLimit_IsRefusedWithTheCount()
    {
        await using var host = Host();
        world.Crew = TrackingExport.MaxRows + 1;
        foreach (var (path, count) in new[] { ("/certificates/export.csv", 5001), ("/requests/export.csv", 5001) })
        {
            var response = await Viewer(host, Permissions.PemeExport, Permissions.MedicalRequestsView).GetAsync(Base + path);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal((TrackingExport.TooLargeCode, count), (problem.GetProperty("code").GetString(), problem.GetProperty("count").GetInt32()));
        }

        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WithoutTheAccessLog_NothingIsSent()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("down");
        foreach (var path in new[] { "/certificates", "/certificates/crew/8", RequestStart, "/certificates/export.csv", "/requests", "/requests/export.csv" })
        {
            var response = await Viewer(host, Permissions.PemeExport, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate).GetAsync(Base + path);

            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            Assert.DoesNotContain("Aquino", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task TheSummary_IsKeptForAMinute_AndNamesNobody()
    {
        await using var host = Host();
        var first = await (await Viewer(host).GetAsync($"{Base}/certificates/summary")).Content.ReadAsStringAsync();
        Assert.Equal(first, await (await Viewer(host, Permissions.CrewRecordsView).GetAsync($"{Base}/certificates/summary")).Content.ReadAsStringAsync());

        Assert.Equal(1, world.Reads);
        Assert.DoesNotContain("Aquino", first, StringComparison.Ordinal);
        Assert.Empty(Log(host).Entries);
    }

    private sealed class World : IWorkforceStore, IPemeStore, IWorkingCalendars, IRecordRenewals
    {
        private static readonly IReadOnlyList<CrewCertificateType> Types =
        [
            new() { Id = 1, ClientId = 1, Code = StandardCrewRecords.MedicalCertificateCode, Name = "Medical Certificate", SortOrder = 1 },
            new() { Id = 2, ClientId = 1, Code = StandardCrewRecords.SpecialExamCode, Name = "Special Exam", SortOrder = 2, AllowsSeveral = true },
        ];

        public int Reads { get; private set; }

        public int Crew { get; set; } = 1;

        public MedicalClearance Clearance { get; set; } = MedicalClearance.Cleared;

        public string? RenewedType { get; private set; }

        public Task<WorkforceData> LoadAsync(int clientId, int? crewId, CancellationToken cancellationToken)
        {
            Reads++;
            return Task.FromResult(new WorkforceData(
                [.. Enumerable.Range(8, Crew).Where(id => crewId is null || id == crewId).Select(id => new WorkforceCrewRow(
                    id, $"CRW-{id:00000}", "Aquino", "Alvin", "Oiler", null, null, [new PlannedDeployment(1, new NamedReference(3, "MV Coral Horizon"), "Oiler", new DateOnly(2020, 1, 15))]))],
                Array.Empty<int>().ToLookup(i => i, _ => new WorkforceRequest(0, MedicalRequestStage.Draft, "", default)),
                Types, 95, 0));
        }

        public Task<IReadOnlyDictionary<int, WorkforceRecords>> RecordsAsync(int clientId, IReadOnlyCollection<int> crewIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, WorkforceRecords>>(crewIds.ToDictionary(id => id, id =>
            {
                CrewCertificate Held(int type, int expires) => new()
                {
                    Id = type, ClientId = 1, CrewMemberId = id, CertificateTypeId = type, Issuer = Secret, Number = "TEST-1", IssuedOn = new DateOnly(2019, 1, 15), ExpiresOn = new DateOnly(expires, 1, 15),
                };
                CrewCertificate[] held = [Held(1, 2020), Held(2, 2099)];
                Array.ForEach(held, c => c.File());
                return new WorkforceRecords(held, [new ResolvedRequirement(1, IsCritical: true, Applies: true)]);
            }));

        public Task<IReadOnlyDictionary<int, string>> OpenableAsync(IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string>());

        public Task<WorkforceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkforceFilterOptionsView([new NamedReference(3, "MV Coral Horizon")], ["Oiler"]));

        /// <summary>One in review and, when asked, one completed; without a clearance the first reads Pending or not alike.</summary>
        public Task<IReadOnlyList<PemeRequestRow>> PemesAsync(RequestScopeViewer viewer, bool completed, CancellationToken cancellationToken)
        {
            Reads++;
            PemeRequestRow Row(int id, MedicalRequestStage stage) => new(
                id, $"IMC-REQ-2026-{id:000000}", 8, "CRW-00008", "Aquino", "Alvin", "Oiler", new NamedReference(4, "Harbor Test Clinic"), new TimeOnly(9, 0),
                new PemeFacts(stage, new DateTimeOffset(2026, 1, 5, 1, 0, 0, TimeSpan.Zero), new DateOnly(2099, 1, 1), new DateOnly(2026, 1, 4), "Asia/Manila",
                    null, null, true, 3, 3, new DateTimeOffset(2026, 1, 4, 1, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 1, 5, 1, 0, 0, TimeSpan.Zero), Clearance),
                stage == MedicalRequestStage.Completed ? new DateTimeOffset(2026, 1, 6, 1, 0, 0, TimeSpan.Zero) : null,
                Clearance is MedicalClearance.Cleared or MedicalClearance.ConditionallyCleared ? new DateOnly(2099, 1, 15) : null, []);
            return Task.FromResult<IReadOnlyList<PemeRequestRow>>(
                [.. Enumerable.Range(1, Crew).Select(id => Row(id, MedicalRequestStage.ForReview)), .. completed ? [Row(900_000, MedicalRequestStage.Completed)] : Array.Empty<PemeRequestRow>()]);
        }

        public Task<IReadOnlyList<NamedReference>> ClinicsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<NamedReference>>([new NamedReference(4, "Harbor Test Clinic")]);

        public Task<CertificateRulesView> RulesAsync(int clientId, CancellationToken cancellationToken) => Task.FromResult(new CertificateRulesView(
            [
                new CertificateTypeRuleView(StandardCrewRecords.MedicalCertificateCode, "Medical Certificate", true, null, [new CertificateRequirementView(true, true, [])]),
                new CertificateTypeRuleView(StandardCrewRecords.SpecialExamCode, "Special Exam", false, new ValidityMonthsView(null, null), []),
            ],
            [], 30, 60, 0, 95));

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), new HashSet<DateOnly>()));

        public Task<RecordRenewalView?> PrefillAsync(int crewId, string? certificateTypeCode, CancellationToken cancellationToken)
        {
            RenewedType = certificateTypeCode;
            return Task.FromResult(crewId == 8
                ? new RecordRenewalView(new CrewOption(8, "CRW-00008", "Aquino", "Alvin", "Oiler", "Aquino, Alvin (Crew ID: CRW-00008)"), 3, 41)
                : null);
        }
    }
}
