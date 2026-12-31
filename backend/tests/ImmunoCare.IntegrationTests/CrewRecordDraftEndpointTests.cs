using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The medical record wizard over HTTP (crew-medical-records.md, module C1): permissions, forms, answers and the access log,
/// with a scripted service. The commands themselves are tested in the database tests.
/// </summary>
public sealed class CrewRecordDraftEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/crew-medical-records";
    private const string Secret = "Clinical secret";
    private static readonly string[] Editor = [Permissions.CrewRecordsView, Permissions.CrewRecordsEdit, Permissions.CrewRecordsViewClinical];

    private readonly Script script = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddScoped<IRecordDrafts>(_ => script)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Author(WebApplicationFactory<Program> host) => host.CreateClient().SignedInAs(7, 1, Editor);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static readonly RecordDraftView View = new(
        12, 3, "create", new DraftCrewView(8, "CRW-00815", "Aquino, Alvin", "Oiler", null), null, RecordPurpose.Peme, null, ["Certificates"], null,
        new DateOnly(2026, 12, 1), null, null, "Clinic", null, null, FitnessOutcome.FitToWork, null, Secret, null, [], [], [], false, null, DateTimeOffset.UnixEpoch);

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", "/wizard-options" },
        { "GET", "/crew-search?q=a" },
        { "GET", "/linkable-requests?crewId=8" },
        { "POST", "/drafts" },
        { "GET", "/drafts/12" },
        { "PATCH", "/drafts/12" },
        { "DELETE", "/drafts/12" },
        { "POST", "/drafts/12/certificates" },
        { "PATCH", "/drafts/12/certificates/1" },
        { "DELETE", "/drafts/12/certificates/1" },
        { "POST", "/drafts/12/attachments" },
        { "DELETE", "/drafts/12/attachments/1" },
        { "POST", "/drafts/12/validate" },
        { "POST", "/drafts/12/create" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task EveryEndpoint_NeedsAllThreePermissions_AndLogsTheRefusal(string method, string path)
    {
        await using var host = Host();
        HttpRequestMessage Request() => new(new HttpMethod(method), Base + path) { Content = method is "POST" or "PATCH" ? JsonContent.Create(new { }) : null };

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Request())).StatusCode);
        foreach (var missing in Editor)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await host.CreateClient().SignedInAs(7, 1, [.. Editor.Except([missing])]).SendAsync(Request())).StatusCode);
        }

        Assert.Equal(0, script.Calls);
        Assert.Equal(3, Log(host).Entries.Count);
        Assert.All(Log(host).Entries, e => Assert.Equal(AccessEvents.AccessDenied, e.Event));
    }

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task UploadCertificate_OpensTheDrafts_ButNeedsClinicalAccess(string method, string path)
    {
        await using var host = Host();
        script.Next = new RecordDraftResult(RecordDraftOutcome.Done, View, CrewMemberId: 8);
        async Task<HttpStatusCode> Send(params string[] permissions) => (await host.CreateClient().SignedInAs(7, 1, permissions).SendAsync(
            new HttpRequestMessage(new HttpMethod(method), Base + path) { Content = method is "POST" or "PATCH" ? JsonContent.Create(new { }) : null })).StatusCode;

        // At the status level nobody uploads, and a request's outcome is for editors only.
        Assert.Equal(HttpStatusCode.Forbidden, await Send(Permissions.CrewRecordsView, Permissions.CrewRecordsUploadCertificate));
        var allowed = await Send(Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsUploadCertificate);
        Assert.Equal(path.StartsWith("/linkable-requests", StringComparison.Ordinal), allowed == HttpStatusCode.Forbidden);

        await Send(Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical);
        Assert.Contains("crew-records.edit", Log(host).Entries[^1].Detail);
        if (path == "/drafts")
        {
            Assert.Equal("POST api/crew-medical-records/drafts: needs crew-records.edit or crew-records.upload-certificate", Log(host).Entries[^1].Detail);
        }
    }

    [Fact]
    public async Task OpeningADraft_IsLogged_WithoutItsContent()
    {
        await using var host = Host();
        script.Next = new RecordDraftResult(RecordDraftOutcome.Done, View, CrewMemberId: 8);

        var started = await Body(await Author(host).PostAsJsonAsync($"{Base}/drafts", new { mode = "create", crewId = 8 }));
        Assert.Equal(new RecordDraftStartInput("create", 8, null), script.Input);
        await Body(await Author(host).GetAsync($"{Base}/drafts/12"));

        Assert.Equal(("Peme", "FitToWork", Secret), (started.GetProperty("purpose").GetString(), started.GetProperty("outcome").GetString(), started.GetProperty("notes").GetString()));
        Assert.Equal(2, Log(host).Entries.Count);
        Assert.All(Log(host).Entries, e => Assert.Equal((AccessEvents.CrewRecordClinicalViewed, "draft 12: create", 8), (e.Event, e.Detail, Assert.Single(e.SubjectIds!))));
    }

    [Fact]
    public async Task AStep_ReachesTheService_WithCompleteAsTheDefault()
    {
        await using var host = Host();
        script.Next = new RecordDraftResult(RecordDraftOutcome.Done, View, CrewMemberId: 8);

        await Body(await Author(host).PatchAsJsonAsync($"{Base}/drafts/12", new { step = "details", version = 3, values = new { examDate = "2026-12-01", notes = "x" } }));
        var step = Assert.IsType<RecordDraftStepInput>(script.Input);
        Assert.Equal(("details", 3u, true, new DateOnly(2026, 12, 1), "x"), (step.Step, step.Version!.Value, step.Complete, step.Values!.ExamDate!.Value, step.Values.Notes));

        await Body(await Author(host).PatchAsJsonAsync($"{Base}/drafts/12", new { step = "details", version = 3, complete = false }));
        Assert.False(Assert.IsType<RecordDraftStepInput>(script.Input).Complete);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task Forms_AreReadField_ByField_AndATooLargeBodyIsRefused()
    {
        await using var host = Host();
        script.Next = new RecordDraftResult(RecordDraftOutcome.Done, View, CrewMemberId: 8);
        using var form = new MultipartFormDataContent
        {
            { new ByteArrayContent([1, 2, 3]), "file", "certificate.pdf" },
            { new StringContent("VACCINATION"), "typeCode" },
            { new StringContent("Clinic"), "issuer" },
            { new StringContent("2026-12-01"), "issuedOn" },
            { new StringContent("44"), "replacesCertificateId" },
            { new StringContent("9"), "version" },
        };
        await Body(await Author(host).PatchAsync($"{Base}/drafts/12/certificates/1", form));
        var sent = Assert.IsType<RecordCertificateInput>(script.Input);
        Assert.Equal((3, "certificate.pdf", "VACCINATION", "Clinic", null, "2026-12-01", "44", "9"),
            (script.FileLength, sent.FileName, sent.TypeCode, sent.Issuer, sent.Number, sent.IssuedOn, sent.ReplacesCertificateId, sent.Version));

        using var attachment = new MultipartFormDataContent
        {
            { new ByteArrayContent([1]), "file", "report.pdf" }, { new StringContent("5"), "documentTypeId" }, { new StringContent("Diagnostics"), "coverage" },
        };
        await Body(await Author(host).PostAsync($"{Base}/drafts/12/attachments", attachment));
        Assert.Equal(("5", "Diagnostics"), (((RecordAttachmentInput)script.Input!).DocumentTypeId, ((RecordAttachmentInput)script.Input!).Coverage));

        var calls = script.Calls;
        using var large = new MultipartFormDataContent { { new ByteArrayContent(new byte[AttachmentRules.UploadRequestLimitBytes + 1]), "file", "large.pdf" } };
        var refused = await Body(await Author(host).PostAsync($"{Base}/drafts/12/attachments", large), HttpStatusCode.RequestEntityTooLarge);
        Assert.Equal((AttachmentErrorCodes.FileTooLarge, calls), (refused.GetProperty("code").GetString(), script.Calls));
    }

    [Fact]
    public async Task Creating_PassesTheKey_AndSaysWhenItIsARepeat()
    {
        await using var host = Host();
        var created = new RecordCreatedView(12, "CMR-2026-000001", 8, DateTimeOffset.UnixEpoch);
        HttpRequestMessage Request()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{Base}/drafts/12/create") { Content = JsonContent.Create(new { version = 3, confirmed = true, fulfilUpdateRequestId = 4 }) };
            request.Headers.Add("Idempotency-Key", "the-key");
            return request;
        }

        script.Next = new RecordDraftResult(RecordDraftOutcome.Done, Created: created, CrewMemberId: 8);
        var first = await Author(host).SendAsync(Request());
        Assert.Equal(("the-key", new RecordCreateInput(3, true, null, 4)), (script.Key, (RecordCreateInput)script.Input!));
        Assert.Equal("CMR-2026-000001", (await Body(first)).GetProperty("recordNumber").GetString());
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));

        script.Next = script.Next with { Outcome = RecordDraftOutcome.Replayed };
        Assert.Equal("true", Assert.Single((await Author(host).SendAsync(Request())).Headers.GetValues("Idempotent-Replayed")));
    }

    [Fact]
    public async Task EveryOtherOutcome_HasItsAnswer()
    {
        await using var host = Host();
        var client = Author(host);
        async Task<JsonElement> Create(RecordDraftResult next, HttpStatusCode status)
        {
            script.Next = next;
            return await Body(await client.PostAsJsonAsync($"{Base}/drafts/12/create", new { }), status);
        }

        var invalid = await Create(RecordDraftResult.Invalid("confirmed", "Confirm it.", 8), HttpStatusCode.BadRequest);
        Assert.Equal("Confirm it.", invalid.GetProperty("errors").GetProperty("confirmed")[0].GetString());

        var exists = await Create(RecordDraftResult.Conflict("record-exists", 8) with { Existing = new ExistingRecord(5, "CMR-2026-000009") }, HttpStatusCode.Conflict);
        Assert.Equal(("record-exists", 5, "CMR-2026-000009"),
            (exists.GetProperty("code").GetString(), exists.GetProperty("entryId").GetInt32(), exists.GetProperty("recordNumber").GetString()));

        var check = new RecordCheckView("dates", "fail", "dates.issued-in-future", new Dictionary<string, string>());
        var failed = await Create(
            RecordDraftResult.Conflict("validation-failed", 8) with { Validation = new RecordValidationView("fail", [check], 50, null, null) }, HttpStatusCode.Conflict);
        Assert.Equal("dates.issued-in-future", failed.GetProperty("validation").GetProperty("checks")[0].GetProperty("messageKey").GetString());
        foreach (var code in new[] { "stale-version", "stale-record", "update-request-closed", "idempotency-key-reused" })
        {
            Assert.Equal(code, (await Create(RecordDraftResult.Conflict(code, 8), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        }

        Assert.Empty(Log(host).Entries);

        // Someone else's draft looks like none, and only that one is logged.
        var missing = await Create(RecordDraftResult.NotFound, HttpStatusCode.NotFound);
        var hidden = await Create(new RecordDraftResult(RecordDraftOutcome.NotAuthor, CrewMemberId: 8), HttpStatusCode.NotFound);
        Assert.Equal(missing.GetProperty("detail").GetString(), hidden.GetProperty("detail").GetString());
        await Create(new RecordDraftResult(RecordDraftOutcome.Refused, MissingPermission: "crew-records.edit"), HttpStatusCode.Forbidden);
        Assert.Equal(
            [
                (AccessEvents.CrewRecordRefused, "POST api/crew-medical-records/drafts/{draftId:int}/create: not the draft's author"),
                (AccessEvents.CrewRecordRefused, "POST api/crew-medical-records/drafts/{draftId:int}/create: needs crew-records.edit"),
            ],
            Log(host).Entries.Select(e => (e.Event, e.Detail!)));

        script.Next = new RecordDraftResult(RecordDraftOutcome.Done, CrewMemberId: 8);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Base}/drafts/12")).StatusCode);
    }

    [Fact]
    public async Task TheLookups_LogTheCrew_NeverTheSearch()
    {
        await using var host = Host();
        var client = Author(host);
        Assert.True((await Body(await client.GetAsync($"{Base}/crew-search?q={new string('x', 500)}"), HttpStatusCode.BadRequest)).GetProperty("errors").TryGetProperty("q", out _));
        Assert.True((await Body(await client.GetAsync($"{Base}/linkable-requests"), HttpStatusCode.BadRequest)).GetProperty("errors").TryGetProperty("crewId", out _));

        var requests = await Body(await client.GetAsync($"{Base}/linkable-requests?crewId=8&q=MR-77"));
        Assert.Equal("CMR-2026-000001", requests[0].GetProperty("recordNumber").GetString());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.CrewRecordClinicalViewed, "finalized requests: 1"), (entry.Event, entry.Detail));

        Assert.Equal("Peme", (await Body(await client.GetAsync($"{Base}/wizard-options"))).GetProperty("purposes")[0].GetString());
    }

    /// <summary>Answers what the test says, and keeps what it was given.</summary>
    private sealed class Script : IRecordDrafts
    {
        public RecordDraftResult Next { get; set; } = RecordDraftResult.NotFound;

        public int Calls { get; private set; }

        public object? Input { get; private set; }

        public string? Key { get; private set; }

        public long? FileLength { get; private set; }

        private Task<RecordDraftResult> Answer(object? input = null)
        {
            (Calls, Input) = (Calls + 1, input);
            return Task.FromResult(Next);
        }

        public Task<RecordDraftResult> StartAsync(RecordDraftStartInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<RecordDraftResult> GetAsync(int draftId, CancellationToken cancellationToken) => Answer();

        public Task<RecordDraftResult> SaveStepAsync(int draftId, RecordDraftStepInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<RecordDraftResult> DiscardAsync(int draftId, CancellationToken cancellationToken) => Answer();

        public Task<RecordDraftResult> AddCertificateAsync(int draftId, RecordCertificateInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<RecordDraftResult> ChangeCertificateAsync(int draftId, int certificateId, RecordCertificateInput input, CancellationToken cancellationToken)
        {
            FileLength = input.Content?.Length;
            return Answer(input);
        }

        public Task<RecordDraftResult> RemoveCertificateAsync(int draftId, int certificateId, CancellationToken cancellationToken) => Answer();

        public Task<RecordDraftResult> AddAttachmentAsync(int draftId, RecordAttachmentInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<RecordDraftResult> RemoveAttachmentAsync(int draftId, int attachmentId, CancellationToken cancellationToken) => Answer();

        public Task<RecordDraftResult> ValidateAsync(int draftId, CancellationToken cancellationToken) => Answer();

        public Task<RecordDraftResult> CreateAsync(int draftId, RecordCreateInput input, string? idempotencyKey, CancellationToken cancellationToken)
        {
            Key = idempotencyKey;
            return Answer(input);
        }

        public Task<RecordWizardOptionsView> OptionsAsync(CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new RecordWizardOptionsView(["Peme"], [], [], [], [], [], [], [], 20, 1));
        }

        public Task<IReadOnlyList<LinkableRequestView>> LinkableRequestsAsync(int crewId, string? text, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<LinkableRequestView>>(
                [new LinkableRequestView(77, "MR-77", "PEME", new DateOnly(2026, 12, 1), null, FitnessOutcome.FitToWork, 5, "CMR-2026-000001")]);
        }
    }
}
