using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Infrastructure.Storage;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Create Medical Request Step 4, Module 3: the Review &amp; Attach endpoints with the real upload checks and services
/// over a fake attachment store and in-memory files (no database), permission checks, and the access log of served
/// files.
/// </summary>
public sealed class ReviewAttachEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const int DraftId = FakeAttachmentStore.DefaultDraft;
    private const string Base = "/api/medical-requests";

    private readonly FakeAttachmentStore store = new();
    private readonly FixedReadiness readiness = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IAttachmentStore>(_ => store);
            services.AddScoped<ISubmissionReadiness>(_ => readiness);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static InMemoryFileStorage Files(WebApplicationFactory<Program> host) => (InMemoryFileStorage)host.Services.GetRequiredService<IFileStorage>();

    private static HttpClient Creator(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(7, 1, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static byte[] Pdf(string marker = "crew") =>
        Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({marker}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private static MultipartFormDataContent Form(byte[]? file, string fileName = "Crew Information Sheet.pdf", string? documentTypeId = "1", string? include = null)
    {
        var form = new MultipartFormDataContent();
        if (file is not null)
        {
            var part = new ByteArrayContent(file);
            // The browser's type is ignored: the content decides.
            part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            form.Add(part, "file", fileName);
        }

        if (documentTypeId is not null)
        {
            form.Add(new StringContent(documentTypeId), "documentTypeId");
        }

        if (include is not null)
        {
            form.Add(new StringContent(include), "includeInRequest");
        }

        return form;
    }

    private static Task<HttpResponseMessage> Upload(HttpClient client, HttpContent content, int id = DraftId) =>
        client.PostAsync($"{Base}/drafts/{id}/attachments", content);

    private static async Task<(string Code, Dictionary<string, string[]> Errors)> Problem(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.BadRequest)
    {
        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var errors = body.GetProperty("errors").EnumerateObject()
            .ToDictionary(e => e.Name, e => e.Value.EnumerateArray().Select(m => m.GetString()!).ToArray());
        return (body.TryGetProperty("code", out var code) ? code.GetString()! : "", errors);
    }

    private static async Task<string> ConflictCode(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString()!;
    }

    public static TheoryData<string, string> Endpoints => new()
    {
        { "GET", $"{Base}/lookups/document-types" },
        { "GET", $"{Base}/drafts/{DraftId}/required-documents" },
        { "GET", $"{Base}/drafts/{DraftId}/attachments" },
        { "POST", $"{Base}/drafts/{DraftId}/attachments" },
        { "PATCH", $"{Base}/drafts/{DraftId}/attachments/1" },
        { "GET", $"{Base}/drafts/{DraftId}/attachments/1/content" },
        { "DELETE", $"{Base}/drafts/{DraftId}/attachments/1" },
        { "PUT", $"{Base}/drafts/{DraftId}/review" },
        { "GET", $"{Base}/drafts/{DraftId}/readiness" },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task WithoutCreate_IsForbidden_Logged_AndTouchesNothing(string method, string path)
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(9, 1, Permissions.MedicalRequestsView);

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { }) });

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, store.Calls + readiness.Calls);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, entry.Event);
        Assert.EndsWith("needs medical-requests.create", entry.Detail);
    }

    [Fact]
    public async Task DocumentTypes_AreTheActiveOnes_InOrder()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.GetAsync($"{Base}/lookups/document-types");

        var types = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(
            ["CREW_INFO_SHEET", "PREVIOUS_MEDICAL_RECORD", "VALID_ID_PASSPORT", "VACCINATION_RECORD", "OTHER"],
            types.EnumerateArray().Select(t => t.GetProperty("code").GetString()));
        // Step 4's CSP lets the preview show files fetched as blobs (section 13.11).
        var csp = string.Join(" ", response.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("img-src 'self' data: blob:", csp);
        Assert.Contains("frame-src 'self' blob:", csp);
        Assert.Contains("object-src 'none'", csp);
    }

    [Fact]
    public async Task Upload_StoresTheFile_AndAnswers201_WithoutAStorageKey()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await Upload(client, Form(Pdf(), "..\\Desktop\\Crew Information Sheet.PDF", include: "false"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        var body = JsonDocument.Parse(text).RootElement;
        Assert.Equal("Crew Information Sheet.pdf", body.GetProperty("fileName").GetString());
        Assert.Equal("application/pdf", body.GetProperty("contentType").GetString());
        Assert.Equal(Pdf().Length, body.GetProperty("sizeBytes").GetInt64());
        Assert.Equal("CREW_INFO_SHEET", body.GetProperty("documentType").GetProperty("code").GetString());
        Assert.False(body.GetProperty("includeInRequest").GetBoolean());
        Assert.DoesNotContain("storageKey", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Assert.Single(Files(host).Keys), text);
        Assert.EndsWith($"/drafts/{DraftId}/attachments", response.Headers.Location!.ToString());
    }

    [Fact]
    public async Task Upload_WithoutAFile_OrAForm_AsksForOne()
    {
        using var host = Host();
        using var client = Creator(host);

        Assert.Equal((AttachmentErrorCodes.FileRequired, "file"), Keys(await Problem(await Upload(client, Form(null)))));
        Assert.Equal((AttachmentErrorCodes.FileRequired, "file"), Keys(await Problem(await Upload(client, JsonContent.Create(new { file = "x" })))));
    }

    private static (string, string) Keys((string Code, Dictionary<string, string[]> Errors) problem) =>
        (problem.Code, string.Join(",", problem.Errors.Keys.Order(StringComparer.Ordinal)));

    [Fact]
    public async Task Upload_RefusesAProgram_AnEmptyFile_AndAnUnknownType()
    {
        using var host = Host();
        using var client = Creator(host);

        var program = await Problem(await Upload(client, Form([0x4D, 0x5A, 0x90, 0x00, .. new byte[200]], "invoice.pdf")));
        Assert.Equal(AttachmentErrorCodes.FileType, program.Code);
        Assert.Equal([AttachmentMessages.FileType], program.Errors["file"]);
        Assert.Equal(AttachmentErrorCodes.FileEmpty, (await Problem(await Upload(client, Form([])))).Code);
        var type = await Problem(await Upload(client, Form(Pdf(), documentTypeId: "77")));
        Assert.Equal((AttachmentErrorCodes.DocumentType, "documentTypeId"), Keys(type));
        Assert.Empty(Files(host).Keys);
    }

    [Fact]
    public async Task Upload_JustOver10MB_IsTooLarge()
    {
        using var host = Host();
        using var client = Creator(host);
        var file = new byte[AttachmentRules.MaxFileBytes + 1];
        Pdf().CopyTo(file, 0);

        Assert.Equal(AttachmentErrorCodes.FileTooLarge, (await Problem(await Upload(client, Form(file)))).Code);
    }

    [Fact]
    public async Task Upload_OverTheRequestLimit_Is413_WithTheSameProblem()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await Upload(client, Form(new byte[AttachmentRules.UploadRequestLimitBytes + 1024]));

        var problem = await Problem(response, HttpStatusCode.RequestEntityTooLarge);
        Assert.Equal((AttachmentErrorCodes.FileTooLarge, "file"), Keys(problem));
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task Upload_TheSameFileTwice_IsADuplicate_AndTheEleventhIsTooMany()
    {
        using var host = Host();
        using var client = Creator(host);

        Assert.Equal(HttpStatusCode.Created, (await Upload(client, Form(Pdf("one")))).StatusCode);
        Assert.Equal(AttachmentErrorCodes.FileDuplicate, (await Problem(await Upload(client, Form(Pdf("one"))))).Code);
        for (var i = 2; i <= AttachmentRules.MaxFilesPerRequest; i++)
        {
            Assert.Equal(HttpStatusCode.Created, (await Upload(client, Form(Pdf($"file {i}"), documentTypeId: "9"))).StatusCode);
        }

        Assert.Equal(AttachmentErrorCodes.TooManyFiles, (await Problem(await Upload(client, Form(Pdf("eleven"))))).Code);
        Assert.Equal(AttachmentRules.MaxFilesPerRequest, Files(host).Keys.Count);
    }

    [Fact]
    public async Task Upload_ToAnotherUsersDraft_Is404_AndToASubmittedOne_Is409()
    {
        using var host = Host();
        using var client = Creator(host);

        Assert.Equal(HttpStatusCode.NotFound, (await Upload(client, Form(Pdf()), id: 999)).StatusCode);
        store.IsDraft = false;
        Assert.Equal(MedicalRequestsControllerCodes.NotADraft, await ConflictCode(await Upload(client, Form(Pdf()))));
        Assert.Empty(Files(host).Keys);
    }

    [Fact]
    public async Task Patch_ChangesTheTypeAndFlag_WithTheAttachmentsVersion()
    {
        using var host = Host();
        using var client = Creator(host);
        var attachment = store.Attach(1);

        var response = await client.PatchAsJsonAsync($"{Base}/drafts/{DraftId}/attachments/{attachment.Id}",
            new { version = attachment.Version, documentTypeId = 3, includeInRequest = false });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("VALID_ID_PASSPORT", body.GetProperty("documentType").GetProperty("code").GetString());
        Assert.False(body.GetProperty("includeInRequest").GetBoolean());
        Assert.NotEqual(attachment.Version, body.GetProperty("version").GetUInt32());

        var stale = await client.PatchAsJsonAsync($"{Base}/drafts/{DraftId}/attachments/{attachment.Id}", new { version = attachment.Version, includeInRequest = true });
        Assert.Equal(MedicalRequestsControllerCodes.StaleVersion, await ConflictCode(stale));
        var noVersion = await client.PatchAsJsonAsync($"{Base}/drafts/{DraftId}/attachments/{attachment.Id}", new { includeInRequest = true });
        Assert.Equal(["version"], (await Problem(noVersion)).Errors.Keys);
        var inactive = await client.PatchAsJsonAsync($"{Base}/drafts/{DraftId}/attachments/{attachment.Id}",
            new { version = store.Attachments.Single().Version, documentTypeId = FakeAttachmentStore.InactiveType });
        Assert.Equal(AttachmentErrorCodes.DocumentType, (await Problem(inactive)).Code);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PatchAsJsonAsync($"{Base}/drafts/{DraftId}/attachments/555", new { version = 1 })).StatusCode);
    }

    [Fact]
    public async Task Content_Inline_IsServedSafely_AndLoggedAsViewed_WithoutTheFileName()
    {
        using var host = Host();
        using var client = Creator(host);
        Assert.Equal(HttpStatusCode.Created, (await Upload(client, Form(Pdf(), "José ñ passport.pdf", documentTypeId: "3"))).StatusCode);
        var id = store.Attachments.Single().Id;

        var response = await client.GetAsync($"{Base}/drafts/{DraftId}/attachments/{id}/content");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(Pdf(), await response.Content.ReadAsByteArrayAsync());
        Assert.Equal("application/pdf", response.Content.Headers.ContentType!.MediaType);
        Assert.Equal("inline", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal("José ñ passport.pdf", response.Content.Headers.ContentDisposition.FileNameStar);
        Assert.Equal("inline; filename=\"Jose n passport.pdf\"; filename*=UTF-8''Jos%C3%A9%20%C3%B1%20passport.pdf", string.Join(",", response.Content.Headers.GetValues("Content-Disposition")));
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal("default-src 'none'; sandbox", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.AttachmentViewed, SubjectTypes.CrewMember), (entry.Event, entry.SubjectType));
        Assert.Equal([FakeAttachmentStore.CrewMember], entry.SubjectIds!);
        Assert.Equal($"draft {DraftId}, attachment {id}", entry.Detail);
    }

    [Fact]
    public async Task Content_AsAnAttachment_IsLoggedAsDownloaded()
    {
        using var host = Host();
        using var client = Creator(host);
        await Upload(client, Form(Pdf()));
        var id = store.Attachments.Single().Id;

        var response = await client.GetAsync($"{Base}/drafts/{DraftId}/attachments/{id}/content?disposition=attachment");

        Assert.Equal("attachment", response.Content.Headers.ContentDisposition!.DispositionType);
        Assert.Equal(AccessEvents.AttachmentDownloaded, Assert.Single(Log(host).Entries).Event);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Base}/drafts/{DraftId}/attachments/{id}/content?disposition=embed")).StatusCode);
    }

    [Fact]
    public async Task Content_WhenTheLogFails_ServesNothing()
    {
        using var host = Host();
        using var client = Creator(host);
        await Upload(client, Form(Pdf("secret marker")));
        Log(host).FailWith = new InvalidOperationException("log database unreachable");

        var response = await client.GetAsync($"{Base}/drafts/{DraftId}/attachments/{store.Attachments.Single().Id}/content");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("secret marker", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Content_OfAnUnknownOrDeletedAttachment_Is404_AndNotLogged()
    {
        using var host = Host();
        using var client = Creator(host);
        await Upload(client, Form(Pdf()));
        var id = store.Attachments.Single().Id;

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Base}/drafts/{DraftId}/attachments/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"{Base}/drafts/{DraftId}/attachments/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/drafts/{DraftId}/attachments/{id}/content")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/drafts/999/attachments/{id}/content")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"{Base}/drafts/{DraftId}/attachments/555")).StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task ListAndRequiredDocuments_FollowTheIncludedAttachments()
    {
        using var host = Host();
        using var client = Creator(host);
        store.Attach(1);
        store.Attach(3, include: false);

        var list = await client.GetFromJsonAsync<JsonElement>($"{Base}/drafts/{DraftId}/attachments");
        var required = await client.GetFromJsonAsync<JsonElement>($"{Base}/drafts/{DraftId}/required-documents");

        Assert.Equal(2, list.GetArrayLength());
        Assert.Equal((1, 4), (required.GetProperty("attachedCount").GetInt32(), required.GetProperty("requiredCount").GetInt32()));
        Assert.Equal(
            [true, false, false, false],
            required.GetProperty("required").EnumerateArray().Select(r => r.GetProperty("attached").GetBoolean()));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/drafts/999/attachments")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/drafts/999/required-documents")).StatusCode);
    }

    [Fact]
    public async Task Review_SavesTheRemarks_AndAnswersWithTheReadiness()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.PutAsJsonAsync($"{Base}/drafts/{DraftId}/review",
            new { mode = "draft", version = FakeAttachmentStore.DraftVersion, remarks = "  Results to HR.  " });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("Draft", body.GetProperty("status").GetString());
        Assert.False(body.GetProperty("readiness").GetProperty("ready").GetBoolean());
        Assert.Equal("Results to HR.", store.Remarks);
    }

    [Fact]
    public async Task Review_Advance_WhenNotReady_Is400_WithTheReadiness_AndSavesNothing()
    {
        using var host = Host();
        using var client = Creator(host);

        var response = await client.PutAsJsonAsync($"{Base}/drafts/{DraftId}/review",
            new { mode = "advance", version = FakeAttachmentStore.DraftVersion, remarks = "Ready?" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(["readiness"], body.GetProperty("errors").EnumerateObject().Select(e => e.Name));
        Assert.Equal("required-documents", Assert.Single(
            body.GetProperty("readiness").GetProperty("rules").EnumerateArray(), r => !r.GetProperty("passed").GetBoolean()).GetProperty("key").GetString());
        Assert.Null(store.Remarks);
    }

    [Fact]
    public async Task Review_Advance_WhenReady_IsSaved()
    {
        using var host = Host();
        using var client = Creator(host);
        readiness.Ready = true;

        var response = await client.PutAsJsonAsync($"{Base}/drafts/{DraftId}/review", new { mode = "advance", version = FakeAttachmentStore.DraftVersion });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("readiness").GetProperty("ready").GetBoolean());
    }

    [Fact]
    public async Task Review_RefusesAStaleVersion_AMissingMode_AndLongRemarks()
    {
        using var host = Host();
        using var client = Creator(host);

        Assert.Equal(MedicalRequestsControllerCodes.StaleVersion, await ConflictCode(
            await client.PutAsJsonAsync($"{Base}/drafts/{DraftId}/review", new { mode = "draft", version = 1 })));
        var invalid = await Problem(await client.PutAsJsonAsync($"{Base}/drafts/{DraftId}/review", new { remarks = new string('x', 501) }));
        Assert.Equal(["mode", "remarks", "version"], invalid.Errors.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"{Base}/drafts/999/review", new { mode = "draft", version = 1 })).StatusCode);
    }

    [Fact]
    public async Task Readiness_ListsEveryRule_WithTheDocumentCountsOnlyWhereTheyApply()
    {
        using var host = Host();
        using var client = Creator(host);

        var body = await client.GetFromJsonAsync<JsonElement>($"{Base}/drafts/{DraftId}/readiness");

        Assert.False(body.GetProperty("ready").GetBoolean());
        var rules = body.GetProperty("rules").EnumerateArray().ToList();
        var details = rules.Single(r => r.GetProperty("key").GetString() == "request-details");
        Assert.Equal("requestDetails", details.GetProperty("step").GetString());
        Assert.False(details.TryGetProperty("attached", out _));
        var documents = rules.Single(r => r.GetProperty("key").GetString() == "required-documents");
        Assert.Equal(("reviewAttach", 3, 4), (documents.GetProperty("step").GetString(), documents.GetProperty("attached").GetInt32(), documents.GetProperty("required").GetInt32()));
        Assert.Equal(["VACCINATION_RECORD"], documents.GetProperty("missing").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/drafts/999/readiness")).StatusCode);
    }

    /// <summary>Readiness without the Step 1–3 stores: one failing rule (the documents) unless <see cref="Ready"/>.</summary>
    private sealed class FixedReadiness : ISubmissionReadiness
    {
        public bool Ready { get; set; }

        public int Calls { get; private set; }

        public Task<ReadinessResult?> CheckAsync(int draftId, CancellationToken cancellationToken) => CheckAsync(draftId, null, cancellationToken);

        public Task<ReadinessResult?> CheckAsync(int draftId, string? remarks, CancellationToken cancellationToken)
        {
            Calls++;
            if (draftId != DraftId)
            {
                return Task.FromResult<ReadinessResult?>(null);
            }

            var documents = new RequiredDocumentsView(
                [
                    new(new(1, "CREW_INFO_SHEET", "Crew Information Sheet"), true),
                    new(new(2, "PREVIOUS_MEDICAL_RECORD", "Previous Medical Record"), true),
                    new(new(3, "VALID_ID_PASSPORT", "Valid ID / Passport"), true),
                    new(new(4, "VACCINATION_RECORD", "Vaccination Record"), Ready),
                ],
                Ready ? 4 : 3,
                4);
            var facts = new ReadinessFacts(
                new Dictionary<string, string[]>(), new Dictionary<string, string[]>(), new Dictionary<string, string[]>(),
                new ClinicFacts(7, "HealthFirst Medical Center", "Pasay City", true, true, [1],
                    new ClinicCalendarFacts("Asia/Manila", 30, 4, new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>>(), new HashSet<DateOnly>())),
                [1], ChosenSlotStatus.Available, documents, remarks);
            return Task.FromResult<ReadinessResult?>(SubmissionReadiness.Evaluate(facts));
        }
    }
}

