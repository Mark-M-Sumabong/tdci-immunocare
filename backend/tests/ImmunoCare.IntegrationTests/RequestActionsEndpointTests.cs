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
/// Cancel and Edit's endpoints (medical-request-actions.md, section 3): the real service and permission claims over
/// an in-memory store, each outcome's answer, and the access log. Locking and saving are tested for real in the
/// database tests.
/// </summary>
public sealed class RequestActionsEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Creator = 7;
    private const int MedicalOfficer = 9;
    private const int Stranger = 12;
    private const int RequestId = 2075;
    private const uint Version = 41;

    private readonly ActionWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestActionStore>(_ => world);
            services.AddScoped<IWorkingCalendars>(_ => new ManilaCalendars());
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsCreator(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(Creator, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static HttpClient AsMedicalOfficer(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(MedicalOfficer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove);

    private static HttpRequestMessage Send(HttpMethod method, string action, object body, string? key, int id = RequestId)
    {
        var message = new HttpRequestMessage(method, $"{Base}/{id}/{action}") { Content = JsonContent.Create(body) };
        if (key is not null)
        {
            message.Headers.Add("Idempotency-Key", key);
        }

        return message;
    }

    private static HttpRequestMessage Cancel(object body, string? key, int id = RequestId) => Send(HttpMethod.Post, "cancel", body, key, id);

    private static HttpRequestMessage Edit(object body, string? key, int id = RequestId) => Send(HttpMethod.Put, "details", body, key, id);

    private static DateOnly ManilaToday() =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila")).DateTime);

    private static object Details(uint version = Version, string priority = "Urgent") =>
        new { version, priority, targetCompletionDate = ManilaToday().AddDays(30).ToString("yyyy-MM-dd"), requestingUnitId = 4, deploymentId = 77, remarks = "Bring the old card." };

    private static string NewKey() => Guid.NewGuid().ToString();

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    // ---- Reasons ----

    [Fact]
    public async Task TheReasons_AreListed_ForWhoeverCanOpenTheRequest()
    {
        await using var host = Host();

        var reasons = await Body(await AsCreator(host).GetAsync($"{Base}/{RequestId}/cancel-reasons"), HttpStatusCode.OK);
        var hidden = await AsCreator(host).GetAsync($"{Base}/9999/cancel-reasons");

        Assert.Equal(
            [("duplicate-request", false), ("other", true)],
            reasons.EnumerateArray().Select(r => (r.GetProperty("code").GetString(), r.GetProperty("requiresNote").GetBoolean())));
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
    }

    // ---- Cancel ----

    [Fact]
    public async Task TheCreator_Cancels_AndTheSameKeyReplays()
    {
        await using var host = Host();
        var client = AsCreator(host);
        var key = NewKey();

        var first = await client.SendAsync(Cancel(new { version = Version, reasonCode = "other", note = "Crew changed." }, key));
        var body = await Body(first, HttpStatusCode.OK);
        var replay = await client.SendAsync(Cancel(new { version = Version, reasonCode = "other", note = "Crew changed." }, key));

        Assert.Equal((RequestId, "Cancelled", 42u),
            (body.GetProperty("id").GetInt32(), body.GetProperty("status").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(body.GetRawText(), (await Body(replay, HttpStatusCode.OK)).GetRawText());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        Assert.Equal(("other", "Crew changed.", 1), (world.Cancelled.Single().ReasonCode, world.Cancelled.Single().Note, world.Cancelled.Count));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task AnApprover_Cancels()
    {
        await using var host = Host();

        var response = await AsMedicalOfficer(host).SendAsync(Cancel(new { version = Version, reasonCode = "duplicate-request" }, NewKey()));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(MedicalOfficer, world.Cancelled.Single().CancelledBy);
    }

    [Fact]
    public async Task WithoutAKey_OrWithFieldErrors_ItIs400()
    {
        await using var host = Host();
        var client = AsCreator(host);

        var noKey = await Body(await client.SendAsync(Cancel(new { version = Version, reasonCode = "other" }, null)), HttpStatusCode.BadRequest);
        var noNote = await Body(await client.SendAsync(Cancel(new { version = Version, reasonCode = "other" }, NewKey())), HttpStatusCode.BadRequest);
        var unknown = await Body(await client.SendAsync(Cancel(new { version = Version, reasonCode = "bored" }, NewKey())), HttpStatusCode.BadRequest);
        var empty = await Body(await client.SendAsync(Edit(new { }, NewKey())), HttpStatusCode.BadRequest);

        Assert.Equal(ActionCodes.IdempotencyKey, noKey.GetProperty("code").GetString());
        Assert.True(noNote.GetProperty("errors").TryGetProperty(ActionFields.Note, out _));
        Assert.True(unknown.GetProperty("errors").TryGetProperty(ActionFields.ReasonCode, out _));
        Assert.True(empty.GetProperty("errors").TryGetProperty(MedicalRequestFields.Priority, out _));
        Assert.True(empty.GetProperty("errors").TryGetProperty(ActionFields.Version, out _));
        Assert.Empty(world.Cancelled);
    }

    [Fact]
    public async Task SomeoneWhoMayNotCancel_Gets403_LoggedAsAccessDenied()
    {
        await using var host = Host();
        world.CanOpen = true;
        var stranger = host.CreateClient().SignedInAs(Stranger, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

        var response = await stranger.SendAsync(Cancel(new { version = Version, reasonCode = "duplicate-request" }, NewKey()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.AccessDenied, $"request {RequestId}: cancel refused, not allowed"), (entry.Event, entry.Detail));
        Assert.Empty(world.Cancelled);
    }

    [Fact]
    public async Task WithoutSigningIn_ItIs401()
    {
        await using var host = Host();

        var response = await host.CreateClient().SendAsync(Cancel(new { version = Version, reasonCode = "other" }, NewKey()));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ARequestTheViewerCantOpen_Is404()
    {
        await using var host = Host();

        var cancel = await AsCreator(host).SendAsync(Cancel(new { version = Version, reasonCode = "other", note = "x" }, NewKey(), id: 9999));
        var edit = await AsCreator(host).SendAsync(Edit(Details(), NewKey(), id: 9999));

        Assert.Equal(HttpStatusCode.NotFound, cancel.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, edit.StatusCode);
    }

    [Fact]
    public async Task AStaleVersion_AReusedKey_AndAStartedExamination_Are409()
    {
        await using var host = Host();
        var client = AsCreator(host);

        var stale = await Body(await client.SendAsync(Cancel(new { version = Version - 1, reasonCode = "duplicate-request" }, NewKey())), HttpStatusCode.Conflict);
        var key = NewKey();
        await Body(await client.SendAsync(Edit(Details(), key)), HttpStatusCode.OK);
        var reused = await Body(await client.SendAsync(Cancel(new { version = 42, reasonCode = "duplicate-request" }, key)), HttpStatusCode.Conflict);
        world.SetStage(MedicalRequestStage.InProgress);
        var started = await Body(await client.SendAsync(Cancel(new { version = 42, reasonCode = "duplicate-request" }, NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(ActionCodes.StaleVersion, stale.GetProperty("code").GetString());
        Assert.Equal(ActionCodes.IdempotencyKeyReused, reused.GetProperty("code").GetString());
        Assert.Equal((ActionCodes.WrongStatus, "InProgress"), (started.GetProperty("code").GetString(), started.GetProperty("status").GetString()));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task OnAClosedRequest_CancelAndEdit_Are409RequestClosed_AndEachIsLogged()
    {
        await using var host = Host();
        world.SetStage(MedicalRequestStage.Completed);
        var client = AsCreator(host);

        var cancel = await Body(await client.SendAsync(Cancel(new { version = Version, reasonCode = "duplicate-request" }, NewKey())), HttpStatusCode.Conflict);
        var edit = await Body(await client.SendAsync(Edit(Details(), NewKey())), HttpStatusCode.Conflict);

        Assert.Equal((ClosedRequests.Code, "Completed"), (cancel.GetProperty("code").GetString(), cancel.GetProperty("status").GetString()));
        Assert.Equal(ClosedRequests.Code, edit.GetProperty("code").GetString());
        Assert.Equal(
            [(AccessEvents.ClosedChangeRefused, $"request {RequestId}: cancel refused, request-closed"), (AccessEvents.ClosedChangeRefused, $"request {RequestId}: edit refused, request-closed")],
            Log(host).Entries.Select(e => (e.Event, e.Detail)));
    }

    // ---- Edit ----

    [Fact]
    public async Task TheCreator_Edits_AndGetsTheChangedFields_AlsoOnAReplay()
    {
        await using var host = Host();
        var client = AsCreator(host);
        var key = NewKey();

        var body = await Body(await client.SendAsync(Edit(Details(), key)), HttpStatusCode.OK);
        var replay = await client.SendAsync(Edit(Details(), key));

        Assert.Equal((RequestId, "PendingApproval", 42u),
            (body.GetProperty("id").GetInt32(), body.GetProperty("status").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.Equal(["priority", "remarks"], body.GetProperty("changedFields").EnumerateArray().Select(f => f.GetString()));
        Assert.Equal(body.GetRawText(), (await Body(replay, HttpStatusCode.OK)).GetRawText());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        Assert.Single(world.Edited);
    }

    [Fact]
    public async Task AnApprover_CannotEdit_WithoutTheCreatePermission_ItIsTheFilters403()
    {
        await using var host = Host();

        var response = await AsMedicalOfficer(host).SendAsync(Edit(Details(), NewKey()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(AccessEvents.AccessDenied, Assert.Single(Log(host).Entries).Event);
        Assert.False(world.Began);
    }

    [Fact]
    public async Task SomeoneElseWhoCanCreate_Gets403_LoggedAsAccessDenied()
    {
        await using var host = Host();
        world.CanOpen = true;
        var other = host.CreateClient().SignedInAs(
            MedicalOfficer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsApprove);

        var response = await other.SendAsync(Edit(Details(), NewKey()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal($"request {RequestId}: edit refused, not allowed", Assert.Single(Log(host).Entries).Detail);
        Assert.Empty(world.Edited);
    }

    [Fact]
    public async Task AnApprovedRequest_CannotBeEdited_ItIs409WrongStatus()
    {
        await using var host = Host();
        world.SetStage(MedicalRequestStage.Approved);

        var body = await Body(await AsCreator(host).SendAsync(Edit(Details(), NewKey())), HttpStatusCode.Conflict);

        Assert.Equal((ActionCodes.WrongStatus, "Approved"), (body.GetProperty("code").GetString(), body.GetProperty("status").GetString()));
    }

    // ---- What the Edit dialog starts from ----

    [Fact]
    public async Task TheEditableDetails_AreTheCreators_WithPriorityAsText()
    {
        await using var host = Host();

        var body = await Body(await AsCreator(host).GetAsync($"{Base}/{RequestId}/details"), HttpStatusCode.OK);

        Assert.Equal((RequestId, Version, 458, "Standard", "2026-12-30", 4, 77, "Bring the old card."),
            (body.GetProperty("id").GetInt32(), body.GetProperty("version").GetUInt32(), body.GetProperty("crewMemberId").GetInt32(),
             body.GetProperty("priority").GetString(), body.GetProperty("targetCompletionDate").GetString(),
             body.GetProperty("requestingUnitId").GetInt32(), body.GetProperty("deploymentId").GetInt32(), body.GetProperty("remarks").GetString()));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task TheEditableDetails_AreRefused_AsTheEditIs()
    {
        await using var host = Host();
        world.CanOpen = true;
        var other = host.CreateClient().SignedInAs(
            MedicalOfficer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsApprove);

        var forbidden = await other.GetAsync($"{Base}/{RequestId}/details");
        var filtered = await AsMedicalOfficer(host).GetAsync($"{Base}/{RequestId}/details");
        var missing = await AsCreator(host).GetAsync($"{Base}/9999/details");
        world.SetStage(MedicalRequestStage.Cancelled);
        var closed = await Body(await AsCreator(host).GetAsync($"{Base}/{RequestId}/details"), HttpStatusCode.Conflict);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, filtered.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Equal((ClosedRequests.Code, "Cancelled"), (closed.GetProperty("code").GetString(), closed.GetProperty("status").GetString()));
        // The two 403s are logged; a read of a closed request isn't a refused change.
        Assert.Equal(
            [$"request {RequestId}: edit refused, not allowed", AccessEvents.AccessDenied],
            Log(host).Entries.Select(e => e.Event == AccessEvents.AccessDenied && e.Detail is { } d && d.StartsWith("request") ? d : e.Event));
    }

    /// <summary>
    /// One request pending approval, created by <see cref="Creator"/>. Only the creator or an approver opens it, as
    /// the real store would, unless <see cref="CanOpen"/> says anyone does (to reach the permission check).
    /// </summary>
    private sealed class ActionWorld : IRequestActionStore, IRequestActionSession
    {
        private static readonly IReadOnlyList<string> Changed = [MedicalRequestDetailEdit.Priority, MedicalRequestDetailEdit.Remarks];
        private readonly Dictionary<Guid, KeyUse> keys = [];
        private ActionState request = new(RequestId, MedicalRequestStage.PendingApproval, Version, Creator, Client, 458);

        public bool CanOpen { get; set; }

        public bool Began { get; private set; }

        public List<RequestCancellation> Cancelled { get; } = [];

        public List<RequestDetailsEdit> Edited { get; } = [];

        public ActionState State => request;

        public void SetStage(MedicalRequestStage stage) => request = request with { Stage = stage };

        private bool Opens(int requestId, int viewer, bool canApprove) => requestId == RequestId && (CanOpen || viewer == Creator || canApprove);

        public Task<IRequestActionSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            return Task.FromResult<IRequestActionSession?>(Opens(requestId, viewerUserId, viewerCanApprove) ? this : null);
        }

        public Task<bool> CanOpenAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(Opens(requestId, viewerUserId, viewerCanApprove));

        public Task<IReadOnlyList<CancelReasonView>> CancelReasonsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CancelReasonView>>([new("duplicate-request", "Duplicate request", false), new("other", "Other", true)]);

        public Task<(ActionState State, EditableDetails Details)?> EditableDetailsAsync(
            int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(Opens(requestId, viewerUserId, viewerCanApprove)
                ? (request, new EditableDetails(RequestId, request.Version, 458, MedicalRequestPriority.Standard, new DateOnly(2026, 12, 30), 4, 77, "Bring the old card."))
                : ((ActionState, EditableDetails)?)null);

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<bool> CancelReasonActiveAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(code is "duplicate-request" or "other");

        public Task<IReadOnlyList<string>> EditedFieldsAsync(Guid idempotencyKey, CancellationToken cancellationToken) => Task.FromResult(Changed);

        public Task<(bool UnitAvailable, bool DeploymentMatches)> CheckEditReferencesAsync(int requestingUnitId, int? deploymentId, CancellationToken cancellationToken) =>
            Task.FromResult((true, true));

        public Task<uint> CommitCancelAsync(RequestCancellation cancellation, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Cancelled.Add(cancellation);
            keys[cancellation.IdempotencyKey] = KeyUse.Cancel;
            request = request with { Stage = MedicalRequestStage.Cancelled, Version = request.Version + 1 };
            return Task.FromResult(request.Version);
        }

        public Task<(uint Version, IReadOnlyList<string> ChangedFields)> CommitEditAsync(
            RequestDetailsEdit edit, DateOnly clientToday, Func<IReadOnlyList<string>, OutboxEvent> outbox, CancellationToken cancellationToken)
        {
            Edited.Add(edit);
            outbox(Changed);
            keys[edit.IdempotencyKey] = KeyUse.EditDetails;
            request = request with { Version = request.Version + 1 };
            return Task.FromResult((request.Version, Changed));
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class ManilaCalendars : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));
    }
}
