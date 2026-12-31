using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Medical summaries over HTTP (crew-medical-records.md, module C1): permissions, answers and the access log, with a scripted
/// service. The commands themselves are tested in the database tests.
/// </summary>
public sealed class MedicalSummaryEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/crew-medical-records";
    private static readonly string[] Everything = [Permissions.CrewRecordsView, Permissions.CrewRecordsGenerateSummary, Permissions.CrewRecordsShareSummary];

    private readonly Script script = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddScoped<IMedicalSummaries>(_ => script)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Client(WebApplicationFactory<Program> host, params string[] permissions) =>
        host.CreateClient().SignedInAs(7, 1, permissions.Length == 0 ? Everything : permissions);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static readonly DateOnly Day = new(2026, 12, 29);

    private static readonly SummaryContent Content = new(1, Day, "certificates", Day, Day, ["certificates"], [], new SummaryCrew(8, "CRW-00815", "Aquino, Alvin"));

    private static readonly MedicalSummaryResult Generated = new(RecordDraftOutcome.Done, 8, Clinical: true, Generated: new SummaryGeneratedView(12, "MSU-2026-000001"));

    /// <summary>What each needs beside <c>view</c>.</summary>
    public static TheoryData<string, string, string?> Endpoints => new()
    {
        { "POST", "/8/summaries/preview", Permissions.CrewRecordsGenerateSummary },
        { "POST", "/8/summaries", Permissions.CrewRecordsGenerateSummary },
        { "GET", "/summaries/12", null },
        { "GET", "/summaries/12.pdf", null },
        { "GET", "/summaries/12/share-options", Permissions.CrewRecordsShareSummary },
        { "POST", "/summaries/12/share", Permissions.CrewRecordsShareSummary },
        { "GET", "/me/summary-templates", Permissions.CrewRecordsGenerateSummary },
        { "POST", "/me/summary-templates", Permissions.CrewRecordsGenerateSummary },
        { "DELETE", "/me/summary-templates/3", Permissions.CrewRecordsGenerateSummary },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task EveryEndpoint_NeedsItsPermissions_AndLogsTheRefusal(string method, string path, string? needed)
    {
        await using var host = Host();
        HttpRequestMessage Request() => new(new HttpMethod(method), Base + path) { Content = method is "POST" ? JsonContent.Create(new { }) : null };
        string[] all = needed is null ? [Permissions.CrewRecordsView] : [Permissions.CrewRecordsView, needed];

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Request())).StatusCode);
        foreach (var missing in all)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Client(host, [.. Permissions.All.Select(p => p.Code).Where(p => p != missing)]).SendAsync(Request())).StatusCode);
        }

        Assert.Equal(0, script.Calls);
        Assert.Equal(all.Length, Log(host).Entries.Count);
        Assert.All(Log(host).Entries, e => Assert.Equal(AccessEvents.AccessDenied, e.Event));

        await Client(host, all).SendAsync(Request());
        Assert.Equal(1, script.Calls);
    }

    /// <summary>Both permissions are the Administrator's only, until their grant is approved.</summary>
    [Fact]
    public void NoRole_HasTheNewPermissionsYet() =>
        Assert.All(
            new[] { Permissions.CrewRecordsGenerateSummary, Permissions.CrewRecordsShareSummary },
            code => Assert.Equal([SystemRoles.Administrator], SystemRoles.All.Where(r => r.Permissions.Contains(code)).Select(r => r.Name.ToUpperInvariant())));

    [Fact]
    public async Task Generating_PassesTheKey_IsLoggedOnce_AndSaysWhenItIsARepeat()
    {
        await using var host = Host();
        async Task<HttpResponseMessage> Send()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/8/summaries")
            {
                Content = JsonContent.Create(new { type = "certificates", from = "2026-01-01", to = "2026-12-29", sections = new[] { "certificates" }, notes = "A private note" }),
            };
            request.Headers.Add("Idempotency-Key", "the-key");
            return await Client(host).SendAsync(request);
        }

        script.Next = Generated;
        var first = await Body(await Send());
        Assert.Equal((12, "MSU-2026-000001"), (first.GetProperty("id").GetInt32(), first.GetProperty("number").GetString()));
        var input = Assert.IsType<SummaryInput>(script.Input);
        Assert.Equal(("certificates", new DateOnly(2026, 1, 1), Day, "A private note", "the-key"), (input.Type, input.From!.Value, input.To!.Value, input.Notes, script.Key));

        script.Next = Generated with { Outcome = RecordDraftOutcome.Replayed };
        Assert.Equal("true", Assert.Single((await Send()).Headers.GetValues("Idempotent-Replayed")));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(("medical-summary.generated", "medical summary 12, clinical", 8), (entry.Event, entry.Detail, Assert.Single(entry.SubjectIds!)));
    }

    [Fact]
    public async Task PreviewsAndViews_AreLogged_WithTheLevelTheyShowed()
    {
        await using var host = Host();
        script.Next = new MedicalSummaryResult(RecordDraftOutcome.Done, 8, Preview: new SummaryPreviewView(null!, false, 2, null, Content, [], []));
        var preview = await Body(await Client(host).PostAsync($"{Base}/8/summaries/preview", null));
        Assert.False(preview.TryGetProperty("latestExam", out _));
        Assert.False(preview.GetProperty("content").TryGetProperty("medical", out _));
        Assert.Equal(new SummaryInput(null, null, null, null), script.Input);

        script.Next = new MedicalSummaryResult(
            RecordDraftOutcome.Done, 8, View: new MedicalSummaryView(12, "MSU-2026-000001", "CODE", DateTimeOffset.UnixEpoch, "Ana", false, null, Content, false, false, null));
        var view = await Body(await Client(host, Permissions.CrewRecordsView).GetAsync($"{Base}/summaries/12"));
        Assert.All(new[] { "notes", "sharedWith" }, field => Assert.False(view.TryGetProperty(field, out _)));

        Assert.Equal(
            ["medical-summary.previewed: preview, status level", "medical-summary.viewed: medical summary 12, status level"],
            Log(host).Entries.Select(e => $"{e.Event}: {e.Detail}"));
    }

    [Fact]
    public async Task ThePdf_IsLoggedBeforeItIsSent_AndNeverCached()
    {
        await using var host = Host();
        script.Next = new MedicalSummaryResult(RecordDraftOutcome.Done, 8, Clinical: true, File: new SummaryFile("MSU-2026-000001.pdf", [1, 2, 3], true));

        var response = await Client(host).GetAsync($"{Base}/summaries/12.pdf");

        Assert.Equal([1, 2, 3], await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(("application/pdf", "attachment", "nosniff"),
            (response.Content.Headers.ContentType!.MediaType, response.Content.Headers.ContentDisposition!.DispositionType, Assert.Single(response.Headers.GetValues("X-Content-Type-Options"))));
        Assert.Contains("MSU-2026-000001.pdf", response.Content.Headers.ContentDisposition.ToString(), StringComparison.Ordinal);
        Assert.True(response.Headers.CacheControl!.NoStore);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.MedicalSummaryDownloaded, "medical summary 12, clinical"), (entry.Event, entry.Detail));
    }

    [Fact]
    public async Task Sharing_IsLogged_WithWhoAndHowManyWereNew()
    {
        await using var host = Host();
        script.Next = new MedicalSummaryResult(RecordDraftOutcome.Done, 8, Shared: new SummarySharedView(1));

        Assert.Equal(1, (await Body(await Client(host).PostAsJsonAsync($"{Base}/summaries/12/share", new { userIds = new[] { 9, 4, 9 } }))).GetProperty("shared").GetInt32());

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(("medical-summary.shared", "medical summary 12, users 4, 9: 1 new"), (entry.Event, entry.Detail));
    }

    [Fact]
    public async Task EveryOtherOutcome_HasItsAnswer()
    {
        await using var host = Host();
        async Task<JsonElement> Open(MedicalSummaryResult next, HttpStatusCode status)
        {
            script.Next = next;
            return await Body(await Client(host).GetAsync($"{Base}/summaries/12.pdf"), status);
        }

        foreach (var code in new[] { SummaryConflicts.KeyReused, SummaryConflicts.TooManyTemplates, SummaryConflicts.FileUnavailable })
        {
            Assert.Equal(code, (await Open(new MedicalSummaryResult(RecordDraftOutcome.Conflict, 8, code), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        }

        var invalid = await Open(
            new MedicalSummaryResult(RecordDraftOutcome.Invalid, 8, Errors: new Dictionary<string, string[]> { ["type"] = ["Choose one."] }), HttpStatusCode.BadRequest);
        Assert.Equal("Choose one.", invalid.GetProperty("errors").GetProperty("type")[0].GetString());
        await Open(MedicalSummaryResult.NotFound, HttpStatusCode.NotFound);
        Assert.Empty(Log(host).Entries);

        await Open(new MedicalSummaryResult(RecordDraftOutcome.Refused, 8, MissingPermission: "crew-records.generate-summary"), HttpStatusCode.Forbidden);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(
            (AccessEvents.CrewRecordRefused, "GET api/crew-medical-records/summaries/{id:int}.pdf: needs crew-records.generate-summary"), (entry.Event, entry.Detail));

        script.Next = new MedicalSummaryResult(RecordDraftOutcome.Done);
        Assert.Equal(HttpStatusCode.NoContent, (await Client(host).DeleteAsync($"{Base}/me/summary-templates/3")).StatusCode);
    }

    /// <summary>Answers what the test says, and keeps what it was given.</summary>
    private sealed class Script : IMedicalSummaries
    {
        public MedicalSummaryResult Next { get; set; } = MedicalSummaryResult.NotFound;

        public int Calls { get; private set; }

        public object? Input { get; private set; }

        public string? Key { get; private set; }

        private Task<MedicalSummaryResult> Answer(object? input = null, string? key = null)
        {
            (Calls, Input, Key) = (Calls + 1, input, key);
            return Task.FromResult(Next);
        }

        public Task<MedicalSummaryResult> PreviewAsync(int crewId, SummaryInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<MedicalSummaryResult> GenerateAsync(int crewId, SummaryInput input, string? idempotencyKey, CancellationToken cancellationToken) => Answer(input, idempotencyKey);

        public Task<MedicalSummaryResult> GetAsync(int id, CancellationToken cancellationToken) => Answer();

        public Task<MedicalSummaryResult> FileAsync(int id, CancellationToken cancellationToken) => Answer();

        public Task<MedicalSummaryResult> ShareOptionsAsync(int id, CancellationToken cancellationToken) => Answer();

        public Task<MedicalSummaryResult> ShareAsync(int id, SummaryShareInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<MedicalSummaryResult> TemplatesAsync(CancellationToken cancellationToken) => Answer();

        public Task<MedicalSummaryResult> SaveTemplateAsync(SummaryTemplateInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<MedicalSummaryResult> DeleteTemplateAsync(int id, CancellationToken cancellationToken) => Answer();
    }
}
