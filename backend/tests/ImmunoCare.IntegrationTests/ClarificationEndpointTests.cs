using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The clarification endpoints over HTTP (medical-request-actions.md, Part 3, Module C2): permissions, answers, codes and
/// the access log, over services that answer what a test chose. Their rules are unit tested, and the whole is tested for
/// real in the database tests.
/// </summary>
public sealed class ClarificationEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests/1/clarifications";
    private const string View = Permissions.MedicalRequestsView;
    private const string Read = Permissions.MedicalRequestsViewCommunication;
    private const string Approve = Permissions.MedicalRequestsApprove;
    private const string Respond = Permissions.MedicalRequestsRespondClarification;
    private const string Secret = "Quillfeather";

    private readonly Services services = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(s =>
        {
            s.AddScoped<IClarificationQueries>(_ => services);
            s.AddScoped<IClarificationCommands>(_ => services);
            s.AddScoped<IRequestViewHistory>(_ => services);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient As(WebApplicationFactory<Program> host, params string[] permissions) => host.CreateClient().SignedInAs(9, 1, permissions);

    private static HttpClient All(WebApplicationFactory<Program> host) => As(host, View, Read, Approve, Respond);

    private static HttpRequestMessage Request(string method, string path)
    {
        var message = new HttpRequestMessage(new HttpMethod(method), path);
        if (method is "POST" or "PUT")
        {
            message.Content = JsonContent.Create(new { version = 5, reasonCode = "other", message = Secret, recipientUserIds = new[] { 7 }, attachmentIds = new[] { 3 }, crewUpdate = false });
            message.Headers.Add("Idempotency-Key", Guid.NewGuid().ToString());
        }

        return message;
    }

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Theory]
    [InlineData("GET", "/api/approvals/clarifications", 200, new[] { View, Read })]
    [InlineData("GET", "/api/approvals/clarifications/dashboard", 200, new[] { View, Read })]
    [InlineData("GET", Base, 200, new[] { View, Read })]
    [InlineData("GET", Base + "/options", 200, new[] { View, Read, Approve })]
    [InlineData("GET", Base + "/template?reason=other", 200, new[] { View, Read, Approve })]
    [InlineData("PUT", Base + "/draft", 200, new[] { View, Read, Approve })]
    [InlineData("DELETE", Base + "/draft", 204, new[] { View, Read, Approve })]
    [InlineData("POST", Base, 201, new[] { View, Read, Approve })]
    [InlineData("POST", Base + "/4/respond", 200, new[] { View, Read, Respond })]
    [InlineData("POST", Base + "/4/withdraw", 200, new[] { View, Read, Approve })]
    public async Task EveryEndpoint_NeedsASignIn_AndEachOfItsPermissions(string method, string path, int status, string[] needed)
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Request(method, path))).StatusCode);
        foreach (var missing in needed)
        {
            string[] others = [.. Permissions.All.Select(p => p.Code).Where(p => p != missing)];
            Assert.Equal(HttpStatusCode.Forbidden, (await As(host, others).SendAsync(Request(method, path))).StatusCode);
        }

        Assert.Equal(0, services.Calls);
        Assert.Equal(needed.Length, Log(host).Entries.Count(e => e.Event == AccessEvents.AccessDenied));
        Assert.Equal(status, (int)(await As(host, needed).SendAsync(Request(method, path))).StatusCode);
        Assert.Equal(1, services.Calls);
    }

    [Fact]
    public async Task AList_IsLoggedWithItsCrew_AndNotSentWhenThatFails()
    {
        await using var host = Host();

        await Body(await All(host).GetAsync("/api/approvals/clarifications?tab=revised&q=Santos&page=2&pageSize=20"), HttpStatusCode.OK);
        Assert.Equal(("revised", "Santos", 2, 20), (services.Input!.Tab, services.Input.Q, services.Input.Page, services.Input.PageSize));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.RequestsListed, "clarifications"), (entry.Event, entry.Detail));
        Assert.Equal([401], entry.SubjectIds!);

        Log(host).FailWith = new InvalidOperationException("No database.");
        Assert.Equal(HttpStatusCode.InternalServerError, (await All(host).GetAsync("/api/approvals/clarifications")).StatusCode);
        Assert.Equal(HttpStatusCode.InternalServerError, (await All(host).GetAsync(Base)).StatusCode);

        // The figures name nobody, so they need no entry.
        Assert.Equal(HttpStatusCode.OK, (await All(host).GetAsync("/api/approvals/clarifications/dashboard")).StatusCode);
    }

    [Fact]
    public async Task TheRounds_CountAsAView_OncePerVisit_AndAnUnknownRequestIs404()
    {
        await using var host = Host();

        var body = await Body(await All(host).GetAsync(Base), HttpStatusCode.OK);
        Assert.False(body.TryGetProperty("crewMemberId", out _));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.MedicalRequestViewed, "request 1: clarifications"), (entry.Event, entry.Detail));

        services.Viewed = true;
        await All(host).GetAsync(Base);
        Assert.Single(Log(host).Entries);

        Assert.Equal(HttpStatusCode.NotFound, (await All(host).GetAsync("/api/medical-requests/999/clarifications")).StatusCode);
    }

    [Fact]
    public async Task Sending_Answers201_AndTheSameKeyTheSameAnswerMarkedAsReplayed()
    {
        await using var host = Host();

        services.Result = new ClarificationResult(ClarificationOutcome.Done, 4, LooksClinical: true);
        var body = await Body(await All(host).SendAsync(Request("POST", Base)), HttpStatusCode.Created);
        Assert.Equal((4, true), (body.GetProperty("id").GetInt32(), body.GetProperty("looksClinical").GetBoolean()));
        Assert.Equal((5u, "other", Secret), (services.Sent!.Version, services.Sent.ReasonCode, services.Sent.Message));

        services.Result = new ClarificationResult(ClarificationOutcome.Replayed, 4);
        var again = await All(host).SendAsync(Request("POST", Base));
        Assert.Equal((HttpStatusCode.OK, "true"), (again.StatusCode, again.Headers.GetValues("Idempotent-Replayed").Single()));
        Assert.Empty(Log(host).Entries);
    }

    [Theory]
    [InlineData(ClarificationCodes.Open)]
    [InlineData(ClarificationCodes.Limit)]
    [InlineData(ClarificationCodes.NotOpen)]
    [InlineData(ClarificationCodes.AlreadyDecided)]
    [InlineData(ClarificationCodes.NotPendingApproval)]
    [InlineData(ClarificationCodes.StaleVersion)]
    [InlineData(ClosedRequests.Code)]
    public async Task AConflict_Is409_WithItsCode_AndOnlyAClosedRequestIsLogged(string code)
    {
        await using var host = Host();
        services.Result = new ClarificationResult(
            ClarificationOutcome.Conflict,
            Code: code,
            Decision: code == ClarificationCodes.AlreadyDecided ? new RequestDecisionFact(true, DateTimeOffset.UnixEpoch, 3, "Test Officer") : null,
            SuggestEscalation: code == ClarificationCodes.Limit);

        var body = await Body(await All(host).SendAsync(Request("POST", Base)), HttpStatusCode.Conflict);

        Assert.Equal(code, body.GetProperty("code").GetString());
        Assert.NotEqual("Conflict", body.GetProperty("title").GetString());
        Assert.Equal(code == ClarificationCodes.AlreadyDecided, body.TryGetProperty("decidedBy", out var by) && by.GetString() == "Test Officer");
        Assert.Equal(code == ClarificationCodes.Limit, body.TryGetProperty("suggestEscalation", out _));
        Assert.Equal(code == ClosedRequests.Code ? [AccessEvents.ClosedChangeRefused] : [], Log(host).Entries.Select(e => e.Event));
    }

    [Theory]
    [InlineData(ClarificationCodes.OwnRequest)]
    [InlineData(ClarificationCodes.NotRecipient)]
    public async Task ARefusal_Is403_WithItsCode_AndLoggedWithoutTheText_EvenWhenTheLogFails(string code)
    {
        await using var host = Host();
        services.Result = new ClarificationResult(ClarificationOutcome.NotAllowed, Code: code, Refusal: $"request 1: refused, {code}");

        var body = await Body(await All(host).SendAsync(Request("POST", Base + "/4/respond")), HttpStatusCode.Forbidden);
        Assert.Equal(code, body.GetProperty("code").GetString());
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.AccessDenied, $"request 1: refused, {code}"), (entry.Event, entry.Detail));

        Log(host).FailWith = new InvalidOperationException("No database.");
        Assert.Equal(HttpStatusCode.Forbidden, (await All(host).SendAsync(Request("POST", Base + "/4/respond"))).StatusCode);
    }

    [Fact]
    public async Task BadInput_Is400WithItsFields_AndAPermissionMissingInTheBodyIs403()
    {
        await using var host = Host();
        services.Result = new ClarificationResult(
            ClarificationOutcome.Invalid, Code: ClarificationCodes.NoRecipients, Errors: new Dictionary<string, string[]> { ["recipientUserIds"] = ["Choose someone."] });
        var body = await Body(await All(host).SendAsync(Request("POST", Base)), HttpStatusCode.BadRequest);
        Assert.Equal((ClarificationCodes.NoRecipients, "Choose someone."),
            (body.GetProperty("code").GetString(), body.GetProperty("errors").GetProperty("recipientUserIds")[0].GetString()));

        // crewUpdate needs a permission of its own.
        services.Result = new ClarificationResult(ClarificationOutcome.Refused, MissingPermission: Permissions.MedicalRequestsSendExternalUpdate);
        Assert.Equal(HttpStatusCode.Forbidden, (await All(host).SendAsync(Request("POST", Base))).StatusCode);
        Assert.Contains(Permissions.MedicalRequestsSendExternalUpdate, Assert.Single(Log(host).Entries).Detail);

        services.Result = new ClarificationResult(ClarificationOutcome.NotFound);
        Assert.Equal(HttpStatusCode.NotFound, (await All(host).SendAsync(Request("POST", Base))).StatusCode);
    }

    /// <summary>Answers what the test chose, and remembers what it was asked.</summary>
    private sealed class Services : IClarificationQueries, IClarificationCommands, IRequestViewHistory
    {
        public int Calls { get; private set; }
        public bool Viewed { get; set; }
        public ApprovalsListInput? Input { get; private set; }
        public SendClarificationInput? Sent { get; private set; }
        public ClarificationResult Result { get; set; } = new(ClarificationOutcome.Done, 4);

        private Task<T> Called<T>(T value)
        {
            Calls++;
            return Task.FromResult(value);
        }

        public Task<ClarificationsListAnswer> ListAsync(ApprovalsListInput input, CancellationToken cancellationToken)
        {
            Input = input;
            return Called(new ClarificationsListAnswer(
                new ClarificationsListView([], new ClarificationsCounts(0, 0, 0), 0, 1, 10), CrewMemberIds: [401], Detail: "clarifications"));
        }

        public Task<ClarificationsDashboardView?> DashboardAsync(bool fresh, CancellationToken cancellationToken) =>
            Called<ClarificationsDashboardView?>(new ClarificationsDashboardView(0, null, 0, 540, null, 0, DateTimeOffset.UnixEpoch));

        public Task<RequestClarificationsView?> OfRequestAsync(int requestId, CancellationToken cancellationToken) =>
            Called(requestId == 1 ? new RequestClarificationsView(1, [], 3, true, null, false, 401) : null);

        public Task<ClarificationAnswer<ClarificationOptionsView>> OptionsAsync(int requestId, CancellationToken cancellationToken) =>
            Called(new ClarificationAnswer<ClarificationOptionsView>(new ClarificationOptionsView(
                1, 5, [], [], 500, 5, 9, 9, DateTimeOffset.UnixEpoch, new DateOnly(2027, 1, 1), 3, 1, 3, null, false, null, 401)));

        public Task<ClarificationAnswer<ClarificationTemplateView>> TemplateAsync(int requestId, string? reasonCode, CancellationToken cancellationToken) =>
            Called(new ClarificationAnswer<ClarificationTemplateView>(new ClarificationTemplateView("Please confirm.")));

        public Task<ClarificationResult> SaveDraftAsync(int requestId, ClarificationDraftInput input, CancellationToken cancellationToken) => Called(Result);

        public Task<ClarificationResult> DiscardDraftAsync(int requestId, CancellationToken cancellationToken) => Called(Result);

        public Task<ClarificationResult> SendAsync(int requestId, SendClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken)
        {
            Sent = input;
            return Called(Result);
        }

        public Task<ClarificationResult> RespondAsync(
            int requestId, int clarificationId, RespondClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken) => Called(Result);

        public Task<ClarificationResult> WithdrawAsync(
            int requestId, int clarificationId, WithdrawClarificationInput input, string? idempotencyKey, CancellationToken cancellationToken) => Called(Result);

        public Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken) => Task.FromResult(Viewed);
    }
}
