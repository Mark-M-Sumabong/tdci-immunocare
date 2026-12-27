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
/// The Results &amp; Clearance endpoints (medical-request-detail.md, section 12.3): the real service and permission
/// claims over an in-memory store, each outcome's answer, the idempotency header and the access log. Locking and saving
/// are tested for real in the database tests.
/// </summary>
public sealed class ResultsEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Clinician = 14;
    private const int Requester = 7;
    private const int RequestId = 1961;
    private const uint Version = 51;
    private const int Report = 501;
    private const int Certificate = 502;
    private const string Restrictions = "No work at heights.";

    private readonly ResultsWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IRequestResultsStore>(_ => world)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsClinician(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Clinician, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsRecordResults);

    private static HttpClient AsCorrector(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Clinician, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsRecordResults,
            Permissions.MedicalRequestsViewClinicalDocuments);

    private static HttpClient AsViewer(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static HttpRequestMessage Post(string action, object body, string? key = null)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"{Base}/{RequestId}/{action}") { Content = JsonContent.Create(body) };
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

    private static object Restricted(uint version = Version) => new
    {
        version,
        procedures = new[] { new { id = 101, resultCode = "abnormal", resultStatus = "Flagged" } },
        medicalResult = "FitWithRestrictions",
        clearance = "ConditionallyCleared",
        restrictionSummary = Restrictions,
        releasedAt = DateTimeOffset.UtcNow.AddHours(-1),
        validUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(12)),
        documentIds = new[] { Report, Certificate },
    };

    // ---- Record Results ----

    [Fact]
    public async Task AClinician_RecordsTheResults_AndTheSameKeyReplays_WithNothingLogged()
    {
        await using var host = Host();
        var client = AsClinician(host);
        var key = NewKey();

        var first = await client.SendAsync(Post("results", Restricted(), key));
        var body = await Body(first, HttpStatusCode.OK);
        var replay = await client.SendAsync(Post("results", Restricted(), key));

        Assert.Equal((RequestId, "ForReview", Version + 1),
            (body.GetProperty("id").GetInt32(), body.GetProperty("status").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(body.GetRawText(), (await Body(replay, HttpStatusCode.OK)).GetRawText());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        var recorded = Assert.Single(world.Recorded);
        Assert.Equal((Clinician, Restrictions), (recorded.RecordedBy, recorded.RestrictionSummary));
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WithoutAKey_OrBreakingARule_ItIs400_WithTheField()
    {
        await using var host = Host();
        var client = AsClinician(host);

        var noKey = await Body(await client.SendAsync(Post("results", Restricted())), HttpStatusCode.BadRequest);
        var noSummary = await Body(
            await client.SendAsync(Post("results", new
            {
                version = Version,
                procedures = new[] { new { id = 101, resultCode = "abnormal", resultStatus = "Flagged" } },
                medicalResult = "FitWithRestrictions",
                clearance = "Cleared",
                releasedAt = DateTimeOffset.UtcNow.AddHours(-1),
                validUntil = DateOnly.FromDateTime(DateTime.UtcNow.AddMonths(12)),
                documentIds = new[] { Report, Certificate },
            }, NewKey())),
            HttpStatusCode.BadRequest);

        Assert.Equal(SchedulingCodes.IdempotencyKey, Code(noKey));
        var errors = noSummary.GetProperty("errors");
        Assert.True(errors.TryGetProperty(ResultsFields.Clearance, out _));
        Assert.True(errors.TryGetProperty(ResultsFields.RestrictionSummary, out _));
        Assert.Empty(world.Recorded);
    }

    [Fact]
    public async Task WithAnUnfinishedTest_ItIs409_AndTheRefusalIsLogged_WithIdsAndCodesOnly()
    {
        await using var host = Host();
        world.Unfinished = true;

        var body = await Body(await AsClinician(host).SendAsync(Post("results", Restricted(), NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(ResultsCodes.TestsUnfinished, Code(body));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ResultsRefused, $"request {RequestId}: results refused, tests-unfinished"), (entry.Event, entry.Detail));
        Assert.Empty(world.Recorded);
    }

    [Fact]
    public async Task AStaleVersion_AnotherRequestsDocument_AndAnUnknownRequest_AreAnsweredAsSuch()
    {
        await using var host = Host();
        var client = AsClinician(host);

        var stale = await Body(await client.SendAsync(Post("results", Restricted(Version - 1), NewKey())), HttpStatusCode.Conflict);
        var foreign = await Body(await client.SendAsync(Post("results", new
        {
            version = Version,
            procedures = new[] { new { id = 101, resultCode = "abnormal", resultStatus = "Flagged" } },
            medicalResult = "Unfit",
            clearance = "NotCleared",
            releasedAt = DateTimeOffset.UtcNow.AddHours(-1),
            documentIds = new[] { Report, 999 },
        }, NewKey())), HttpStatusCode.Conflict);
        var unknown = await client.SendAsync(new HttpRequestMessage(HttpMethod.Post, $"{Base}/4040/results")
        {
            Content = JsonContent.Create(Restricted()),
            Headers = { { "Idempotency-Key", NewKey() } },
        });

        Assert.Equal(SchedulingCodes.StaleVersion, Code(stale));
        Assert.Equal(ResultsCodes.DocumentNotOnRequest, Code(foreign));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Empty(world.Recorded);
    }

    [Theory]
    [InlineData("results")]
    [InlineData("results/corrections")]
    public async Task WithoutRecordResults_ItIs403_LoggedByTheFilter(string action)
    {
        await using var host = Host();

        var response = await AsViewer(host).SendAsync(Post(action, Restricted(), NewKey()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(AccessEvents.AccessDenied, Assert.Single(Log(host).Entries).Event);
        Assert.False(world.Began);
    }

    // ---- Corrections ----

    [Fact]
    public async Task ACorrectionBeforeResults_Is409NotForReview_AndAfterThem_IsSaved()
    {
        await using var host = Host();
        var client = AsClinician(host);
        var correction = new { version = Version + 1, reasonCode = "entry-error", medicalResult = "Unfit", clearance = "NotCleared", documentIds = new[] { Report } };

        var early = await Body(await client.SendAsync(Post("results/corrections", correction, NewKey())), HttpStatusCode.Conflict);
        await Body(await client.SendAsync(Post("results", Restricted(), NewKey())), HttpStatusCode.OK);
        var corrected = await Body(await client.SendAsync(Post("results/corrections", correction, NewKey())), HttpStatusCode.OK);

        Assert.Equal(ResultsCodes.NotForReview, Code(early));
        Assert.Equal($"request {RequestId}: correction refused, not-for-review",
            Assert.Single(Log(host).Entries, e => e.Event == AccessEvents.ResultsRefused).Detail);
        Assert.Equal(Version + 2, corrected.GetProperty("version").GetUInt32());
        var (record, reason) = Assert.Single(world.Corrected);
        Assert.Equal((MedicalResult.Unfit, "entry-error", (string?)null), (record.MedicalResult, reason, record.RestrictionSummary));
        Assert.DoesNotContain(Log(host).Entries, e => e.Detail?.Contains("heights", StringComparison.Ordinal) == true);
    }

    // ---- Options ----

    [Fact]
    public async Task TheOptions_OfferTheCodesRuleAndMatrix_AndNeedRecordResults()
    {
        await using var host = Host();

        var body = await Body(await AsClinician(host).GetAsync($"{Base}/{RequestId}/result-options"), HttpStatusCode.OK);
        var refused = await AsViewer(host).GetAsync($"{Base}/{RequestId}/result-options");

        var exam = body.GetProperty("procedures").EnumerateArray().Single(p => p.GetProperty("id").GetInt32() == 101);
        Assert.Equal(["normal", "abnormal"], exam.GetProperty("codes").EnumerateArray().Select(c => c.GetProperty("code").GetString()));
        Assert.Equal("Cleared", exam.GetProperty("codes")[0].GetProperty("suggestedStatus").GetString());
        Assert.Equal((12, 24), (body.GetProperty("validity").GetProperty("defaultMonths").GetInt32(), body.GetProperty("validity").GetProperty("maxMonths").GetInt32()));
        Assert.Equal(["ConditionallyCleared", "NotCleared"],
            body.GetProperty("clearances").GetProperty("FitWithRestrictions").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }


    [Fact]
    public async Task OnAClosedRequest_ResultsAndCorrections_Are409RequestClosed_AndEachIsLogged_NotAsResultsRefused()
    {
        await using var host = Host();
        var client = AsClinician(host);
        world.Stage = MedicalRequestStage.Completed;

        var answers = new List<JsonElement>();
        answers.Add(await Body(await client.SendAsync(Post("results", Restricted(), NewKey())), HttpStatusCode.Conflict));
        answers.Add(await Body(await client.SendAsync(Post("results/corrections", new { version = Version, reasonCode = "entry-error", medicalResult = "Unfit", clearance = "NotCleared", documentIds = new[] { Report } }, NewKey())), HttpStatusCode.Conflict));

        Assert.All(answers, body => Assert.Equal((ClosedRequests.Code, "Completed"), (body.GetProperty("code").GetString(), body.GetProperty("status").GetString())));
        Assert.Equal(
            [(AccessEvents.ClosedChangeRefused, $"request {RequestId}: results refused, request-closed"), (AccessEvents.ClosedChangeRefused, $"request {RequestId}: correction refused, request-closed")],
            Log(host).Entries.Select(e => (e.Event, e.Detail)));
    }

    // ---- Correction options ----

    [Fact]
    public async Task TheCorrectionOptions_GiveTheRecordedValues_AndEachReadIsLogged_WithoutThem()
    {
        await using var host = Host();
        var client = AsCorrector(host);
        await Body(await client.SendAsync(Post("results", Restricted(), NewKey())), HttpStatusCode.OK);

        var body = await Body(await client.GetAsync($"{Base}/{RequestId}/results/correction-options"), HttpStatusCode.OK);

        Assert.Equal(Version + 1, body.GetProperty("version").GetUInt32());
        Assert.Equal(["entry-error", "other"], body.GetProperty("reasons").EnumerateArray().Select(r => r.GetProperty("code").GetString()));
        var recorded = body.GetProperty("recorded");
        Assert.Equal(("FitWithRestrictions", "ConditionallyCleared", Restrictions),
            (recorded.GetProperty("medicalResult").GetString(), recorded.GetProperty("clearance").GetString(), recorded.GetProperty("restrictionSummary").GetString()));
        var test = Assert.Single(recorded.GetProperty("procedures").EnumerateArray());
        Assert.Equal((101, "abnormal", "Abnormal", "Flagged"),
            (test.GetProperty("id").GetInt32(), test.GetProperty("resultCode").GetString(), test.GetProperty("resultName").GetString(), test.GetProperty("resultStatus").GetString()));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ClinicalResultsRead, $"request {RequestId}: results"), (entry.Event, entry.Detail));
        Assert.Equal([ResultsWorld.CrewMemberId], entry.SubjectIds);
    }

    [Fact]
    public async Task TheCorrectionOptions_AreRefused_WithoutAccess_BeforeResults_AndOnceClosed_ShowingNothing()
    {
        await using var host = Host();
        var path = $"{Base}/{RequestId}/results/correction-options";

        var early = await Body(await AsCorrector(host).GetAsync(path), HttpStatusCode.Conflict);
        await Body(await AsClinician(host).SendAsync(Post("results", Restricted(), NewKey())), HttpStatusCode.OK);
        var notClinical = await AsClinician(host).GetAsync(path);
        var viewer = await AsViewer(host).GetAsync(path);
        var unknown = await AsCorrector(host).GetAsync($"{Base}/9/results/correction-options");
        world.Stage = MedicalRequestStage.Completed;
        var closed = await Body(await AsCorrector(host).GetAsync(path), HttpStatusCode.Conflict);

        Assert.Equal((ResultsCodes.NotForReview, "InProgress"), (Code(early), early.GetProperty("status").GetString()));
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.NotFound), (notClinical.StatusCode, viewer.StatusCode, unknown.StatusCode));
        Assert.Equal((ClosedRequests.Code, "Completed"), (Code(closed), closed.GetProperty("status").GetString()));
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.ClinicalResultsRead);
    }

    // ---- The in-memory world ----

    /// <summary>One checked-in request: the physical done, the evaluation pending, the report and certificate uploaded.</summary>
    private sealed class ResultsWorld : IRequestResultsStore, IRequestResultsSession
    {
        private static readonly IReadOnlyDictionary<ProcedureKind, IReadOnlyList<ResultCodeView>> Codes =
            new Dictionary<ProcedureKind, IReadOnlyList<ResultCodeView>>
            {
                [ProcedureKind.Examination] = [new("normal", "Normal", ResultStatus.Cleared), new("abnormal", "Abnormal", ResultStatus.Flagged)],
            };

        private readonly Dictionary<Guid, KeyUse> keys = [];
        private uint version = Version;
        private RecordedResults? recorded;

        public bool Began { get; private set; }

        public bool Unfinished { get; set; }

        /// <summary>Overrides the status the results give (e.g. Completed after finalizing).</summary>
        public MedicalRequestStage? Stage { get; set; }

        public List<ResultsRecord> Recorded { get; } = [];

        public List<(ResultsRecord Record, string Reason)> Corrected { get; } = [];

        public ResultsState State => new(
            RequestId, Stage ?? (recorded is null ? MedicalRequestStage.InProgress : MedicalRequestStage.ForReview), version, Client, 2, "Asia/Manila",
            DateTimeOffset.UtcNow.AddHours(-6), recorded, Procedures(), [new(Report, StandardDocumentTypes.MedicalExamReportCode), new(Certificate, StandardDocumentTypes.ClearanceCertificateCode)]);

        private IReadOnlyList<ProcedureResultState> Procedures() =>
        [
            new(101, "Medical History & Physical Exam", ProcedureKind.Examination, false, Unfinished ? ProcedureStatus.InProgress : ProcedureStatus.Completed,
                recorded is null ? null : "abnormal", recorded is null ? null : ResultStatus.Flagged),
            new(103, "Fit-to-Work Evaluation", ProcedureKind.Evaluation, false, recorded is null ? ProcedureStatus.Pending : ProcedureStatus.Completed, null, null),
        ];

        public Task<IRequestResultsSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            return Task.FromResult<IRequestResultsSession?>(requestId == RequestId ? this : null);
        }

        public Task<ResultOptionsData?> OptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(requestId == RequestId ? new ResultOptionsData(2, Procedures(), Codes, []) : null);

        public const int CrewMemberId = 66;

        public Task<CorrectionOptionsData?> CorrectionOptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(requestId == RequestId
                ? new CorrectionOptionsData(
                    CrewMemberId, State.Stage, version, State.TimeZoneId, State.CheckedInAt, recorded, new Dictionary<int, string> { [101] = "Abnormal" },
                    [new("entry-error", "Entry error"), new("other", "Other")], new ResultOptionsData(2, Procedures(), Codes, []))
                : null);

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<IReadOnlyDictionary<ProcedureKind, IReadOnlyList<ResultCodeView>>> ResultCodesAsync(CancellationToken cancellationToken) =>
            Task.FromResult(Codes);

        public Task<IReadOnlyList<ValidityRuleFacts>> ValidityRulesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ValidityRuleFacts>>([]);

        public Task<bool> IsActiveCorrectionReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
            Task.FromResult(reasonCode is "entry-error" or "clinic-amended-report" or "other");

        public Task<uint> RecordAsync(ResultsRecord record, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Recorded.Add(record);
            keys[record.IdempotencyKey] = KeyUse.RecordResults;
            recorded = new RecordedResults(
                record.MedicalResult, record.Clearance, record.RestrictionSummary, record.ResultsReleasedAt, record.ClearanceValidUntil, record.DocumentIds);
            return Task.FromResult(++version);
        }

        public Task<uint> CorrectAsync(ResultsRecord record, string reasonCode, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Corrected.Add((record, reasonCode));
            keys[record.IdempotencyKey] = KeyUse.CorrectResults;
            return Task.FromResult(++version);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
