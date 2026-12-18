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
/// The approval decision's endpoints (medical-request-detail.md, section 9.3): the real service and permission
/// claims over an in-memory store, each outcome's answer, and the access log. Locking and saving are tested for real
/// in the database tests.
/// </summary>
public sealed class RequestDecisionEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Requester = 7;
    private const int MedicalOfficer = 9;
    private const int RequestId = 1950;
    private const uint Version = 41;

    private readonly DecisionWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IRequestDecisionStore>(_ => world)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsMedicalOfficer(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(MedicalOfficer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove);

    /// <summary>The submitter, who also holds the approve permission.</summary>
    private static HttpClient AsSubmitter(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsApprove);

    private static HttpRequestMessage Post(string action, object body, string? key = null, int id = RequestId)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{id}/{action}") { Content = JsonContent.Create(body) };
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

    [Fact]
    public async Task AnApprover_Approves_AndTheSameKeyReplays()
    {
        await using var host = Host();
        var client = AsMedicalOfficer(host);
        var key = NewKey();

        var first = await client.SendAsync(Post("approve", new { version = Version, note = "Fit to proceed." }, key));
        var body = await Body(first, HttpStatusCode.OK);
        var replay = await client.SendAsync(Post("approve", new { version = Version }, key));

        Assert.Equal((RequestId, "Approved", 42u),
            (body.GetProperty("id").GetInt32(), body.GetProperty("status").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(body.GetRawText(), (await Body(replay, HttpStatusCode.OK)).GetRawText());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        Assert.Equal(("Fit to proceed.", 1), (world.Committed.Single().Text, world.Committed.Count));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task AnApprover_Rejects_WithAReason()
    {
        await using var host = Host();

        var body = await Body(
            await AsMedicalOfficer(host).SendAsync(Post("reject", new { version = Version, reason = "Wrong purpose." }, NewKey())),
            HttpStatusCode.OK);

        Assert.Equal("Rejected", body.GetProperty("status").GetString());
        Assert.Equal((RequestDecision.Reject, "Wrong purpose."), (world.Committed.Single().Decision, world.Committed.Single().Text));
    }

    [Fact]
    public async Task WithoutAKey_OrWithFieldErrors_ItIs400()
    {
        await using var host = Host();
        var client = AsMedicalOfficer(host);

        var noKey = await Body(await client.SendAsync(Post("approve", new { version = Version })), HttpStatusCode.BadRequest);
        var badKey = await Body(await client.SendAsync(Post("approve", new { version = Version }, "not-a-uuid")), HttpStatusCode.BadRequest);
        var noReason = await Body(await client.SendAsync(Post("reject", new { version = Version, reason = " " }, NewKey())), HttpStatusCode.BadRequest);
        var longNote = await Body(
            await client.SendAsync(Post("approve", new { version = Version, note = new string('x', 501) }, NewKey())), HttpStatusCode.BadRequest);
        var noVersion = await Body(await client.SendAsync(Post("approve", new { }, NewKey())), HttpStatusCode.BadRequest);

        Assert.Equal(DecisionCodes.IdempotencyKey, noKey.GetProperty("code").GetString());
        Assert.Equal(DecisionCodes.IdempotencyKey, badKey.GetProperty("code").GetString());
        Assert.True(noReason.GetProperty("errors").TryGetProperty(DecisionFields.Reason, out _));
        Assert.True(longNote.GetProperty("errors").TryGetProperty(DecisionFields.Note, out _));
        Assert.True(noVersion.GetProperty("errors").TryGetProperty(DecisionFields.Version, out _));
        Assert.Empty(world.Committed);
    }

    [Fact]
    public async Task WithoutTheApprovePermission_ItIs403_LoggedByTheFilter()
    {
        await using var host = Host();
        var requester = host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

        var response = await requester.SendAsync(Post("approve", new { version = Version }, NewKey()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(AccessEvents.AccessDenied, Assert.Single(Log(host).Entries).Event);
        Assert.False(world.Began);
    }

    [Fact]
    public async Task WithoutSigningIn_ItIs401()
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Post("approve", new { version = Version }, NewKey()))).StatusCode);
    }

    [Fact]
    public async Task TheSubmitter_Gets403OwnRequest_LoggedAsAccessDenied()
    {
        await using var host = Host();

        var body = await Body(await AsSubmitter(host).SendAsync(Post("approve", new { version = Version }, NewKey())), HttpStatusCode.Forbidden);

        Assert.Equal(DecisionCodes.OwnRequest, body.GetProperty("code").GetString());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.AccessDenied, $"request {RequestId}: approve refused, own-request"), (entry.Event, entry.Detail));
        Assert.Empty(world.Committed);
    }

    [Fact]
    public async Task ARequestTheViewerCantOpen_Is404()
    {
        await using var host = Host();

        var response = await AsMedicalOfficer(host).SendAsync(Post("approve", new { version = Version }, NewKey(), id: 9999));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task ADecidedRequest_AStaleVersion_AndAReusedKey_Are409()
    {
        await using var host = Host();
        var client = AsMedicalOfficer(host);

        var stale = await Body(await client.SendAsync(Post("approve", new { version = Version - 1 }, NewKey())), HttpStatusCode.Conflict);
        var key = NewKey();
        await Body(await client.SendAsync(Post("approve", new { version = Version }, key)), HttpStatusCode.OK);
        var reused = await Body(await client.SendAsync(Post("reject", new { version = Version, reason = "No." }, key)), HttpStatusCode.Conflict);
        var decided = await Body(await client.SendAsync(Post("reject", new { version = 42, reason = "No." }, NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(DecisionCodes.StaleVersion, stale.GetProperty("code").GetString());
        Assert.Equal(DecisionCodes.IdempotencyKeyReused, reused.GetProperty("code").GetString());
        Assert.Equal((DecisionCodes.NotPendingApproval, "Approved"),
            (decided.GetProperty("code").GetString(), decided.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task OnAClosedRequest_ApproveAndReject_Are409RequestClosed_AndEachIsLogged()
    {
        await using var host = Host();
        var client = AsMedicalOfficer(host);
        world.SetStage(MedicalRequestStage.Completed);

        var answers = new List<JsonElement>();
        answers.Add(await Body(await client.SendAsync(Post("approve", new { version = Version }, NewKey())), HttpStatusCode.Conflict));
        answers.Add(await Body(await client.SendAsync(Post("reject", new { version = Version, reason = "Wrong purpose." }, NewKey())), HttpStatusCode.Conflict));

        Assert.All(answers, body => Assert.Equal((ClosedRequests.Code, "Completed"), (body.GetProperty("code").GetString(), body.GetProperty("status").GetString())));
        Assert.Equal(
            [(AccessEvents.ClosedChangeRefused, $"request {RequestId}: approve refused, request-closed"), (AccessEvents.ClosedChangeRefused, $"request {RequestId}: reject refused, request-closed")],
            Log(host).Entries.Select(e => (e.Event, e.Detail)));
    }

    /// <summary>One request pending approval, submitted by <see cref="Requester"/>; decisions change it as the real store would.</summary>
    private sealed class DecisionWorld : IRequestDecisionStore, IRequestDecisionSession
    {
        private readonly Dictionary<Guid, MedicalRequestStage> keys = [];
        private DecisionState request = new(RequestId, MedicalRequestStage.PendingApproval, Version, Requester, Client, 458);

        public bool Began { get; private set; }

        public List<DecisionDetails> Committed { get; } = [];

        public DecisionState State => request;

        public void SetStage(MedicalRequestStage stage) => request = request with { Stage = stage };

        public Task<IRequestDecisionSession?> BeginAsync(int requestId, int viewerUserId, CancellationToken cancellationToken)
        {
            Began = true;
            return Task.FromResult<IRequestDecisionSession?>(requestId == RequestId ? this : null);
        }

        public Task<MedicalRequestStage?> StatusDecidedByAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(keys.TryGetValue(idempotencyKey, out var status) ? status : (MedicalRequestStage?)null);

        public IReadOnlyList<UnverifiedRequirement> Unverified { get; set; } = [];

        public Task<IReadOnlyList<UnverifiedRequirement>> UnverifiedDocumentsAsync(CancellationToken cancellationToken) => Task.FromResult(Unverified);

        public Task<uint> CommitAsync(DecisionDetails details, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            var status = details.Decision == RequestDecision.Approve ? MedicalRequestStage.Approved : MedicalRequestStage.Rejected;
            Committed.Add(details);
            keys[details.IdempotencyKey] = status;
            request = request with { Stage = status, Version = request.Version + 1 };
            return Task.FromResult(request.Version);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