/// <summary>
/// Step 4's store without a database: the caller's draft <see cref="DefaultDraft"/> (crew member
/// <see cref="CrewMember"/>, the PEME package requiring types 1–4), the standard document types plus an inactive one.
/// </summary>
internal sealed class FakeAttachmentStore(int ownDraft = FakeAttachmentStore.DefaultDraft) : IAttachmentStore
{
    public const int DefaultDraft = 2001;
    public const int CrewMember = 55;
    public const int Package = 9;
    public const int InactiveType = 8;
    public const uint DraftVersion = 7700;

    private static readonly IReadOnlyList<DocumentTypeFacts> Types =
    [
        new(1, "CREW_INFO_SHEET", "Crew Information Sheet", true),
        new(2, "PREVIOUS_MEDICAL_RECORD", "Previous Medical Record", true),
        new(3, "VALID_ID_PASSPORT", "Valid ID / Passport", true),
        new(4, "VACCINATION_RECORD", "Vaccination Record", true),
        new(9, "OTHER", "Other", true),
        new(InactiveType, "SEAMANS_BOOK", "Seaman's Book (retired)", false),
    ];

    private readonly object gate = new();
    private readonly Dictionary<int, string> hashes = [];
    private readonly HashSet<int> deleted = [];
    private int nextId = 100;
    private uint nextVersion = 5000;

