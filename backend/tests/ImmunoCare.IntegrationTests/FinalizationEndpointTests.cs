using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Finalize &amp; Release (medical-request-detail.md, section 13.3): the real service and permission claims over an
/// in-memory store, each outcome's answer, the idempotency header and the access log. Locking, the crew clearance row
/// and saving are tested for real in the database tests.
/// </summary>
public sealed class FinalizationEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Hr = 52;
    private const int Requester = 7;
    private const int RequestId = 1971;
    private const int CrewMemberId = 458;
    private const uint Version = 61;
    private const int Certificate = 602;
    private const int Assessment = 603;

    private readonly FinalizeWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IRequestFinalizationStore>(_ => world)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsFinalizer(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Hr, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove,
            Permissions.MedicalRequestsFinalize, Permissions.MedicalRequestsViewClearance);

    private static HttpRequestMessage Post(object body, string? key = null, int id = RequestId)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{id}/finalize") { Content = JsonContent.Create(body) };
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

    private static string? Code(JsonElement body) => body.TryGetProperty("code", out var code) ? code.GetString() : null;

    // ---- Finalize ----

    [Theory]
    [InlineData(MedicalClearance.Cleared, null, "ReadyForOnboarding")]
    [InlineData(MedicalClearance.ConditionallyCleared, null, "ReadyWithRestrictions")]
    [InlineData(MedicalClearance.NotCleared, "replacement-requested", "NotReady")]
    public async Task EachOutcome_IsFinalized_AndTheSameKeyReplays_WithNothingLogged(MedicalClearance clearance, string? disposition, string readiness)
    {
        await using var host = Host();
        world.Clearance = clearance;
        var client = AsFinalizer(host);
        var key = NewKey();
        var input = new { version = Version, closingNote = "Released to the crewing team.", dispositionCode = disposition };

        var first = await client.SendAsync(Post(input, key));
        var body = await Body(first, HttpStatusCode.OK);
        var replay = await client.SendAsync(Post(input, key));

        Assert.Equal((RequestId, "Completed", Version + 1),
            (body.GetProperty("id").GetInt32(), body.GetProperty("status").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(body.GetRawText(), (await Body(replay, HttpStatusCode.OK)).GetRawText());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        var (record, outbox) = Assert.Single(world.Finalized);
        Assert.Equal((Hr, disposition, "Released to the crewing team."), (record.FinalizedBy, record.DispositionCode, record.ClosingNote));

        // The outbox message: ids only, never the outcome.
        Assert.Equal(MedicalRequestCompletedEvent.Type, outbox.Type);
        var payload = JsonDocument.Parse(outbox.Payload).RootElement;
        Assert.Equal((CrewMemberId, Hr), (payload.GetProperty("crewMemberId").GetInt32(), payload.GetProperty("finalizedBy").GetInt32()));
        Assert.DoesNotContain(clearance.ToString(), outbox.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain(readiness, outbox.Payload, StringComparison.Ordinal);
        Assert.DoesNotContain("crewing team", outbox.Payload, StringComparison.Ordinal);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task PendingFurtherEvaluation_Is409ResultsPending_AndTheRefusalIsLogged()
    {
        await using var host = Host();
        world.Clearance = MedicalClearance.Pending;

        var body = await Body(await AsFinalizer(host).SendAsync(Post(new { version = Version }, NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(FinalizeCodes.ResultsPending, Code(body));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.FinalizeRefused, $"request {RequestId}: finalize refused, results-pending"), (entry.Event, entry.Detail));
        Assert.Empty(world.Finalized);
    }

    [Fact]
    public async Task AMissingFinalDocument_Is409_WithTheMissingTypes_AndTheRefusalIsLogged()
    {
        await using var host = Host();
        world.Documents.RemoveAll(d => d.Id == Assessment);

        var body = await Body(await AsFinalizer(host).SendAsync(Post(new { version = Version }, NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(FinalizeCodes.FinalDocumentsMissing, Code(body));
        Assert.Equal([StandardDocumentTypes.FitToWorkAssessmentCode], body.GetProperty("missing").EnumerateArray().Select(m => m.GetString()));
        Assert.Equal($"request {RequestId}: finalize refused, final-documents-missing", Assert.Single(Log(host).Entries).Detail);
        Assert.Empty(world.Finalized);
    }

    [Fact]
    public async Task TheDisposition_IsRequiredForNotCleared_AndRefusedOtherwise_As400()
    {
        await using var host = Host();
        var client = AsFinalizer(host);

        world.Clearance = MedicalClearance.NotCleared;
        var missing = await Body(await client.SendAsync(Post(new { version = Version }, NewKey())), HttpStatusCode.BadRequest);
        var unknown = await Body(await client.SendAsync(Post(new { version = Version, dispositionCode = "retired" }, NewKey())), HttpStatusCode.BadRequest);
        world.Clearance = MedicalClearance.Cleared;
        var unexpected = await Body(
            await client.SendAsync(Post(new { version = Version, dispositionCode = "reassigned" }, NewKey())), HttpStatusCode.BadRequest);
        var longNote = await Body(
            await client.SendAsync(Post(new { version = Version, closingNote = new string('x', 501) }, NewKey())), HttpStatusCode.BadRequest);

        Assert.All([missing, unknown, unexpected], b => Assert.True(b.GetProperty("errors").TryGetProperty(FinalizeFields.DispositionCode, out _)));
        Assert.True(longNote.GetProperty("errors").TryGetProperty(FinalizeFields.ClosingNote, out _));
        Assert.Empty(world.Finalized);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WithoutAKey_AStaleVersion_AnUnknownRequest_AndARequestNotForReview_AreAnsweredAsSuch()
    {
        await using var host = Host();
        var client = AsFinalizer(host);

        var noKey = await Body(await client.SendAsync(Post(new { version = Version })), HttpStatusCode.BadRequest);
        var stale = await Body(await client.SendAsync(Post(new { version = Version - 1 }, NewKey())), HttpStatusCode.Conflict);
        var unknown = await client.SendAsync(Post(new { version = Version }, NewKey(), id: 4040));
        world.Stage = MedicalRequestStage.InProgress;
        var early = await Body(await client.SendAsync(Post(new { version = Version }, NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(SchedulingCodes.IdempotencyKey, Code(noKey));
        Assert.Equal(SchedulingCodes.StaleVersion, Code(stale));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal((FinalizeCodes.NotForReview, "InProgress"), (Code(early), early.GetProperty("status").GetString()));
        Assert.Equal($"request {RequestId}: finalize refused, not-for-review", Assert.Single(Log(host).Entries).Detail);
        Assert.Empty(world.Finalized);
    }

    [Fact]
    public async Task AfterFinalizing_AnotherKey_Is409RequestClosed_AndLoggedAsAClosedChange()
    {
        await using var host = Host();
        var client = AsFinalizer(host);
        await Body(await client.SendAsync(Post(new { version = Version }, NewKey())), HttpStatusCode.OK);

        var again = await Body(await client.SendAsync(Post(new { version = Version + 1 }, NewKey())), HttpStatusCode.Conflict);

        Assert.Equal((ClosedRequests.Code, "Completed"), (Code(again), again.GetProperty("status").GetString()));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ClosedChangeRefused, $"request {RequestId}: finalize refused, request-closed"), (entry.Event, entry.Detail));
        Assert.Single(world.Finalized);
    }

    [Fact]
    public async Task WithoutTheFinalizePermission_ItIs403_LoggedByTheFilter()
    {
        await using var host = Host();
        var recorder = host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsRecordResults, Permissions.MedicalRequestsViewClearance);

        var response = await recorder.SendAsync(Post(new { version = Version }, NewKey()));
        var options = await recorder.GetAsync($"{Base}/{RequestId}/finalize-options");

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (response.StatusCode, options.StatusCode));
        Assert.All(Log(host).Entries, e => Assert.Equal(AccessEvents.AccessDenied, e.Event));
        Assert.Equal(2, Log(host).Entries.Count);
        Assert.False(world.Began);
    }

    [Fact]
    public async Task WithTheFinalizePermission_ButNoOutcomeAccess_ItIs403_AndTheDenialIsLogged()
    {
        await using var host = Host();
        var blind = host.CreateClient().SignedInAs(Hr, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsFinalize);

        var response = await blind.SendAsync(Post(new { version = Version }, NewKey()));
        var options = await blind.GetAsync($"{Base}/{RequestId}/finalize-options");

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.NotFound), (response.StatusCode, options.StatusCode));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.AccessDenied, $"request {RequestId}: finalize refused, no outcome access"), (entry.Event, entry.Detail));
        Assert.False(world.Began);
    }

    // ---- Options ----

    [Fact]
    public async Task TheOptions_ListTheRequirementsDispositionsAndTeam()
    {
        await using var host = Host();
        world.Clearance = MedicalClearance.NotCleared;
        world.Documents.RemoveAll(d => d.Id == Assessment);

        var body = await Body(await AsFinalizer(host).GetAsync($"{Base}/{RequestId}/finalize-options"), HttpStatusCode.OK);

        // Not Cleared: the cleared-only certificate isn't required; the assessment is, and is missing.
        var requirement = Assert.Single(body.GetProperty("requirements").EnumerateArray());
        Assert.Equal((StandardDocumentTypes.FitToWorkAssessmentCode, false),
            (requirement.GetProperty("documentType").GetProperty("code").GetString(), requirement.GetProperty("met").GetBoolean()));
        Assert.Equal(["replacement-requested", "reassigned", "contract-withdrawn", "other"],
            body.GetProperty("dispositionReasons").EnumerateArray().Select(r => r.GetProperty("code").GetString()));
        Assert.Equal(("Planning & Deployment", true, 500),
            (body.GetProperty("receivingTeam").GetString(), body.GetProperty("dispositionRequired").GetBoolean(), body.GetProperty("closingNoteMaxLength").GetInt32()));
        Assert.Equal(HttpStatusCode.NotFound, (await AsFinalizer(host).GetAsync($"{Base}/4040/finalize-options")).StatusCode);
    }

    // ---- The in-memory world ----

    /// <summary>One request in Results &amp; Clearance with the certificate and the assessment uploaded as final.</summary>
    private sealed class FinalizeWorld : IRequestFinalizationStore, IRequestFinalizationSession
    {
        private static readonly IReadOnlyList<DispositionReasonView> Reasons =
        [
            new("replacement-requested", "Replacement requested"), new("reassigned", "Reassigned"),
            new("contract-withdrawn", "Contract withdrawn"), new("other", "Other"),
        ];

        private static readonly IReadOnlyList<FinalRequirementFacts> Requirements =
        [
            new(1, null, StandardDocumentTypes.ClearanceCertificateCode, "Medical Clearance Certificate", ClearedOnly: true),
            new(1, null, StandardDocumentTypes.FitToWorkAssessmentCode, "Fit-to-Work Assessment", ClearedOnly: false),
        ];

        private readonly Dictionary<Guid, KeyUse> keys = [];
        private uint version = Version;

        public bool Began { get; private set; }

        public MedicalRequestStage Stage { get; set; } = MedicalRequestStage.ForReview;

        public MedicalClearance Clearance { get; set; } = MedicalClearance.Cleared;

        public List<FinalDocumentState> Documents { get; } =
        [
            new(Certificate, StandardDocumentTypes.ClearanceCertificateCode, DocumentStage.MedicalExamination, LinkedToResults: true),
            new(Assessment, StandardDocumentTypes.FitToWorkAssessmentCode, DocumentStage.ResultsClearance, LinkedToResults: false),
        ];

        public List<(FinalizationRecord Record, OutboxEvent Outbox)> Finalized { get; } = [];

        public FinalizeState State => new(
            RequestId, Stage, version, Client, CrewMemberId, 1, null, Clearance,
            ClearanceRules.NeedsValidity(Clearance) ? new DateOnly(2027, 12, 15) : null, Documents);

        public Task<IRequestFinalizationSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            return Task.FromResult<IRequestFinalizationSession?>(requestId == RequestId ? this : null);
        }

        public Task<FinalizeOptionsData?> OptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(requestId == RequestId ? new FinalizeOptionsData(1, null, Clearance, Requirements, Documents, Reasons, null) : null);

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<IReadOnlyList<FinalRequirementFacts>> RequirementsAsync(CancellationToken cancellationToken) => Task.FromResult(Requirements);

        public Task<bool> IsActiveDispositionAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(Reasons.Any(r => r.Code == code));

        public Task<uint> FinalizeAsync(FinalizationRecord record, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Finalized.Add((record, outbox));
            keys[record.IdempotencyKey] = KeyUse.Finalize;
            Stage = MedicalRequestStage.Completed;
            return Task.FromResult(++version);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
