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
/// The Medical Examination endpoints (medical-request-detail.md, section 11.3): the real service and permission claims
/// over an in-memory store, each outcome's answer, the idempotency header and the access log. Locking and saving are
/// tested for real in the database tests.
/// </summary>
public sealed class ExaminationEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Requester = 7;
    private const int Nurse = 12;
    private const int RequestId = 1951;
    private const int CrewMemberId = 458;
    private const int ClinicId = 4;
    private const uint Version = 41;
    private const string Manila = "Asia/Manila";

    private static readonly DateOnly Today =
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Manila)).Date);

    private readonly ExaminationWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<IRequestExaminationStore>(_ => world)));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsNurse(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Nurse, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsTrackExamination);

    private static HttpClient AsViewer(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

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

    private static string? Code(JsonElement body) => body.TryGetProperty("code", out var code) ? code.GetString() : null;

    private static object Progress(uint version, params object[] procedures) => new { version, procedures };

    private async Task<uint> CheckedInAsync(HttpClient client) =>
        (await Body(await client.SendAsync(Post("check-in", new { version = Version }, NewKey())), HttpStatusCode.OK)).GetProperty("version").GetUInt32();

    // ---- Check In ----

    [Fact]
    public async Task ANurse_ChecksInOnTheAppointmentDay_AndTheSameKeyReplays()
    {
        await using var host = Host();
        var client = AsNurse(host);
        var key = NewKey();

        var first = await client.SendAsync(Post("check-in", new { version = Version }, key));
        var body = await Body(first, HttpStatusCode.OK);
        var replay = await client.SendAsync(Post("check-in", new { version = Version }, key));

        Assert.Equal((RequestId, "InProgress", Version + 1),
            (body.GetProperty("id").GetInt32(), body.GetProperty("status").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(body.GetRawText(), (await Body(replay, HttpStatusCode.OK)).GetRawText());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        Assert.Equal(Nurse, Assert.Single(world.CheckIns).RecordedBy);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WithoutAKey_OrWithACheckInTimeInTheFuture_ItIs400()
    {
        await using var host = Host();
        var client = AsNurse(host);

        var noKey = await Body(await client.SendAsync(Post("check-in", new { version = Version })), HttpStatusCode.BadRequest);
        var future = await Body(
            await client.SendAsync(Post("check-in", new { version = Version, checkedInAt = DateTimeOffset.UtcNow.AddHours(2) }, NewKey())),
            HttpStatusCode.BadRequest);

        Assert.Equal(SchedulingCodes.IdempotencyKey, Code(noKey));
        Assert.True(future.GetProperty("errors").TryGetProperty(ExaminationFields.CheckedInAt, out _));
        Assert.Empty(world.CheckIns);
    }

    [Fact]
    public async Task BeforeTheAppointmentDay_ItIs409_AndTheRefusalIsLogged_WithIdsAndCodesOnly()
    {
        await using var host = Host();
        world.SetAppointmentDate(Today.AddDays(1));

        var body = await Body(await AsNurse(host).SendAsync(Post("check-in", new { version = Version }, NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(ExaminationCodes.BeforeAppointment, Code(body));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ExaminationRefused, $"request {RequestId}: check-in refused, before-appointment"), (entry.Event, entry.Detail));
        Assert.Empty(world.CheckIns);
    }

    [Theory]
    [InlineData("check-in")]
    [InlineData("progress")]
    public async Task WithoutTrackExamination_ItIs403_LoggedByTheFilter(string action)
    {
        await using var host = Host();

        var response = await AsViewer(host).SendAsync(Post(action, new { version = Version }, NewKey()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(AccessEvents.AccessDenied, Assert.Single(Log(host).Entries).Event);
        Assert.False(world.Began);
    }

    [Fact]
    public async Task ARequestTheViewerCantOpen_Is404()
    {
        await using var host = Host();

        var response = await AsNurse(host).SendAsync(Post("check-in", new { version = Version }, NewKey(), id: 9999));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CheckingInTwice_Is409NotScheduled_WithTheCurrentStatus_AndAStaleVersionIs409()
    {
        await using var host = Host();
        var client = AsNurse(host);

        var stale = await Body(await client.SendAsync(Post("check-in", new { version = Version - 1 }, NewKey())), HttpStatusCode.Conflict);
        await CheckedInAsync(client);
        var again = await Body(await client.SendAsync(Post("check-in", new { version = Version + 1 }, NewKey())), HttpStatusCode.Conflict);

        Assert.Equal(SchedulingCodes.StaleVersion, Code(stale));
        Assert.Equal((ExaminationCodes.NotScheduled, "InProgress"), (Code(again), again.GetProperty("status").GetString()));
    }

    // ---- Update Progress ----

    [Fact]
    public async Task OnceCheckedIn_TheProgressIsRecorded_WithExactStatusNames()
    {
        await using var host = Host();
        var client = AsNurse(host);
        var version = await CheckedInAsync(client);

        var body = await Body(
            await client.SendAsync(Post("progress", Progress(version,
                new { id = 101, status = "Completed" },
                new { id = 102, status = "Waived", reasonCode = "clinic-unable" },
                new { id = 103, status = "NotRequired" }), NewKey())),
            HttpStatusCode.OK);

        Assert.Equal(("InProgress", version + 1), (body.GetProperty("status").GetString(), body.GetProperty("version").GetUInt32()));
        var update = Assert.Single(world.Updates);
        Assert.Equal(
            [(101, ProcedureStatus.Completed, (string?)null), (102, ProcedureStatus.Waived, "clinic-unable"), (103, ProcedureStatus.NotRequired, null)],
            update.Procedures.Select(p => (p.ProcedureId, p.Status, p.ReasonCode)));
        Assert.NotNull(update.Procedures[0].CompletedAt);
    }

    [Fact]
    public async Task AProblemWithOneProcedure_IsAFieldErrorOnIt_AndAnUnknownProcedureIs409()
    {
        await using var host = Host();
        var client = AsNurse(host);
        var version = await CheckedInAsync(client);

        var badStatus = await Body(
            await client.SendAsync(Post("progress", Progress(version, new { id = 101, status = "InProgress" }, new { id = 102, status = "done" }), NewKey())),
            HttpStatusCode.BadRequest);
        var notOptional = await Body(
            await client.SendAsync(Post("progress", Progress(version, new { id = 101, status = "NotRequired" }), NewKey())),
            HttpStatusCode.BadRequest);
        var evaluation = await Body(
            await client.SendAsync(Post("progress", Progress(version, new { id = 104, status = "Completed" }), NewKey())),
            HttpStatusCode.BadRequest);
        var unknown = await Body(
            await client.SendAsync(Post("progress", Progress(version, new { id = 999, status = "InProgress" }), NewKey())),
            HttpStatusCode.Conflict);

        Assert.True(badStatus.GetProperty("errors").TryGetProperty(ExaminationFields.Procedure(1, "status"), out _));
        Assert.True(notOptional.GetProperty("errors").TryGetProperty(ExaminationFields.Procedure(0, "status"), out _));
        Assert.True(evaluation.GetProperty("errors").TryGetProperty(ExaminationFields.Procedure(0, "status"), out _));
        Assert.Equal(ExaminationCodes.ProcedureNotOnRequest, Code(unknown));
        Assert.Empty(world.Updates);
    }

    [Fact]
    public async Task BeforeCheckIn_ProgressIs409NotInExamination_AndACheckInKeyCantBeReused()
    {
        await using var host = Host();
        var client = AsNurse(host);

        var early = await Body(
            await client.SendAsync(Post("progress", Progress(Version, new { id = 101, status = "InProgress" }), NewKey())), HttpStatusCode.Conflict);
        var key = NewKey();
        var version = (await Body(await client.SendAsync(Post("check-in", new { version = Version }, key)), HttpStatusCode.OK)).GetProperty("version").GetUInt32();
        var reused = await Body(
            await client.SendAsync(Post("progress", Progress(version, new { id = 101, status = "InProgress" }), key)), HttpStatusCode.Conflict);

        Assert.Equal((ExaminationCodes.NotInExamination, "Scheduled"), (Code(early), early.GetProperty("status").GetString()));
        Assert.Equal(SchedulingCodes.IdempotencyKeyReused, Code(reused));
    }

    // ---- Waive reasons ----

    [Fact]
    public async Task TheWaiveReasons_AreListed_ForARequestTheNurseCanOpen()
    {
        await using var host = Host();
        var client = AsNurse(host);

        var reasons = await Body(await client.GetAsync($"{Base}/{RequestId}/waive-reasons"), HttpStatusCode.OK);

        Assert.Equal(
            ["clinic-unable", "other"],
            reasons.EnumerateArray().Select(r => r.GetProperty("code").GetString()));
        Assert.Equal("Clinic unable to perform", reasons[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/9999/waive-reasons")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AsViewer(host).GetAsync($"{Base}/{RequestId}/waive-reasons")).StatusCode);
    }

    [Fact]
    public async Task OnAClosedRequest_CheckInAndProgress_Are409RequestClosed_AndEachIsLogged()
    {
        await using var host = Host();
        var client = AsNurse(host);
        world.SetStage(MedicalRequestStage.Completed);

        var answers = new List<JsonElement>();
        answers.Add(await Body(await client.SendAsync(Post("check-in", new { version = Version }, NewKey())), HttpStatusCode.Conflict));
        answers.Add(await Body(await client.SendAsync(Post("progress", Progress(Version, new { id = 101, status = "InProgress" }), NewKey())), HttpStatusCode.Conflict));

        Assert.All(answers, body => Assert.Equal((ClosedRequests.Code, "Completed"), (body.GetProperty("code").GetString(), body.GetProperty("status").GetString())));
        Assert.Equal(
            [(AccessEvents.ClosedChangeRefused, $"request {RequestId}: check-in refused, request-closed"), (AccessEvents.ClosedChangeRefused, $"request {RequestId}: progress refused, request-closed")],
            Log(host).Entries.Select(e => (e.Event, e.Detail)));
    }

    private sealed class ExaminationWorld : IRequestExaminationStore, IRequestExaminationSession
    {
        private readonly Dictionary<Guid, KeyUse> keys = [];

        public ExaminationState State { get; private set; } = new(
            RequestId, MedicalRequestStage.Scheduled, Version, Client, CrewMemberId, ClinicId, Today, Manila,
            ScheduleConfirmed: true, CheckedInAt: null,
            Procedures:
            [
                new(101, ProcedureKind.Examination, false, ProcedureStatus.Scheduled, null, null),
                new(102, ProcedureKind.Imaging, false, ProcedureStatus.Scheduled, null, null),
                new(103, ProcedureKind.DrugTest, true, ProcedureStatus.Scheduled, null, null),
                new(104, ProcedureKind.Evaluation, false, ProcedureStatus.Pending, null, null),
            ]);

        public bool Began { get; private set; }

        public List<CheckInDetails> CheckIns { get; } = [];

        public List<ProgressUpdate> Updates { get; } = [];

        public void SetAppointmentDate(DateOnly date) => State = State with { AppointmentDate = date };

        public void SetStage(MedicalRequestStage stage) => State = State with { Stage = stage };

        public Task<IRequestExaminationSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            return Task.FromResult<IRequestExaminationSession?>(requestId == RequestId ? this : null);
        }

        public Task<IReadOnlyList<WaiveReasonView>?> WaiveReasonsAsync(
            int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WaiveReasonView>?>(requestId == RequestId
                ? [new("clinic-unable", "Clinic unable to perform"), new("other", "Other")]
                : null);

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<bool> IsActiveWaiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
            Task.FromResult(reasonCode is "clinic-unable" or "other");

        public Task<uint> CheckInAsync(CheckInDetails checkIn, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            CheckIns.Add(checkIn);
            keys[checkIn.IdempotencyKey] = KeyUse.CheckIn;
            State = State with { Stage = MedicalRequestStage.InProgress, CheckedInAt = checkIn.CheckedInAt, Version = State.Version + 1 };
            return Task.FromResult(State.Version);
        }

        public Task<uint> UpdateProgressAsync(ProgressUpdate update, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Updates.Add(update);
            keys[update.IdempotencyKey] = KeyUse.UpdateProgress;
            State = State with { Version = State.Version + 1 };
            return Task.FromResult(State.Version);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