    public int Calls { get; private set; }

    public bool IsDraft { get; set; } = true;

    public List<StoredAttachment> Attachments { get; } = [];

    public string? Remarks { get; private set; }

    /// <summary>Adds an attachment directly, as if uploaded earlier.</summary>
    public StoredAttachment Attach(int typeId, bool include = true)
    {
        lock (gate)
        {
            var attachment = new StoredAttachment(
                nextId++, $"File {nextId}.pdf", "application/pdf", 1000, Types.Single(t => t.Id == typeId), include,
                new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero), nextVersion++, StorageKeys.New(1, DateTimeOffset.UnixEpoch));
            Attachments.Add(attachment);
            hashes[attachment.Id] = $"{attachment.Id:x64}";
            return attachment;
        }
    }

    public Task<AttachmentDraftFacts?> GetDraftAsync(int draftId, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(draftId == ownDraft
            ? new AttachmentDraftFacts(draftId, 1, CrewMember, IsDraft, Package, Attachments.Count)
            : null);
    }

    public Task<IReadOnlyList<DocumentTypeFacts>> ListDocumentTypesAsync(CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult<IReadOnlyList<DocumentTypeFacts>>(Types.Where(t => t.IsActive).ToList());
    }

    public Task<DocumentTypeFacts?> GetDocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
        Task.FromResult(Types.SingleOrDefault(t => t.Id == documentTypeId));

    public Task<IReadOnlyList<DocumentTypeFacts>> ListRequiredDocumentTypesAsync(int packageId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<DocumentTypeFacts>>(packageId == Package ? Types.Where(t => t.Id is >= 1 and <= 4).ToList() : []);

    public Task<IReadOnlyList<StoredAttachment>> ListAsync(int draftId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<StoredAttachment>>(draftId == ownDraft ? Attachments.ToList() : []);

    public Task<StoredAttachment?> GetAsync(int draftId, int attachmentId, CancellationToken cancellationToken) =>
        Task.FromResult(draftId == ownDraft ? Attachments.SingleOrDefault(a => a.Id == attachmentId) : null);

    public Task<AttachmentStoreResult> AddAsync(int draftId, NewAttachment attachment, int maxFiles, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (draftId != ownDraft)
            {
                return Task.FromResult(new AttachmentStoreResult(AttachmentStoreOutcome.NotFound));
            }

            if (Attachments.Count >= maxFiles)
            {
                return Task.FromResult(new AttachmentStoreResult(AttachmentStoreOutcome.TooMany));
            }

            if (Attachments.Any(a => hashes[a.Id] == attachment.Sha256))
            {
                return Task.FromResult(new AttachmentStoreResult(AttachmentStoreOutcome.Duplicate));
            }

            var stored = new StoredAttachment(
                nextId++, attachment.FileName, attachment.ContentType, attachment.SizeBytes, Types.Single(t => t.Id == attachment.DocumentTypeId),
                attachment.IncludeInRequest, new DateTimeOffset(2026, 12, 7, 1, 0, 0, TimeSpan.Zero), nextVersion++, attachment.StorageKey);
            Attachments.Add(stored);
            hashes[stored.Id] = attachment.Sha256;
            return Task.FromResult(new AttachmentStoreResult(AttachmentStoreOutcome.Done, stored));
        }
    }

    public Task<AttachmentStoreResult> UpdateAsync(
        int draftId, int attachmentId, uint version, int? documentTypeId, bool? includeInRequest, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            var index = draftId == ownDraft ? Attachments.FindIndex(a => a.Id == attachmentId) : -1;
            if (index < 0)
            {
                return Task.FromResult(new AttachmentStoreResult(AttachmentStoreOutcome.NotFound));
            }

            var current = Attachments[index];
            if (current.Version != version)
            {
                return Task.FromResult(new AttachmentStoreResult(AttachmentStoreOutcome.StaleVersion));
            }

            var changed = current with
            {
                DocumentType = documentTypeId is { } typeId ? Types.Single(t => t.Id == typeId) : current.DocumentType,
                IncludeInRequest = includeInRequest ?? current.IncludeInRequest,
                Version = nextVersion++,
            };
            Attachments[index] = changed;
            return Task.FromResult(new AttachmentStoreResult(AttachmentStoreOutcome.Done, changed));
        }
    }

    public Task<AttachmentStoreOutcome> DeleteAsync(int draftId, int attachmentId, CancellationToken cancellationToken)
    {
        lock (gate)
        {
            if (draftId != ownDraft)
            {
                return Task.FromResult(AttachmentStoreOutcome.NotFound);
            }

            // Deleted twice is fine: the real store answers Done for an attachment deleted already.
            if (Attachments.RemoveAll(a => a.Id == attachmentId) > 0)
            {
                deleted.Add(attachmentId);
            }

            return Task.FromResult(deleted.Contains(attachmentId) ? AttachmentStoreOutcome.Done : AttachmentStoreOutcome.NotFound);
        }
    }

    public Task<DraftUpdateOutcome> UpdateRemarksAsync(int draftId, uint version, string? remarks, CancellationToken cancellationToken)
    {
        if (draftId != ownDraft)
        {
            return Task.FromResult(new DraftUpdateOutcome(DraftSaveOutcome.NotFound));
        }

        if (version != DraftVersion)
        {
            return Task.FromResult(new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion));
        }

        Remarks = remarks;
        return Task.FromResult(new DraftUpdateOutcome(
            DraftSaveOutcome.Saved, new DraftSaved(draftId, "MR-2026-002001", Domain.Medical.MedicalRequestStage.Draft, DraftVersion + 1)));
    }
}
