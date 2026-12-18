using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Document verification's endpoints (medical-request-detail.md, section 14.3): the real service and permission
/// claims over an in-memory store, each outcome's answer, and the access log (ids and codes only, never a file name, a
/// note, a rejection text or a reason). Locking and saving are tested for real in the database tests.
/// </summary>
public sealed class DocumentReviewEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Requester = 7;
    private const int Reviewer = 9;
    private const int Colleague = 11;
    private const int CrewMemberId = 458;
    private const int RequestId = 1960;
    private const int ClosedId = 1961;
    private const int CheckedInId = 1962;
    private const int Passport = 31;
    private const int ClinicalNote = 32;
    private const int VerifiedForm = 33;
    private const int PassportType = 12;
    private const int VaccinationType = 15;
    private const int OtherType = 99;
    private const int PassportRequirement = 81;
    private const int VaccinationRequirement = 84;

    private readonly ReviewWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IDocumentReviewStore>(_ => world);
            services.AddSingleton<IFileStorage>(_ => world.Files);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    /// <summary>An approver who verifies and uploads; not the uploader of the request's documents.</summary>
    private static HttpClient AsReviewer(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Reviewer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsVerifyDocuments,
            Permissions.MedicalRequestsUploadDocuments);

    /// <summary>The requester, who uploaded the documents and was given verify-documents too.</summary>
    private static HttpClient AsRequester(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsVerifyDocuments,
            Permissions.MedicalRequestsUploadDocuments);

    private static HttpRequestMessage Post(string path, object body, string? key, int id = RequestId)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{id}/{path}") { Content = JsonContent.Create(body) };
        if (key is not null)
        {
            message.Headers.Add("Idempotency-Key", key);
        }

        return message;
    }

    private static HttpRequestMessage Upload(string path, string field, string value, string? key, int id = RequestId)
    {
        var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(
            Encoding.ASCII.GetBytes($"%PDF-1.7\n1 0 obj << /Type /Catalog /Marker ({Guid.NewGuid()}) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n"));
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(part, "file", "Santos passport scan.pdf");
        form.Add(new StringContent(value), field);
        var message = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{id}/{path}") { Content = form };
        if (key is not null)
        {
            message.Headers.Add("Idempotency-Key", key);
        }

        return message;
    }

    private static string NewKey() => Guid.NewGuid().ToString();

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string? Code(JsonElement problem) => problem.TryGetProperty("code", out var code) ? code.GetString() : null;

    // ---- Verify and reject ----

    [Fact]
    public async Task AReviewer_VerifiesADocument_TheSameKeyReplays_AndOnlyTheChangeIsLogged_WithoutTheNote()
    {
        await using var host = Host();
        var client = AsReviewer(host);
        var key = NewKey();

        var first = await client.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031, note = "Matches the seaman's book." }, key));
        var body = await Body(first, HttpStatusCode.OK);
        var replay = await client.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, key));

        Assert.Equal(["id", "state", "version"], body.EnumerateObject().Select(p => p.Name));
        Assert.Equal((Passport, "Verified", 3032u), (body.GetProperty("id").GetInt32(), body.GetProperty("state").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(body.GetRawText(), (await Body(replay, HttpStatusCode.OK)).GetRawText());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        Assert.Equal((true, "Matches the seaman's book."), (world.Verdicts.Single().Verified, world.Verdicts.Single().Text));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.DocumentVerified, $"request {RequestId}, attachment {Passport}"), (entry.Event, entry.Detail));
        Assert.Equal((SubjectTypes.CrewMember, CrewMemberId), (entry.SubjectType, entry.SubjectIds!.Single()));
    }

    [Fact]
    public async Task AReviewer_RejectsWithAReason_AndTheLogHasTheCode_NeverTheText()
    {
        await using var host = Host();
        var client = AsReviewer(host);

        var noReason = await Body(await client.SendAsync(Post($"documents/{Passport}/reject", new { version = 3031 }, NewKey())), HttpStatusCode.BadRequest);
        var otherWithoutText = await Body(
            await client.SendAsync(Post($"documents/{Passport}/reject", new { version = 3031, reasonCode = "other" }, NewKey())), HttpStatusCode.BadRequest);
        var inactive = await Body(
            await client.SendAsync(Post($"documents/{Passport}/reject", new { version = 3031, reasonCode = "smudged" }, NewKey())), HttpStatusCode.BadRequest);
        var body = await Body(
            await client.SendAsync(Post($"documents/{Passport}/reject", new { version = 3031, reasonCode = "other", text = "Photo page cut off." }, NewKey())),
            HttpStatusCode.OK);

        Assert.True(noReason.GetProperty("errors").TryGetProperty(ReviewFields.ReasonCode, out _));
        Assert.True(otherWithoutText.GetProperty("errors").TryGetProperty(ReviewFields.Text, out _));
        Assert.True(inactive.GetProperty("errors").TryGetProperty(ReviewFields.ReasonCode, out _));
        Assert.Equal("Rejected", body.GetProperty("state").GetString());
        Assert.Equal(("other", "Photo page cut off."), (world.Verdicts.Single().ReasonCode, world.Verdicts.Single().Text));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.DocumentRejected, $"request {RequestId}, attachment {Passport}, reason other"), (entry.Event, entry.Detail));
    }

    [Fact]
    public async Task TheUploader_CantReviewTheirOwnDocument_AndTheRefusalIsLogged()
    {
        await using var host = Host();

        var problem = await Body(
            await AsRequester(host).SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, NewKey())), HttpStatusCode.Forbidden);

        Assert.Equal(ReviewCodes.OwnUpload, Code(problem));
        Assert.Empty(world.Verdicts);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, entry.Event);
        Assert.Equal($"request {RequestId}: verify-document {Passport} refused, own-upload", entry.Detail);
    }

    [Fact]
    public async Task AChangeIsRefused_WhenClosed_PastCheckIn_NotPending_Stale_OrWithAReusedKey()
    {
        await using var host = Host();
        var client = AsReviewer(host);
        var key = NewKey();

        var closed = await Body(await client.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, NewKey(), ClosedId)), HttpStatusCode.Conflict);
        var checkedIn = await Body(await client.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, NewKey(), CheckedInId)), HttpStatusCode.Conflict);
        var verified = await Body(await client.SendAsync(Post($"documents/{VerifiedForm}/verify", new { version = 3033 }, NewKey())), HttpStatusCode.Conflict);
        var stale = await Body(await client.SendAsync(Post($"documents/{Passport}/verify", new { version = 3000 }, NewKey())), HttpStatusCode.Conflict);
        await Body(await client.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, key)), HttpStatusCode.OK);
        var reused = await Body(
            await client.SendAsync(Post($"requirements/{VaccinationRequirement}/applicability", new { version = 7, applies = true, reason = "Panama." }, key)),
            HttpStatusCode.Conflict);

        Assert.Equal((ClosedRequests.Code, "Completed"), (Code(closed), closed.GetProperty("status").GetString()));
        Assert.Equal((ReviewCodes.ReviewClosed, "InProgress"), (Code(checkedIn), checkedIn.GetProperty("status").GetString()));
        Assert.Equal(ReviewCodes.NotPendingReview, Code(verified));
        Assert.Equal(ReviewCodes.StaleVersion, Code(stale));
        Assert.Equal(ReviewCodes.IdempotencyKeyReused, Code(reused));
        Assert.Single(world.Verdicts);
        Assert.Empty(world.Applicability);

        Assert.Equal(
            [AccessEvents.ClosedChangeRefused, AccessEvents.DocumentVerified],
            Log(host).Entries.Select(e => e.Event));
        Assert.Equal($"request {ClosedId}: verify-document refused, request-closed", Log(host).Entries[0].Detail);
    }

    [Fact]
    public async Task WithoutAKey_OrAVersion_ItIs400()
    {
        await using var host = Host();
        var client = AsReviewer(host);

        var noKey = await Body(await client.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, null)), HttpStatusCode.BadRequest);
        var noVersion = await Body(await client.SendAsync(Post($"documents/{Passport}/verify", new { }, NewKey())), HttpStatusCode.BadRequest);
        var longNote = await Body(
            await client.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031, note = new string('x', 501) }, NewKey())), HttpStatusCode.BadRequest);

        Assert.Equal(ReviewCodes.IdempotencyKey, Code(noKey));
        Assert.True(noVersion.GetProperty("errors").TryGetProperty(ReviewFields.Version, out _));
        Assert.True(longNote.GetProperty("errors").TryGetProperty(ReviewFields.Note, out _));
        Assert.Empty(world.Verdicts);
    }

    [Fact]
    public async Task AClinicalDocument_WithoutClinicalAccess_AnotherRequest_OrSomeoneWhoCantOpenIt_Is404()
    {
        await using var host = Host();
        var colleague = host.CreateClient().SignedInAs(
            Colleague, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsVerifyDocuments, Permissions.MedicalRequestsUploadDocuments);

        Assert.Equal(
            HttpStatusCode.NotFound,
            (await AsReviewer(host).SendAsync(Post($"documents/{ClinicalNote}/verify", new { version = 3032 }, NewKey()))).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await AsReviewer(host).SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, NewKey(), 999999))).StatusCode);
        Assert.Equal(
            HttpStatusCode.NotFound,
            (await colleague.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, NewKey()))).StatusCode);
        Assert.Empty(world.Verdicts);
    }

    [Fact]
    public async Task WithoutThePermissions_EveryActionIsForbidden_ByTheFilter()
    {
        await using var host = Host();
        var viewer = host.CreateClient().SignedInAs(Reviewer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove);

        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.SendAsync(Post($"documents/{Passport}/verify", new { version = 3031 }, NewKey()))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await viewer.SendAsync(Post($"documents/{Passport}/reject", new { version = 3031, reasonCode = "illegible" }, NewKey()))).StatusCode);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            (await viewer.SendAsync(Post($"requirements/{VaccinationRequirement}/applicability", new { version = 7, applies = true, reason = "x" }, NewKey()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.SendAsync(Upload($"documents/{Passport}/replace", "version", "3031", NewKey()))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.SendAsync(Upload("requirements/documents", "documentTypeId", "12", null))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.GetAsync($"{Base}/rejection-reasons")).StatusCode);
        Assert.Empty(world.Verdicts);
        Assert.Empty(world.Uploads);
        Assert.All(Log(host).Entries, e => Assert.Equal(AccessEvents.AccessDenied, e.Event));
    }

    // ---- Replace and the requirement upload ----

    [Fact]
    public async Task Replace_StoresTheNewDocument_PendingReview_AndLogsBothIds_WithoutTheFileName()
    {
        await using var host = Host();
        var client = AsReviewer(host);

        var noKey = await Body(await client.SendAsync(Upload($"documents/{Passport}/replace", "version", "3031", null)), HttpStatusCode.BadRequest);
        var body = await Body(await client.SendAsync(Upload($"documents/{Passport}/replace", "version", "3031", NewKey())), HttpStatusCode.OK);
        var notReplaceable = await Body(
            await client.SendAsync(Upload($"documents/{VerifiedForm}/replace", "version", "3033", NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(ReviewCodes.IdempotencyKey, Code(noKey));
        Assert.Equal(ReviewCodes.NotReplaceable, Code(notReplaceable));
        var upload = Assert.Single(world.Uploads);
        Assert.Equal((Passport, PassportType, "Santos passport scan.pdf"), (upload.Replaces, upload.Attachment.DocumentTypeId, upload.Attachment.FileName));
        Assert.Equal((upload.Id, "PendingReview"), (body.GetProperty("id").GetInt32(), body.GetProperty("state").GetString()));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.DocumentReplaced, $"request {RequestId}, attachment {Passport} replaced by {upload.Id}"), (entry.Event, entry.Detail));
        Assert.DoesNotContain("Santos", entry.Detail, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AMissingRequirement_IsUploaded_AsARequestCreationDocument_OnlyForARequirementType()
    {
        await using var host = Host();
        var client = AsReviewer(host);

        var notRequirement = await Body(await client.SendAsync(Upload("requirements/documents", "documentTypeId", $"{OtherType}", null)), HttpStatusCode.BadRequest);
        var body = await Body(await client.SendAsync(Upload("requirements/documents", "documentTypeId", $"{VaccinationType}", null)), HttpStatusCode.OK);
        var closed = await Body(
            await client.SendAsync(Upload("requirements/documents", "documentTypeId", $"{VaccinationType}", null, ClosedId)), HttpStatusCode.Conflict);

        Assert.Equal(ReviewCodes.NotRequirement, Code(notRequirement));
        Assert.Equal(ClosedRequests.Code, Code(closed));
        var upload = Assert.Single(world.Uploads);
        Assert.Equal((null, VaccinationType), (upload.Replaces, upload.Attachment.DocumentTypeId));
        Assert.Equal((upload.Id, "PendingReview"), (body.GetProperty("id").GetInt32(), body.GetProperty("state").GetString()));

        Assert.Equal(
            [
                (AccessEvents.DocumentUploaded, $"request {RequestId}, attachment {upload.Id}, stage {DocumentStage.RequestCreation}"),
                (AccessEvents.ClosedChangeRefused, $"request {ClosedId}: upload-requirement refused, request-closed"),
            ],
            Log(host).Entries.Select(e => (e.Event, e.Detail)));
    }

    // ---- Applicability and the reasons ----

    [Fact]
    public async Task AConditionalRequirement_IsSetToApply_AndTheLogHasTheChoice_NeverTheReason()
    {
        await using var host = Host();
        var client = AsReviewer(host);

        var body = await Body(
            await client.SendAsync(Post($"requirements/{VaccinationRequirement}/applicability", new { version = 7, applies = true, reason = "Vessel is Panama-flagged." }, NewKey())),
            HttpStatusCode.OK);
        var required = await Body(
            await client.SendAsync(Post($"requirements/{PassportRequirement}/applicability", new { version = 7, applies = false, reason = "x" }, NewKey())),
            HttpStatusCode.Conflict);
        var noReason = await Body(
            await client.SendAsync(Post($"requirements/{VaccinationRequirement}/applicability", new { version = 8, applies = false }, NewKey())),
            HttpStatusCode.BadRequest);

        Assert.Equal((VaccinationRequirement, "Applies", 8u), (body.GetProperty("id").GetInt32(), body.GetProperty("state").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.Equal(ReviewCodes.NotConditional, Code(required));
        Assert.True(noReason.GetProperty("errors").TryGetProperty(ReviewFields.Reason, out _));

        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(
            (AccessEvents.RequirementApplicabilitySet, $"request {RequestId}, requirement {VaccinationRequirement}, applies"), (entry.Event, entry.Detail));
    }

    [Fact]
    public async Task TheRejectionReasons_AreListedForAReviewer()
    {
        await using var host = Host();

        var body = await Body(await AsReviewer(host).GetAsync($"{Base}/rejection-reasons"), HttpStatusCode.OK);

        Assert.Equal(
            [("illegible", false), ("other", true)],
            body.EnumerateArray().Select(r => (r.GetProperty("code").GetString(), r.GetProperty("requiresText").GetBoolean())));
        Assert.Empty(Log(host).Entries);
    }

    // ---- The in-memory world ----

    private sealed record StoredUpload(int Id, NewAttachment Attachment, int? Replaces);

    /// <summary>
    /// Decision 8 as the real store applies it (the creator, or an approver), one request per status, and the review
    /// history by key. Every session shares the world; the tests don't run in parallel within a class.
    /// </summary>
    private sealed class ReviewWorld : IDocumentReviewStore
    {
        public ConcurrentQueue<DocumentVerdict> VerdictQueue { get; } = new();

        public IReadOnlyList<DocumentVerdict> Verdicts => [.. VerdictQueue];

        public List<ApplicabilityChange> Applicability { get; } = [];

        public List<StoredUpload> Uploads { get; } = [];

        public MemoryFiles Files { get; } = new();

        public Dictionary<Guid, ReviewByKey> Keys { get; } = [];

        public Dictionary<int, ReviewAttachmentFacts> Attachments { get; } = new()
        {
            [Passport] = new(Passport, PassportType, DocumentSensitivity.Standard, DocumentStage.RequestCreation, Requester, DocumentVerificationStatus.PendingReview, false, 3031),
            [ClinicalNote] = new(ClinicalNote, 20, DocumentSensitivity.Clinical, DocumentStage.RequestCreation, Requester, DocumentVerificationStatus.PendingReview, false, 3032),
            [VerifiedForm] = new(VerifiedForm, 11, DocumentSensitivity.Standard, DocumentStage.RequestCreation, Requester, DocumentVerificationStatus.Verified, false, 3033),
        };

        public Dictionary<int, ReviewRequirementFacts> Requirements { get; } = new()
        {
            [PassportRequirement] = new(PassportRequirement, PassportType, RequirementLevel.Required, RequirementApplicability.Applies, 7),
            [VaccinationRequirement] = new(VaccinationRequirement, VaccinationType, RequirementLevel.Conditional, RequirementApplicability.Unknown, 7),
        };

        private static readonly Dictionary<int, MedicalRequestStage> Requests = new()
        {
            [RequestId] = MedicalRequestStage.PendingApproval,
            [ClosedId] = MedicalRequestStage.Completed,
            [CheckedInId] = MedicalRequestStage.InProgress,
        };

        public Task<IDocumentReviewSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult<IDocumentReviewSession?>(
                Requests.TryGetValue(requestId, out var stage) && (viewerUserId == Requester || viewerCanApprove)
                    ? new Session(this, new ReviewState(requestId, stage, Client, CrewMemberId))
                    : null);

        public Task<IReadOnlyList<RejectionReasonView>> RejectionReasonsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RejectionReasonView>>([new("illegible", "Illegible", false), new("other", "Other", true)]);

        private sealed class Session(ReviewWorld world, ReviewState state) : IDocumentReviewSession
        {
            public ReviewState State { get; } = state;

            public Task<ReviewByKey?> ReviewByKeyAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
                Task.FromResult(world.Keys.GetValueOrDefault(idempotencyKey));

            public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) => Task.FromResult<KeyUse?>(null);

            public Task<ReviewAttachmentFacts?> AttachmentAsync(int attachmentId, CancellationToken cancellationToken) =>
                Task.FromResult(world.Attachments.GetValueOrDefault(attachmentId));

            public Task<ReviewRequirementFacts?> RequirementAsync(int requirementId, CancellationToken cancellationToken) =>
                Task.FromResult(world.Requirements.GetValueOrDefault(requirementId));

            public Task<bool> IsRequirementTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
                Task.FromResult(world.Requirements.Values.Any(r => r.DocumentTypeId == documentTypeId));

            public Task<bool> RejectionReasonActiveAsync(string code, CancellationToken cancellationToken) => Task.FromResult(code is "illegible" or "other");

            public Task<DocumentTypeFacts?> DocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
                Task.FromResult<DocumentTypeFacts?>(documentTypeId is PassportType or VaccinationType or OtherType
                    ? new DocumentTypeFacts(documentTypeId, $"TYPE_{documentTypeId}", $"Type {documentTypeId}", true)
                    : null);

            public Task<uint> CommitVerdictAsync(DocumentVerdict verdict, CancellationToken cancellationToken)
            {
                var old = world.Attachments[verdict.AttachmentId];
                var updated = old with
                {
                    Verification = verdict.Verified ? DocumentVerificationStatus.Verified : DocumentVerificationStatus.Rejected,
                    Version = old.Version + 1,
                };
                world.Attachments[verdict.AttachmentId] = updated;
                world.Keys[verdict.IdempotencyKey] = new ReviewByKey(
                    verdict.Verified ? DocumentReviewAction.Verified : DocumentReviewAction.Rejected, verdict.AttachmentId, null, null);
                world.VerdictQueue.Enqueue(verdict);
                return Task.FromResult(updated.Version);
            }

            public Task<uint> CommitApplicabilityAsync(ApplicabilityChange change, CancellationToken cancellationToken)
            {
                var old = world.Requirements[change.RequirementId];
                var updated = old with
                {
                    Applicability = change.Applies ? RequirementApplicability.Applies : RequirementApplicability.DoesNotApply,
                    Version = old.Version + 1,
                };
                world.Requirements[change.RequirementId] = updated;
                world.Keys[change.IdempotencyKey] = new ReviewByKey(DocumentReviewAction.ApplicabilitySet, null, null, change.RequirementId);
                world.Applicability.Add(change);
                return Task.FromResult(updated.Version);
            }

            public Task<ReviewUploadResult> CommitUploadAsync(
                NewAttachment attachment, int? replaces, int by, DateTimeOffset at, Guid? idempotencyKey, int maxFiles, CancellationToken cancellationToken)
            {
                var id = 500 + world.Uploads.Count;
                world.Uploads.Add(new StoredUpload(id, attachment, replaces));
                world.Attachments[id] = new ReviewAttachmentFacts(
                    id, attachment.DocumentTypeId, DocumentSensitivity.Standard, DocumentStage.RequestCreation, by, DocumentVerificationStatus.PendingReview, false, 1);
                if (replaces is { } old && idempotencyKey is { } key)
                {
                    world.Attachments[old] = world.Attachments[old] with { Superseded = true };
                    world.Keys[key] = new ReviewByKey(DocumentReviewAction.Replaced, old, id, null);
                }

                return Task.FromResult(new ReviewUploadResult(ReviewUploadOutcome.Done, id, 1));
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed class MemoryFiles : IFileStorage
    {
        private readonly ConcurrentDictionary<string, byte[]> files = new();

        public async Task SaveAsync(string key, Stream content, CancellationToken cancellationToken)
        {
            using var copy = new MemoryStream();
            await content.CopyToAsync(copy, cancellationToken);
            files[key] = copy.ToArray();
        }

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(files.TryGetValue(key, out var bytes) ? new MemoryStream(bytes) : null);

        public Task<bool> TryDeleteAsync(string key, CancellationToken cancellationToken) => Task.FromResult(files.TryRemove(key, out _));
    }
}
