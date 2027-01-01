using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The Compliance Report over HTTP (crew-medical-records.md, section 19, part A): permissions, answers, files and the access
/// log, with scripted services. The figures are in the unit tests, the reviews and shares in the database tests.
/// </summary>
public sealed class ComplianceReportEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/crew-medical-records";
    private static readonly DateOnly Day = new(2031, 6, 16);
    private static readonly string[] Reader = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewCompliance];

    private static readonly CrewTileView Tile = new(1, 50m, new CrewTrendView(1, 2, -1, -50m));

    private static readonly ComplianceReportView Figures = new(
        Day, Day.AddDays(-29), Day, Day.AddDays(-59), Day.AddDays(-30), 2, 95, Tile, Tile, Tile, Tile, Tile, new RenewalGapView(null, 0, null, 0, null),
        [new("compliant", 1, 50m), new("expiring-soon", 0, 0m), new("action-required", 0, 0m), new("non-compliant", 1, 50m)],
        [new("MEDICAL_CERTIFICATE", "Medical Certificate", 2, 1, 50m), new("DRUG_TEST", "Drug Test", 0, 0, null)],
        [new(3, "MV Peña", 1, 1, 0, 0, 0, 100m), new(null, null, 1, 0, 0, 0, 1, 0m)], new(null, null, 2, 1, 0, 0, 1, 50m),
        [new("overall-compliance", "warning", 2, 50m, -50m)], [new("resolve-non-compliant", "critical", 1)]);

    private static readonly AtRiskRowView Risk = new(8, "CRW-00008", "Aquino, Alvin", "MV Peña", "MEDICAL_CERTIFICATE", "Medical Certificate", true, Day.AddDays(-1), -1, false);

    private readonly Script script = new();

    private WebApplicationFactory<Program> Host() => factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
    {
        services.AddScoped<IComplianceReports>(_ => script);
        services.AddScoped<IReviewTasks>(_ => script);
    }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Client(WebApplicationFactory<Program> host, params string[] more) => host.CreateClient().SignedInAs(7, 1, [.. Reader, .. more]);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static TheoryData<string, string, string?> Endpoints => new()
    {
        { "GET", "/compliance", null },
        { "GET", "/compliance/filters", null },
        { "GET", "/compliance/at-risk", null },
        { "GET", "/compliance/crew/8", null },
        { "GET", "/compliance/export.csv", Permissions.CrewRecordsExportCompliance },
        { "GET", "/compliance/export.pdf", Permissions.CrewRecordsExportCompliance },
        { "GET", "/compliance/share-options", null },
        { "POST", "/compliance/share", null },
        { "GET", "/compliance/shares/4", null },
        { "GET", "/review-tasks?type=compliance", null },
        { "GET", "/review-tasks/options", Permissions.CrewRecordsScheduleReview },
        { "POST", "/review-tasks", Permissions.CrewRecordsScheduleReview },
        { "POST", "/review-tasks/4/complete", null },
        { "POST", "/review-tasks/4/cancel", null },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task EveryEndpoint_NeedsItsPermissions_AndLogsTheRefusal(string method, string path, string? needed)
    {
        await using var host = Host();
        HttpRequestMessage Request() => new(new HttpMethod(method), Base + path) { Content = method is "POST" ? JsonContent.Create(new { }) : null };
        string[] all = needed is null ? Reader : [.. Reader, needed];

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Request())).StatusCode);
        foreach (var missing in all)
        {
            string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != missing)];
            Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, others).SendAsync(Request())).StatusCode);
        }

        Assert.Equal(0, script.Calls);
        Assert.Equal(all.Length, Log(host).Entries.Count(e => e.Event == AccessEvents.AccessDenied));
        await host.CreateClient().SignedInAs(7, 1, all).SendAsync(Request());
        Assert.Equal(1, script.Calls);
    }

    [Fact]
    public async Task TheReport_ReadsItsFilters_AndNamesNobody()
    {
        await using var host = Host();
        var body = await Body(await Client(host).GetAsync($"{Base}/compliance?from=2031-05-01&to=2031-06-01&vessel=none&certificateType=DRUG_TEST&clinic=4&category=compliant"));

        Assert.Equal(new ComplianceScope(new DateOnly(2031, 5, 1), new DateOnly(2031, 6, 1), "none", "DRUG_TEST", 4, "compliant"), script.Scope);
        Assert.Equal((2, 4, 95), (body.GetProperty("totalCrew").GetInt32(), body.GetProperty("categories").GetArrayLength(), body.GetProperty("targetPercent").GetInt32()));
        Assert.Empty(Log(host).Entries);

        script.Errors = new Dictionary<string, string[]> { ["vessel"] = ["No."] };
        foreach (var path in new[] { "/compliance", "/compliance/at-risk", "/compliance/export.csv", "/compliance/export.pdf" })
        {
            var refused = await Body(await Client(host, Permissions.CrewRecordsExportCompliance).GetAsync(Base + path), HttpStatusCode.BadRequest);
            Assert.True(refused.GetProperty("errors").TryGetProperty("vessel", out _));
        }

        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WhoIsNamed_IsLogged()
    {
        await using var host = Host();
        await Body(await Client(host).GetAsync($"{Base}/compliance/at-risk?page=2&pageSize=10"));
        await Body(await Client(host).GetAsync($"{Base}/compliance/crew/8"));
        Assert.Equal(HttpStatusCode.NotFound, (await Client(host).GetAsync($"{Base}/compliance/crew/9")).StatusCode);

        Assert.Equal(
            [(AccessEvents.CrewRecordsListed, "compliance report, at risk, page 2: 1 crew"), (AccessEvents.CrewRecordViewed, "compliance report")],
            Log(host).Entries.Select(e => (e.Event, e.Detail!)));
        Assert.All(Log(host).Entries, e => Assert.Equal([8], e.SubjectIds!));
    }

    [Theory]
    [InlineData("csv", "text/csv")]
    [InlineData("pdf", "application/pdf")]
    public async Task AFile_IsLoggedBeforeItIsSent(string kind, string mediaType)
    {
        await using var host = Host();
        var client = Client(host, Permissions.CrewRecordsExportCompliance);
        var response = await client.GetAsync($"{Base}/compliance/export.{kind}");

        Assert.Equal((HttpStatusCode.OK, mediaType), (response.StatusCode, response.Content.Headers.ContentType!.MediaType));
        Assert.True(response.Headers.CacheControl!.NoStore);
        Assert.Equal($"report.{kind}", response.Content.Headers.ContentDisposition!.FileName);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ComplianceReportExported, "the detail", 8), (entry.Event, entry.Detail, Assert.Single(entry.SubjectIds!)));

        script.TooLarge = 5001;
        var problem = await Body(await client.GetAsync($"{Base}/compliance/export.{kind}"), HttpStatusCode.BadRequest);
        Assert.Equal((TrackingExport.TooLargeCode, 5001), (problem.GetProperty("code").GetString(), problem.GetProperty("count").GetInt32()));

        script.TooLarge = null;
        Log(host).FailWith = new InvalidOperationException("down");
        response = await client.GetAsync($"{Base}/compliance/export.{kind}");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("secret", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Commands_AnswerTheirOutcomes()
    {
        await using var host = Host();
        var client = Client(host, Permissions.CrewRecordsScheduleReview);
        async Task<HttpResponseMessage> Close(RecordUpdateResult result)
        {
            script.Result = result;
            return await client.PostAsJsonAsync($"{Base}/review-tasks/4/complete", new { version = 9 });
        }

        Assert.Equal(4, (await Body(await Close(new(RecordUpdateOutcome.Done, 4)))).GetProperty("id").GetInt32());
        Assert.Equal((4, 9u, true), script.Closed);
        Assert.Equal(HttpStatusCode.NotFound, (await Close(RecordUpdateResult.NotFound)).StatusCode);
        Assert.Equal("stale-version", (await Body(await Close(new(RecordUpdateOutcome.Conflict, Code: RecordUpdateCodes.StaleVersion)), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await Close(new(RecordUpdateOutcome.Refused, 4))).StatusCode);
        Assert.Equal((AccessEvents.CrewRecordRefused, "review 4: not a reviewer, nor scheduled by the user"), (Log(host).Entries[^1].Event, Log(host).Entries[^1].Detail));

        script.Result = new(RecordUpdateOutcome.Replayed, 4);
        var replay = await client.PostAsJsonAsync($"{Base}/review-tasks", new { type = "compliance", notes = "a secret note" });
        Assert.Equal(HttpStatusCode.OK, replay.StatusCode);
        Assert.Equal("true", replay.Headers.GetValues("Idempotent-Replayed").Single());

        script.Result = new(RecordUpdateOutcome.Done, 5);
        await client.PostAsJsonAsync($"{Base}/compliance/share", new { userIds = new[] { 9, 8, 9 } });
        Assert.Equal((AccessEvents.ComplianceReportShared, "compliance report 5, users 8, 9"), (Log(host).Entries[^1].Event, Log(host).Entries[^1].Detail));
        Assert.All(Log(host).Entries, e => Assert.DoesNotContain("secret", e.Detail!, StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Base}/review-tasks?type=medical-history")).StatusCode);
    }

    [Fact]
    public void ThePdf_HasTheFigures_AndNothingClinical()
    {
        var pdf = factory.Services.GetRequiredService<ICompliancePdfWriter>();
        var made = new DateTimeOffset(2031, 6, 16, 9, 30, 0, TimeSpan.FromHours(8));
        var text = PdfText.Of(pdf.Write(new ComplianceDocument("Demo Maritime", "Omar Officer", made, ["Vessel: MV Peña"], Figures, [.. Enumerable.Repeat(Risk, 60)], 75)));

        foreach (var words in new[]
        {
            "Compliance Report", "As of 16 Jun 2031", "Filtered by Vessel: MV Peña.", "16 Jun 2031, 09:30 by Omar Officer", "target 95%", "-1 (-50.0 points)", "no renewals in the period",
            "Not required", "No vessel", "CRW-00008", "Aquino, Alvin", "within 30 days (75)", "The first 60 of 75", "Overall compliance is 50%", "1 crew member who is non-compliant", "Page 1 of",
            "not a statement of legal compliance",
        })
        {
            Assert.Contains(words, text, StringComparison.Ordinal);
        }

        foreach (var words in new[] { "diagnos", "unfit", "restriction", "physician", "outcome" })
        {
            Assert.DoesNotContain(words, text, StringComparison.OrdinalIgnoreCase);
        }
    }

    private sealed class Script : IComplianceReports, IReviewTasks
    {
        public int Calls { get; private set; }

        public ComplianceScope? Scope { get; private set; }

        public IReadOnlyDictionary<string, string[]>? Errors { get; set; }

        public int? TooLarge { get; set; }

        public RecordUpdateResult Result { get; set; } = new(RecordUpdateOutcome.Invalid, Errors: new Dictionary<string, string[]> { ["userIds"] = ["No."] });

        public (int, uint?, bool) Closed { get; private set; }

        private Task<T> Answer<T>(T value)
        {
            Calls++;
            return Task.FromResult(value);
        }

        public Task<ComplianceAnswer<ComplianceReportView>> ReportAsync(ComplianceScope scope, CancellationToken cancellationToken)
        {
            Scope = scope;
            return Answer(new ComplianceAnswer<ComplianceReportView>(Errors is null ? Figures : null, Errors));
        }

        public Task<ComplianceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken) => Answer(new ComplianceFilterOptionsView([], [], []));

        public Task<ComplianceAnswer<AtRiskListView>> AtRiskAsync(ComplianceScope scope, int? page, int? pageSize, CancellationToken cancellationToken) =>
            Answer(new ComplianceAnswer<AtRiskListView>(Errors is null ? new AtRiskListView([Risk, Risk], 12, page ?? 1, pageSize ?? 10) : null, Errors));

        public Task<CrewComplianceView?> CrewAsync(int crewId, CancellationToken cancellationToken) => Answer(crewId == 8
            ? new CrewComplianceView(8, "CRW-00008", "Aquino, Alvin", "Cook", null, "fit-to-work", "not-ready", "non-compliant", 0, 1, 0m, null, null, false, [])
            : null);

        public Task<CrewRecordFileAnswer> CsvAsync(ComplianceScope scope, CancellationToken cancellationToken) => File("report.csv");

        public Task<CrewRecordFileAnswer> PdfAsync(ComplianceScope scope, CancellationToken cancellationToken) => File("report.pdf");

        private Task<CrewRecordFileAnswer> File(string name) => Answer(
            TooLarge is { } count ? new CrewRecordFileAnswer(null, TooLarge: count)
            : Errors is not null ? new CrewRecordFileAnswer(null, Errors)
            : new CrewRecordFileAnswer(new CrewRecordFile(name, Encoding.UTF8.GetBytes("secret"), [8], "the detail")));

        public Task<ReviewTaskListView?> ListAsync(string? type, CancellationToken cancellationToken) => Answer(type == "compliance" ? new ReviewTaskListView([], null) : null);

        public Task<ReviewPeopleView> ReviewersAsync(CancellationToken cancellationToken) => Answer(new ReviewPeopleView([new NamedReference(7, "Omar Officer")]));

        public Task<RecordUpdateResult> ScheduleAsync(ReviewTaskInput input, string? idempotencyKey, CancellationToken cancellationToken) => Answer(Result);

        public Task<RecordUpdateResult> CloseAsync(int id, uint? version, bool done, CancellationToken cancellationToken)
        {
            Closed = (id, version, done);
            return Answer(Result);
        }

        public Task<ReviewPeopleView> RecipientsAsync(CancellationToken cancellationToken) => Answer(new ReviewPeopleView([]));

        public Task<RecordUpdateResult> ShareAsync(ComplianceShareInput input, CancellationToken cancellationToken) => Answer(Result);

        public Task<ComplianceShareView?> SharedAsync(int id, CancellationToken cancellationToken) => Answer<ComplianceShareView?>(null);
    }
}
