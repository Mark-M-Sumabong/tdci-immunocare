using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Record updates over HTTP (crew-medical-records.md, module B1): permissions, forms, answers and the access log, with a
/// scripted service. The commands themselves are tested in the database tests.
/// </summary>
public sealed class CrewRecordUpdateEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/crew-medical-records";
    private const string Secret = "Clinical secret";
    private static readonly string[] Author = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsRequestUpdate];

    private readonly Script script = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddScoped<IRecordChanges>(_ => script)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Client(WebApplicationFactory<Program> host, params string[] permissions) =>
        host.CreateClient().SignedInAs(7, 1, permissions.Length == 0 ? Author : permissions);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static readonly RecordChangeView View = new(
        12, 3, "draft", null, "update", new DraftCrewView(8, "CRW-00815", "Aquino, Alvin", "Oiler", null), new RecordChangeSubjectView("certificate", 5, "Medical Certificate", null),
        "other", "Other", null, "normal", null, false, [new RecordChangeFieldView("issuer", Secret, Secret, false, true)], null, [], [], null, false, false, "Ana Author",
        null, null, null, null, null, null, null, null, null, true, false);

    private static RecordChangeResult Done => new(RecordDraftOutcome.Done, View, CrewMemberId: 8);

    /// <summary>What each needs beside <c>view</c>.</summary>
    public static TheoryData<string, string, string[]> Endpoints
    {
        get
        {
            string[] prepare = [Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsRequestUpdate];
            string[] read = [Permissions.CrewRecordsViewClinical];
            return new TheoryData<string, string, string[]>
            {
                { "GET", "/8/record-updates/options", prepare },
                { "POST", "/8/record-updates", prepare },
                { "GET", "/record-updates/approvals", read },
                { "GET", "/record-updates/12", read },
                { "PATCH", "/record-updates/12", prepare },
                { "DELETE", "/record-updates/12", prepare },
                { "POST", "/record-updates/12/documents", prepare },
                { "DELETE", "/record-updates/12/documents/1", prepare },
                { "GET", "/record-updates/12/documents/1/content", read },
                { "POST", "/record-updates/12/validate", prepare },
                { "POST", "/record-updates/12/submit", prepare },
                { "POST", "/record-updates/12/withdraw", read },
                { "POST", "/record-updates/12/approve", read },
                { "POST", "/record-updates/12/reject", read },
                { "PUT", "/8/next-review", [Permissions.CrewRecordsEdit] },
            };
        }
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task EveryEndpoint_NeedsItsPermissions_AndLogsTheRefusal(string method, string path, string[] needed)
    {
        await using var host = Host();
        HttpRequestMessage Request() => new(new HttpMethod(method), Base + path) { Content = method is "POST" or "PATCH" or "PUT" ? JsonContent.Create(new { }) : null };
        string[] all = [Permissions.CrewRecordsView, .. needed];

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

    [Fact]
    public async Task OpeningAnUpdate_IsLogged_WithoutItsValues()
    {
        await using var host = Host();
        script.Next = Done;

        await Body(await Client(host).PostAsJsonAsync($"{Base}/8/record-updates", new { type = "update", certificateId = 5, reasonCode = "other" }));
        Assert.Equal(new RecordChangeStartInput("update", 5, null, "other"), script.Input);
        var opened = await Body(await Client(host).GetAsync($"{Base}/record-updates/12"));

        Assert.Equal(Secret, opened.GetProperty("fields")[0].GetProperty("current").GetString());
        Assert.Equal(2, Log(host).Entries.Count);
        Assert.All(Log(host).Entries, e => Assert.Equal(("record-update.viewed", "record update 12", 8), (e.Event, e.Detail, Assert.Single(e.SubjectIds!))));
    }

    [Fact]
    public async Task ADocument_IsLoggedBeforeItIsSent_AndNeverCached()
    {
        await using var host = Host();
        script.Next = new RecordChangeResult(
            RecordDraftOutcome.Done, File: new RecordFileContent($"{Secret}.pdf", "application/pdf", _ => Task.FromResult<Stream?>(new MemoryStream([1, 2, 3]))), CrewMemberId: 8);

        var response = await Client(host).GetAsync($"{Base}/record-updates/12/documents/4/content?disposition=attachment");

        Assert.Equal([1, 2, 3], await response.Content.ReadAsByteArrayAsync());
        Assert.Equal(("application/pdf", "attachment", "nosniff"),
            (response.Content.Headers.ContentType!.MediaType, response.Content.Headers.ContentDisposition!.DispositionType, Assert.Single(response.Headers.GetValues("X-Content-Type-Options"))));
        Assert.True(response.Headers.CacheControl!.NoStore);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.CrewRecordFileDownloaded, "record update 12, file 4"), (entry.Event, entry.Detail));
        await Body(await Client(host).GetAsync($"{Base}/record-updates/12/documents/4/content?disposition=print"), HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task ADocument_IsReadFromItsForm_AndATooLargeOneIsRefused()
    {
        await using var host = Host();
        script.Next = Done;
        using var form = new MultipartFormDataContent { { new ByteArrayContent([1, 2]), "file", "report.pdf" }, { new StringContent("5"), "documentTypeId" } };
        await Body(await Client(host).PostAsync($"{Base}/record-updates/12/documents", form));
        Assert.Equal(("report.pdf", "5"), (((RecordChangeDocumentInput)script.Input!).FileName, ((RecordChangeDocumentInput)script.Input!).DocumentTypeId));

        var calls = script.Calls;
        using var large = new MultipartFormDataContent { { new ByteArrayContent(new byte[AttachmentRules.UploadRequestLimitBytes + 1]), "file", "large.pdf" } };
        var refused = await Body(await Client(host).PostAsync($"{Base}/record-updates/12/documents", large), HttpStatusCode.RequestEntityTooLarge);
        Assert.Equal((AttachmentErrorCodes.FileTooLarge, calls), (refused.GetProperty("code").GetString(), script.Calls));
    }

    [Theory]
    [InlineData("submit")]
    [InlineData("approve")]
    [InlineData("reject")]
    public async Task ACommand_PassesItsKey_AndSaysWhenItIsARepeat(string command)
    {
        await using var host = Host();
        HttpRequestMessage Request()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/record-updates/12/{command}") { Content = JsonContent.Create(new { version = 3, confirmed = true }) };
            request.Headers.Add("Idempotency-Key", "the-key");
            return request;
        }

        script.Next = Done with { Submitted = new RecordChangeSubmittedView(12, "MRU-2026-000001", "applied") };
        var first = await Client(host).SendAsync(Request());
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("the-key", script.Key);
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));

        script.Next = script.Next with { Outcome = RecordDraftOutcome.Replayed };
        Assert.Equal("true", Assert.Single((await Client(host).SendAsync(Request())).Headers.GetValues("Idempotent-Replayed")));
    }

    [Fact]
    public async Task EveryOtherOutcome_HasItsAnswer()
    {
        await using var host = Host();
        async Task<JsonElement> Approve(RecordChangeResult next, HttpStatusCode status)
        {
            script.Next = next;
            return await Body(await Client(host).PostAsJsonAsync($"{Base}/record-updates/12/approve", new { }), status);
        }

        var check = new RecordCheckView("change", "fail", "change.none", new Dictionary<string, string>());
        var failed = await Approve(
            new RecordChangeResult(RecordDraftOutcome.Conflict, Code: RecordChangeCodes.ValidationFailed, Validation: new RecordValidationView("fail", [check], 50, null, null)), HttpStatusCode.Conflict);
        Assert.Equal("change.none", failed.GetProperty("validation").GetProperty("checks")[0].GetProperty("messageKey").GetString());
        foreach (var code in new[]
        {
            RecordChangeCodes.StaleVersion, RecordChangeCodes.StaleRecord, RecordChangeCodes.UpdatePending, RecordChangeCodes.Submitted, RecordChangeCodes.Closed,
            RecordChangeCodes.KeyReused, ApprovalEngine.NoPolicy,
        })
        {
            Assert.Equal(code, (await Approve(new RecordChangeResult(RecordDraftOutcome.Conflict, Code: code), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        }

        var invalid = await Approve(
            new RecordChangeResult(RecordDraftOutcome.Invalid, Errors: new Dictionary<string, string[]> { ["version"] = ["Send it."] }), HttpStatusCode.BadRequest);
        Assert.Equal("Send it.", invalid.GetProperty("errors").GetProperty("version")[0].GetString());
        Assert.Empty(Log(host).Entries);

        // One the user may not read looks like none; refused decisions say why. All of them are logged.
        var missing = await Approve(RecordChangeResult.NotFound, HttpStatusCode.NotFound);
        var hidden = await Approve(new RecordChangeResult(RecordDraftOutcome.NotAuthor, CrewMemberId: 8), HttpStatusCode.NotFound);
        Assert.Equal(missing.GetProperty("detail").GetString(), hidden.GetProperty("detail").GetString());
        foreach (var code in new[] { "own-request", "not-approver" })
        {
            var refused = await Approve(new RecordChangeResult(RecordDraftOutcome.Refused, Code: code, CrewMemberId: 8), HttpStatusCode.Forbidden);
            Assert.Equal(code, refused.GetProperty("code").GetString());
        }

        await Approve(new RecordChangeResult(RecordDraftOutcome.Refused, MissingPermission: "crew-records.view"), HttpStatusCode.Forbidden);
        const string route = "POST api/crew-medical-records/record-updates/{id:int}/approve: ";
        Assert.Equal(
            [$"{route}may not read this update", $"{route}own-request", $"{route}not-approver", $"{route}needs crew-records.view"], Log(host).Entries.Select(e => e.Detail));
        Assert.All(Log(host).Entries, e => Assert.Equal(AccessEvents.CrewRecordRefused, e.Event));

        script.Next = new RecordChangeResult(RecordDraftOutcome.Done);
        Assert.Equal(HttpStatusCode.NoContent, (await Client(host).DeleteAsync($"{Base}/record-updates/12")).StatusCode);
    }

    [Fact]
    public async Task TheApprovals_LogWhoIsListed_AndTheNextReviewIsTheEditors()
    {
        await using var host = Host();
        var list = await Body(await Client(host).GetAsync($"{Base}/record-updates/approvals"));
        Assert.Equal(("MRU-2026-000001", false), (list.GetProperty("items")[0].GetProperty("number").GetString(), script.Decided));
        await Body(await Client(host).GetAsync($"{Base}/record-updates/approvals?view=decided"));
        Assert.True(script.Decided);
        await Body(await Client(host).GetAsync($"{Base}/record-updates/approvals?view=all"), HttpStatusCode.BadRequest);
        Assert.Equal(["record updates to approve, pending: 1", "record updates to approve, decided: 1"], Log(host).Entries.Select(e => e.Detail));
        Assert.All(Log(host).Entries, e => Assert.Equal([8], e.SubjectIds!));

        script.Next = new RecordChangeResult(RecordDraftOutcome.Done, Review: new NextReviewView(new DateOnly(2027, 1, 5), false, 4));
        var review = await Body(await Client(host, Permissions.CrewRecordsView, Permissions.CrewRecordsEdit).PutAsJsonAsync($"{Base}/8/next-review", new { date = "2027-01-05", version = 3 }));
        Assert.Equal(new NextReviewInput(new DateOnly(2027, 1, 5), 3), script.Input);
        Assert.Equal(("2027-01-05", 4), (review.GetProperty("date").GetString(), review.GetProperty("version").GetInt32()));
    }

    /// <summary>Answers what the test says, and keeps what it was given.</summary>
    private sealed class Script : IRecordChanges
    {
        public RecordChangeResult Next { get; set; } = RecordChangeResult.NotFound;

        public int Calls { get; private set; }

        public object? Input { get; private set; }

        public string? Key { get; private set; }

        public bool? Decided { get; private set; }

        private Task<RecordChangeResult> Answer(object? input = null, string? key = null)
        {
            (Calls, Input, Key) = (Calls + 1, input, key);
            return Task.FromResult(Next);
        }

        public Task<RecordChangeResult> OptionsAsync(int crewId, CancellationToken cancellationToken) => Answer();

        public Task<RecordChangeResult> StartAsync(int crewId, RecordChangeStartInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<RecordChangeResult> GetAsync(int id, CancellationToken cancellationToken) => Answer();

        public Task<RecordChangeResult> SaveStepAsync(int id, RecordChangeStepInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<RecordChangeResult> DiscardAsync(int id, CancellationToken cancellationToken) => Answer();

        public Task<RecordChangeResult> AddDocumentAsync(int id, RecordChangeDocumentInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<RecordChangeResult> RemoveDocumentAsync(int id, int documentId, CancellationToken cancellationToken) => Answer();

        public Task<RecordChangeResult> DocumentAsync(int id, int documentId, CancellationToken cancellationToken) => Answer();

        public Task<RecordChangeResult> ValidateAsync(int id, CancellationToken cancellationToken) => Answer();

        public Task<RecordChangeResult> SubmitAsync(int id, RecordChangeSubmitInput input, string? idempotencyKey, CancellationToken cancellationToken) => Answer(input, idempotencyKey);

        public Task<RecordChangeResult> WithdrawAsync(int id, RecordChangeVersionInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<RecordChangeResult> ApproveAsync(int id, RecordChangeDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken) => Answer(input, idempotencyKey);

        public Task<RecordChangeResult> RejectAsync(int id, RecordChangeDecisionInput input, string? idempotencyKey, CancellationToken cancellationToken) => Answer(input, idempotencyKey);

        public Task<RecordChangeApprovalsView?> ApprovalsAsync(bool decided, CancellationToken cancellationToken)
        {
            (Calls, Decided) = (Calls + 1, decided);
            var item = new RecordChangeApprovalItem(
                12, "MRU-2026-000001", 8, "CRW-00815", "Aquino, Alvin", "update", "Medical Certificate", "Other", "normal", null, "Ana Author", DateTimeOffset.UnixEpoch,
                "pending-approval", null, false, null);
            return Task.FromResult<RecordChangeApprovalsView?>(new RecordChangeApprovalsView(1, [item], []));
        }

        public Task<RecordChangeResult> SetNextReviewAsync(int crewId, NextReviewInput input, CancellationToken cancellationToken) => Answer(input);
    }
}
