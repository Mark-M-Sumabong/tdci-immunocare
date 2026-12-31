using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Api.Hosting;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Deployment clearances over HTTP (crew-medical-records.md, module D1): permissions, answers, the access log and the limit
/// on verification tries, with a scripted service; and the PDF. The commands themselves are tested in the database tests.
/// </summary>
public sealed class DeploymentClearanceEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/crew-medical-records";
    private static readonly string[] Author = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsCreateClearance];
    private static readonly string[] Officer = [Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsApproveClearance];
    private static readonly string[] Everything = [.. Permissions.All.Select(p => p.Code)];
    private static readonly DateOnly Day = new(2026, 12, 29);

    private static readonly DeploymentClearanceResult Seen = new(RecordDraftOutcome.Done, 8, 12, View: new DeploymentClearanceView(
        12, 7, "issued", "valid", "Demo Maritime", new DraftCrewView(8, "CRW-00815", "Aquino, Alvin", "Oiler", null), null, "other", "MV Test", "Oiler", Day, null, Day, Day, true, null, null,
        null, null, "Ana", DateTimeOffset.UnixEpoch, null, "DCL-2026-000001", null, null, null, null, null, null, new ClearanceActions(false, false, false, false, false, false, false, false)));

    private readonly Script script = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services => services.AddScoped<IDeploymentClearances>(_ => script)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Client(WebApplicationFactory<Program> host, string[]? permissions = null, int userId = 7) =>
        host.CreateClient().SignedInAs(userId, 1, permissions ?? Everything);

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    public static TheoryData<string, string, string[]> Endpoints => new()
    {
        { "GET", "/8/clearance-readiness", Author },
        { "POST", "/8/deployment-clearances", Author },
        { "PATCH", "/deployment-clearances/12", Author },
        { "POST", "/deployment-clearances/12/submit", Author },
        { "POST", "/deployment-clearances/12/notify", Author },
        { "POST", "/deployment-clearances/12/approve", Officer },
        { "POST", "/deployment-clearances/12/reject", Officer },
        { "GET", "/deployment-clearances/approvals", Officer },
        { "GET", "/deployment-clearances/12", [Permissions.CrewRecordsView] },
        { "POST", "/deployment-clearances/12/withdraw", [Permissions.CrewRecordsView] },
        { "POST", "/deployment-clearances/12/revoke", [Permissions.CrewRecordsView, Permissions.CrewRecordsRevokeClearance] },
        { "POST", "/verify", [Permissions.CrewRecordsVerifyClearance] },
        { "GET", "/deployment-clearances/12/verification", [Permissions.CrewRecordsVerifyClearance] },
    };

    [Theory]
    [MemberData(nameof(Endpoints))]
    public async Task EveryEndpoint_NeedsItsPermissions_AndLogsTheRefusal(string method, string path, string[] needed)
    {
        await using var host = Host();
        HttpRequestMessage Request() => new(new HttpMethod(method), Base + path) { Content = method is "GET" ? null : JsonContent.Create(new { }) };

        Assert.Equal(HttpStatusCode.Unauthorized, (await host.CreateClient().SendAsync(Request())).StatusCode);
        foreach (var missing in needed)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await Client(host, [.. Everything.Where(p => p != missing)]).SendAsync(Request())).StatusCode);
        }

        Assert.Equal(0, script.Calls);
        Assert.Equal(needed.Length, Log(host).Entries.Count(e => e.Event == AccessEvents.AccessDenied));
        await Client(host, needed).SendAsync(Request());
        Assert.Equal(1, script.Calls);
    }

    /// <summary>Two permissions, or three, lead to these.</summary>
    [Fact]
    public async Task IssuingAndTheDocument_NeedOneOfTheClearancePermissions()
    {
        await using var host = Host();
        string[] keys = [Permissions.CrewRecordsCreateClearance, Permissions.CrewRecordsApproveClearance, Permissions.CrewRecordsRevokeClearance];
        string[] none = [.. Everything.Except(keys)];
        async Task<HttpStatusCode> Pdf(params string[] permissions) => (await Client(host, permissions).GetAsync($"{Base}/deployment-clearances/12.pdf")).StatusCode;
        async Task<HttpStatusCode> Issue(params string[] permissions) => (await Client(host, permissions).PostAsJsonAsync($"{Base}/deployment-clearances/12/issue", new { version = 1 })).StatusCode;

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (await Pdf(none), await Issue(none)));
        Assert.All(keys, key => Assert.Equal(HttpStatusCode.NotFound, Pdf(Permissions.CrewRecordsView, key).Result));
        Assert.Equal(HttpStatusCode.Forbidden, await Issue([.. none, Permissions.CrewRecordsRevokeClearance]));
        Assert.Equal(HttpStatusCode.NotFound, await Issue(Permissions.CrewRecordsView, Permissions.CrewRecordsApproveClearance));
    }

    [Fact]
    public async Task WhatIsShownOrDone_IsLogged_AndWhatTheViewerMayNotReadIsLeftOut()
    {
        await using var host = Host();
        script.Next = Seen;
        var view = await Body(await Client(host).GetAsync($"{Base}/deployment-clearances/12"));
        Assert.All(new[] { "restrictions", "verificationCode" }, field => Assert.False(view.TryGetProperty(field, out _)));
        Assert.True(view.GetProperty("withRestrictions").GetBoolean());

        script.Next = Seen with { ClinicalContent = true };
        await Body(await Client(host).PostAsJsonAsync($"{Base}/deployment-clearances/12/issue", new { version = 7 }));
        Assert.Equal(new ClearanceVersionInput(7), script.Input);
        await Body(await Client(host).PostAsJsonAsync($"{Base}/deployment-clearances/12/revoke", new { version = 7, reasonCode = "other", note = "Secret" }));
        Assert.Equal(new ClearanceDecisionInput(7, "other", "Secret"), script.Input);

        script.Next = new DeploymentClearanceResult(RecordDraftOutcome.Done, 8, 12, File: new SummaryFile("DCL-2026-000001.pdf", [1, 2, 3], false));
        var file = await Client(host).GetAsync($"{Base}/deployment-clearances/12.pdf");
        Assert.Equal([1, 2, 3], await file.Content.ReadAsByteArrayAsync());
        Assert.Equal(("application/pdf", "attachment", true), (file.Content.Headers.ContentType!.MediaType, file.Content.Headers.ContentDisposition!.DispositionType, file.Headers.CacheControl!.NoStore));

        Assert.Equal(
        [
            "deployment-clearance.viewed: deployment clearance 12, status level", "deployment-clearance.issued: deployment clearance 12",
            "deployment-clearance.viewed: deployment clearance 12, clinical", "deployment-clearance.downloaded: deployment clearance 12",
        ], Log(host).Entries.Select(e => $"{e.Event}: {e.Detail}"));
        Assert.All(Log(host).Entries, e => Assert.Equal(8, Assert.Single(e.SubjectIds!)));
    }

    [Fact]
    public async Task AVerification_IsLoggedEitherWay_WithoutWhatWasTyped_AndLimitedPerUser()
    {
        await using var host = Host();
        async Task<HttpResponseMessage> Verify(int userId = 7) =>
            await Client(host, [Permissions.CrewRecordsVerifyClearance], userId).PostAsJsonAsync($"{Base}/verify", new { number = "DCL-2026-000001", code = "TYPED-CODE" });

        script.Next = new DeploymentClearanceResult(RecordDraftOutcome.Done, 8, 12, Verification: new VerificationView(
            "clearance", "DCL-2026-000001", "revoked", "CRW-00815", "Aquino, Alvin", "MV Test", Day, Day, DateTimeOffset.UnixEpoch));
        Assert.Equal("revoked", (await Body(await Verify())).GetProperty("validity").GetString());
        Assert.Equal(new ClearanceVerifyInput("DCL-2026-000001", "TYPED-CODE"), script.Input);
        script.Next = DeploymentClearanceResult.NotFound;
        for (var i = 1; i < VerifyAttempts.PerMinute; i++)
        {
            await Body(await Verify(), HttpStatusCode.NotFound);
        }

        var refused = await Verify();
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(1), refused.Headers.RetryAfter!.Delta);
        Assert.Equal(VerifyAttempts.PerMinute, script.Calls);
        await Body(await Verify(userId: 9), HttpStatusCode.NotFound);

        var log = Log(host).Entries.Select(e => $"{e.Event}: {e.Detail}").ToList();
        Assert.Equal("deployment-clearance.verified: deployment clearance 12: revoked", log[0]);
        Assert.Equal(["deployment-clearance.verify-failed: no match", "deployment-clearance.verify-failed: too many tries"], log.Skip(1).Distinct());
        Assert.DoesNotContain(log, line => line.Contains("TYPED", StringComparison.Ordinal) || line.Contains("DCL", StringComparison.Ordinal));
    }

    [Fact]
    public async Task EveryOtherOutcome_HasItsAnswer()
    {
        await using var host = Host();
        async Task<JsonElement> Submit(DeploymentClearanceResult next, HttpStatusCode status)
        {
            script.Next = next;
            return await Body(await Client(host).PostAsJsonAsync($"{Base}/deployment-clearances/12/submit", new { version = 1 }), status);
        }

        foreach (var code in new[]
        {
            ClearanceCodes.StaleVersion, ClearanceCodes.Open, ClearanceCodes.NotReady, ClearanceCodes.ValidUntilTooLate, ClearanceCodes.ApproverNotAvailable, ClearanceCodes.Closed,
            ClearanceCodes.NotApproved, ClearanceCodes.AlreadyIssued, ClearanceCodes.AlreadyNotified, ClearanceCodes.NotValid, ClearanceCodes.FileUnavailable, ApprovalEngine.NoPolicy,
        })
        {
            Assert.Equal(code, (await Submit(new(RecordDraftOutcome.Conflict, 8, 12, code), HttpStatusCode.Conflict)).GetProperty("code").GetString());
        }

        var invalid = await Submit(new(RecordDraftOutcome.Invalid, 8, 12, Errors: new Dictionary<string, string[]> { ["vessel"] = ["Enter it."] }), HttpStatusCode.BadRequest);
        Assert.Equal("Enter it.", invalid.GetProperty("errors").GetProperty("vessel")[0].GetString());
        await Submit(DeploymentClearanceResult.NotFound, HttpStatusCode.NotFound);
        Assert.Empty(Log(host).Entries);

        await Submit(new(RecordDraftOutcome.NotAuthor, 8, 12), HttpStatusCode.NotFound);
        foreach (var code in new[] { ClearanceCodes.OwnRequest, ClearanceCodes.NotApprover, ClearanceCodes.NotYours })
        {
            Assert.Equal(code, (await Submit(new(RecordDraftOutcome.Refused, 8, 12, code), HttpStatusCode.Forbidden)).GetProperty("code").GetString());
        }

        Assert.Equal(4, Log(host).Entries.Count(e => e.Event == AccessEvents.CrewRecordRefused));
    }

    // ---- The document ----

    private static readonly ClearanceDocument Document = new(
        "Demo Maritime", "DCL-2031-000001", "ABCDEFGH12345678", "Peña, Åsa", "CRW-00815", "Oiler", "MV Test", "Vessel Transfer", new DateOnly(2031, 6, 26), false,
        new DateOnly(2031, 6, 16), new DateOnly(2031, 12, 16), new ClearanceSignatory("Omar Officer", "Company Medical Officer"),
        new DateTimeOffset(2031, 6, 16, 9, 30, 0, TimeSpan.FromHours(8)), new DateTimeOffset(2031, 6, 16, 10, 0, 0, TimeSpan.FromHours(8)));

    private string Text(ClearanceDocument document) => PdfText.Of(factory.Services.GetRequiredService<IClearancePdfWriter>().Write(document));

    [Fact]
    public void ThePdf_SaysWhoApprovedIt_AndThatThereAreRestrictions_ButNotWhich()
    {
        var text = Text(Document);
        foreach (var words in new[]
        {
            "Deployment Medical Clearance", "DCL-2031-000001", "ABCD-EFGH-1234-5678", "Peña, Åsa", "CRW-00815", "MV Test", "26 Jun 2031", "16 Dec 2031", "Cleared for deployment",
            "Approved electronically by Omar Officer, Company Medical Officer on 16 Jun 2031, 09:30.",
        })
        {
            Assert.Contains(words, text, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("restrictions", text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Cleared with restrictions", Text(Document with { WithRestrictions = true }), StringComparison.Ordinal);
        foreach (var claim in new[] { "authenticity", "complies", "compliant with", "certified" })
        {
            Assert.DoesNotContain(claim, text, StringComparison.OrdinalIgnoreCase);
        }

        // Its writer isn't even given the restrictions.
        Assert.DoesNotContain(typeof(ClearanceDocument).GetProperties(), p => p.Name == nameof(DeploymentClearance.Restrictions));
    }

    /// <summary>Answers what the test says, and keeps what it was given.</summary>
    private sealed class Script : IDeploymentClearances
    {
        public DeploymentClearanceResult Next { get; set; } = DeploymentClearanceResult.NotFound;

        public int Calls { get; private set; }

        public object? Input { get; private set; }

        private Task<DeploymentClearanceResult> Answer(object? input = null)
        {
            (Calls, Input) = (Calls + 1, input);
            return Task.FromResult(Next);
        }

        public Task<DeploymentClearanceResult> ReadinessAsync(int crewId, CancellationToken cancellationToken) => Answer();

        public Task<DeploymentClearanceResult> StartAsync(int crewId, ClearanceInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> GetAsync(int id, CancellationToken cancellationToken) => Answer();

        public Task<DeploymentClearanceResult> SaveAsync(int id, ClearanceInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> SubmitAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> WithdrawAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> ApproveAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> RejectAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> IssueAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> RevokeAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> NotifyAsync(int id, CancellationToken cancellationToken) => Answer();

        public Task<DeploymentClearanceResult> FileAsync(int id, CancellationToken cancellationToken) => Answer();

        public async Task<ClearanceApprovalsView?> ApprovalsAsync(bool decided, CancellationToken cancellationToken)
        {
            await Answer(decided);
            return new ClearanceApprovalsView(0, []);
        }

        public async Task<ClearanceReasonsView> ReasonsAsync(CancellationToken cancellationToken)
        {
            await Answer();
            return new ClearanceReasonsView([], []);
        }

        public Task<DeploymentClearanceResult> VerifyAsync(ClearanceVerifyInput input, CancellationToken cancellationToken) => Answer(input);

        public Task<DeploymentClearanceResult> VerificationAsync(int id, CancellationToken cancellationToken) => Answer();
    }
}
