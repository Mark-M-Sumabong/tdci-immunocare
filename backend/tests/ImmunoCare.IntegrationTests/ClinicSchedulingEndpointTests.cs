using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The Clinic Scheduled endpoints (medical-request-detail.md, section 10.3): the real services and permission claims
/// over in-memory stores, each outcome's answer, the idempotency header and the access log. Locking and saving are
/// tested for real in the database tests.
/// </summary>
public sealed class ClinicSchedulingEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Requester = 7;
    private const int Scheduler = 11;
    private const int RequestId = 1949;
    private const int CrewMemberId = 458;
    private const int ClinicId = 4;
    private const int OtherClinicId = 9;
    private const uint Version = 41;
    private const string Manila = "Asia/Manila";

    /// <summary>The held slot: ten days ahead at 10:00, Manila time.</summary>
    private static readonly DateOnly HeldDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById(Manila)).Date).AddDays(10);

    private readonly SchedulingWorld world = new();

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestSchedulingStore>(_ => world);
            services.AddScoped<IScheduleOptionsStore>(_ => world);
            services.AddScoped<IClinicScheduleStore>(_ => world);
            services.AddScoped<IStageDocumentStore>(_ => world);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsScheduler(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Scheduler, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove,
            Permissions.MedicalRequestsSchedule, Permissions.MedicalRequestsUploadDocuments);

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

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static object Confirmation(string? reference = "WC-PEME-2026-10402", DateOnly? date = null, string? time = null) =>
        new { version = Version, appointmentDate = date is { } d ? Iso(d) : null, appointmentStartTime = time, referenceNumber = reference };

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string? Code(JsonElement body) => body.TryGetProperty("code", out var code) ? code.GetString() : null;

    // ---- Confirm Schedule and Reschedule ----

    [Fact]
    public async Task AScheduler_ConfirmsTheRequestedSlot_AndTheSameKeyReplays()
    {
        await using var host = Host();
        var client = AsScheduler(host);
        var key = NewKey();

        var first = await client.SendAsync(Post("confirm-schedule", Confirmation(), key));
        var body = await Body(first, HttpStatusCode.OK);
        var replay = await client.SendAsync(Post("confirm-schedule", Confirmation(), key));

        Assert.Equal((RequestId, "Scheduled", Version + 1),
            (body.GetProperty("id").GetInt32(), body.GetProperty("status").GetString(), body.GetProperty("version").GetUInt32()));
        Assert.False(first.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(body.GetRawText(), (await Body(replay, HttpStatusCode.OK)).GetRawText());
        Assert.Equal("true", Assert.Single(replay.Headers.GetValues("Idempotent-Replayed")));
        Assert.Equal("WC-PEME-2026-10402", Assert.Single(world.Confirmed).ReferenceNumber);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task WithoutAKey_OrWithFieldErrors_ItIs400()
    {
        await using var host = Host();
        var client = AsScheduler(host);

        var noKey = await Body(await client.SendAsync(Post("confirm-schedule", Confirmation())), HttpStatusCode.BadRequest);
        var noReference = await Body(await client.SendAsync(Post("confirm-schedule", Confirmation(reference: " "), NewKey())), HttpStatusCode.BadRequest);
        var badReference = await Body(await client.SendAsync(Post("confirm-schedule", Confirmation(reference: "WC 10402"), NewKey())), HttpStatusCode.BadRequest);

        Assert.Equal(SchedulingCodes.IdempotencyKey, Code(noKey));
        Assert.True(noReference.GetProperty("errors").TryGetProperty(SchedulingFields.ReferenceNumber, out _));
        Assert.True(badReference.GetProperty("errors").TryGetProperty(SchedulingFields.ReferenceNumber, out _));
        Assert.Empty(world.Confirmed);
    }

    [Theory]
    [InlineData("confirm-schedule")]
    [InlineData("reschedule")]
    public async Task WithoutTheSchedulePermission_ItIs403_LoggedByTheFilter(string action)
    {
        await using var host = Host();

        var response = await AsViewer(host).SendAsync(Post(action, Confirmation(), NewKey()));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(AccessEvents.AccessDenied, Assert.Single(Log(host).Entries).Event);
        Assert.False(world.Began);
    }

    [Fact]
    public async Task ARequestTheViewerCantOpen_Is404()
    {
        await using var host = Host();

        var response = await AsScheduler(host).SendAsync(Post("confirm-schedule", Confirmation(), NewKey(), id: 9999));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AFullSlot_Is409SlotTaken_AndTheRefusalIsLogged()
    {
        await using var host = Host();
        world.Bookings[(ClinicId, HeldDate.AddDays(1), new TimeOnly(9, 0))] = 2;

        var body = await Body(
            await AsScheduler(host).SendAsync(Post("confirm-schedule", Confirmation(date: HeldDate.AddDays(1), time: "09:00"), NewKey())),
            HttpStatusCode.Conflict);

        Assert.Equal(SchedulingCodes.SlotTaken, Code(body));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.ScheduleRefused, $"request {RequestId}: confirm-schedule refused, slot-taken"), (entry.Event, entry.Detail));
        Assert.Empty(world.Confirmed);
    }

    [Fact]
    public async Task AConfirmedSchedule_IsRescheduled_ThenRefusedAtTheLimit_AndConfirmingAgainIs409()
    {
        await using var host = Host();
        var client = AsScheduler(host);
        await Body(await client.SendAsync(Post("confirm-schedule", Confirmation(), NewKey())), HttpStatusCode.OK);

        var moved = await Body(
            await client.SendAsync(Post(
                "reschedule",
                new { version = Version + 1, clinicId = OtherClinicId, appointmentDate = Iso(HeldDate.AddDays(2)), appointmentStartTime = "09:30", reasonCode = "clinic-request", referenceNumber = "HF-2207" },
                NewKey())),
            HttpStatusCode.OK);
        var again = await Body(await client.SendAsync(Post("confirm-schedule", Confirmation() , NewKey())), HttpStatusCode.Conflict);
        world.SetRescheduleCount(3);
        var limit = await Body(
            await client.SendAsync(Post(
                "reschedule",
                new { version = Version + 2, clinicId = ClinicId, appointmentDate = Iso(HeldDate.AddDays(3)), appointmentStartTime = "09:00", reasonCode = "other", referenceNumber = "WC-1" },
                NewKey())),
            HttpStatusCode.Conflict);

        Assert.Equal(("Scheduled", Version + 2), (moved.GetProperty("status").GetString(), moved.GetProperty("version").GetUInt32()));
        Assert.Equal((OtherClinicId, "clinic-request", "HF-2207"), (world.Moved.Single().ClinicId, world.Moved.Single().ReasonCode, world.Moved.Single().ReferenceNumber));
        Assert.Equal((SchedulingCodes.NotApproved, "Scheduled"), (Code(again), again.GetProperty("status").GetString()));
        Assert.Equal(SchedulingCodes.RescheduleLimit, Code(limit));
        Assert.Equal(
            [$"request {RequestId}: reschedule refused, reschedule-limit"],
            Log(host).Entries.Where(e => e.Event == AccessEvents.ScheduleRefused).Select(e => e.Detail));
    }

    [Fact]
    public async Task AStaleVersion_AndAKeyUsedForTheOtherCommand_Are409()
    {
        await using var host = Host();
        var client = AsScheduler(host);
        var key = NewKey();

        var stale = await Body(await client.SendAsync(Post("confirm-schedule", new { version = Version - 1, referenceNumber = "WC-1" }, NewKey())), HttpStatusCode.Conflict);
        await Body(await client.SendAsync(Post("confirm-schedule", Confirmation(), key)), HttpStatusCode.OK);
        var reused = await Body(
            await client.SendAsync(Post(
                "reschedule",
                new { version = Version + 1, clinicId = ClinicId, appointmentDate = Iso(HeldDate.AddDays(2)), appointmentStartTime = "09:30", reasonCode = "other" },
                key)),
            HttpStatusCode.Conflict);

        Assert.Equal(SchedulingCodes.StaleVersion, Code(stale));
        Assert.Equal(SchedulingCodes.IdempotencyKeyReused, Code(reused));
    }

    [Fact]
    public async Task OnAClosedRequest_ConfirmRescheduleAndUpload_Are409RequestClosed_AndEachIsLogged()
    {
        await using var host = Host();
        var client = AsScheduler(host);
        world.SetStage(MedicalRequestStage.Completed);

        var confirm = await Body(await client.SendAsync(Post("confirm-schedule", Confirmation(), NewKey())), HttpStatusCode.Conflict);
        var reschedule = await Body(
            await client.SendAsync(Post(
                "reschedule",
                new { version = Version, clinicId = ClinicId, appointmentDate = Iso(HeldDate.AddDays(2)), appointmentStartTime = "09:30", reasonCode = "other" },
                NewKey())),
            HttpStatusCode.Conflict);
        var upload = await Body(await client.PostAsync($"{Base}/{RequestId}/documents", Form(Pdf())), HttpStatusCode.Conflict);

        Assert.All([confirm, reschedule, upload], body => Assert.Equal((ClosedRequests.Code, "Completed"), (Code(body), body.GetProperty("status").GetString())));
        Assert.Equal(
            ["confirm-schedule", "reschedule", "documents"],
            Log(host).Entries.Select(e =>
            {
                Assert.Equal(AccessEvents.ClosedChangeRefused, e.Event);
                return e.Detail!.Replace($"request {RequestId}: ", "", StringComparison.Ordinal).Replace(" refused, request-closed", "", StringComparison.Ordinal);
            }));
        Assert.Empty(world.Confirmed);
        Assert.Null(world.Uploaded);
    }

    // ---- Schedule options ----

    [Fact]
    public async Task TheOptions_ShowTheClinicsMonth_WithEachDaysSlots()
    {
        await using var host = Host();
        var month = HeldDate.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture);

        var body = await Body(await AsScheduler(host).GetAsync($"{Base}/{RequestId}/schedule-options?month={month}"), HttpStatusCode.OK);

        Assert.Equal(("confirm-schedule", month, ClinicId), (body.GetProperty("action").GetString(), body.GetProperty("month").GetString(), body.GetProperty("clinic").GetProperty("id").GetInt32()));
        var current = body.GetProperty("current");
        Assert.Equal((Iso(HeldDate), "10:00"), (current.GetProperty("appointmentDate").GetString(), current.GetProperty("appointmentStartTime").GetString()));
        var held = body.GetProperty("days").EnumerateArray().Single(d => d.GetProperty("date").GetString() == Iso(HeldDate));
        Assert.Equal("available", held.GetProperty("status").GetString());
        Assert.Contains(held.GetProperty("slots").EnumerateArray(), s => s.GetProperty("startTime").GetString() == "10:00" && s.GetProperty("status").GetString() == "available");
        Assert.Empty(body.GetProperty("clinics").EnumerateArray());
        Assert.Equal(3, body.GetProperty("maxReschedules").GetInt32());
    }

    [Fact]
    public async Task TheOptions_NeedTheSchedulePermission_AValidMonth_AndASchedulableRequest()
    {
        await using var host = Host();
        var client = AsScheduler(host);

        Assert.Equal(HttpStatusCode.Forbidden, (await AsViewer(host).GetAsync($"{Base}/{RequestId}/schedule-options")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/9999/schedule-options")).StatusCode);
        var month = await Body(await client.GetAsync($"{Base}/{RequestId}/schedule-options?month=2026-13"), HttpStatusCode.BadRequest);
        Assert.True(month.GetProperty("errors").TryGetProperty(ScheduleOptionsFields.Month, out _));
        world.SetStage(MedicalRequestStage.InProgress);
        var closed = await Body(await client.GetAsync($"{Base}/{RequestId}/schedule-options"), HttpStatusCode.Conflict);
        Assert.Equal((ScheduleOptionsService.NotSchedulable, "InProgress"), (Code(closed), closed.GetProperty("status").GetString()));
    }

    // ---- Stage documents ----

    private static byte[] Pdf() =>
        Encoding.ASCII.GetBytes("%PDF-1.7\n1 0 obj << /Type /Catalog /Marker (appointment) >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private static MultipartFormDataContent Form(byte[] file, string documentTypeId = "6")
    {
        var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(file);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(part, "file", "WellCare confirmation.pdf");
        form.Add(new StringContent(documentTypeId), "documentTypeId");
        return form;
    }

    [Fact]
    public async Task AnUpload_IsSaved_AtTheClinicSchedulingStage_AndLoggedWithoutTheFileName()
    {
        await using var host = Host();

        var body = await Body(await AsScheduler(host).PostAsync($"{Base}/{RequestId}/documents", Form(Pdf())), HttpStatusCode.OK);

        Assert.Equal(("WellCare confirmation.pdf", "clinic-scheduling", "Appointment Confirmation"),
            (body.GetProperty("fileName").GetString(), body.GetProperty("stage").GetString(), body.GetProperty("documentType").GetString()));
        Assert.False(body.TryGetProperty("storageKey", out _));
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal((AccessEvents.DocumentUploaded, SubjectTypes.CrewMember, CrewMemberId), (entry.Event, entry.SubjectType, Assert.Single(entry.SubjectIds!)));
        Assert.Equal($"request {RequestId}, attachment 301, stage clinic-scheduling", entry.Detail);
        Assert.DoesNotContain("WellCare", entry.Detail);
    }

    [Fact]
    public async Task AnUpload_NeedsThePermission_AStageThatTakesDocuments_AndAKnownType()
    {
        await using var host = Host();
        var client = AsScheduler(host);

        Assert.Equal(HttpStatusCode.Forbidden, (await AsViewer(host).PostAsync($"{Base}/{RequestId}/documents", Form(Pdf()))).StatusCode);
        var type = await Body(await client.PostAsync($"{Base}/{RequestId}/documents", Form(Pdf(), documentTypeId: "77")), HttpStatusCode.BadRequest);
        Assert.Equal(AttachmentErrorCodes.DocumentType, Code(type));
        world.SetStage(MedicalRequestStage.PendingApproval);
        var closed = await Body(await client.PostAsync($"{Base}/{RequestId}/documents", Form(Pdf())), HttpStatusCode.Conflict);
        Assert.Equal((StageDocumentCodes.DocumentsClosed, "PendingApproval"), (Code(closed), closed.GetProperty("status").GetString()));
        Assert.Null(world.Uploaded);
    }

    [Fact]
    public async Task AnUploadOverTheRequestLimit_Is413()
    {
        await using var host = Host();

        var response = await AsScheduler(host).PostAsync($"{Base}/{RequestId}/documents", Form(new byte[AttachmentRules.UploadRequestLimitBytes + 1024]));

        Assert.Equal(AttachmentErrorCodes.FileTooLarge, Code(await Body(response, HttpStatusCode.RequestEntityTooLarge)));
    }

    [Fact]
    public async Task TheDocumentTypes_AreListed_ForARequestTheUploaderCanOpen()
    {
        await using var host = Host();
        var client = AsScheduler(host);

        var types = await Body(await client.GetAsync($"{Base}/{RequestId}/document-types"), HttpStatusCode.OK);

        Assert.Equal(StandardDocumentTypes.AppointmentConfirmationCode, Assert.Single(types.EnumerateArray()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"{Base}/9999/document-types")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await AsViewer(host).GetAsync($"{Base}/{RequestId}/document-types")).StatusCode);
    }

    /// <summary>One approved request at clinic 4; commands change it as the real store would.</summary>
    private sealed class SchedulingWorld : IRequestSchedulingStore, IRequestSchedulingSession, IScheduleOptionsStore, IClinicScheduleStore, IStageDocumentStore
    {
        private readonly Dictionary<Guid, KeyUse> keys = [];

        public SchedulingState State { get; private set; } = new(
            RequestId, MedicalRequestStage.Approved, Version, Client, CrewMemberId, ClinicId, HeldDate, new TimeOnly(10, 0), Manila,
            ScheduleConfirmed: false, RescheduleCount: 0, PackageId: 5, ServiceTypeIds: [1], JoiningDate: null);

        public Dictionary<(int Clinic, DateOnly Date, TimeOnly Time), int> Bookings { get; } = [];

        public bool Began { get; private set; }

        public List<ScheduleConfirmation> Confirmed { get; } = [];

        public List<ScheduleChangeDetails> Moved { get; } = [];

        public NewAttachment? Uploaded { get; private set; }

        public void SetStage(MedicalRequestStage stage) => State = State with { Stage = stage };

        public void SetRescheduleCount(int count) => State = State with { RescheduleCount = count };

        private static ClinicFacts Clinic(int id, string name)
        {
            IReadOnlyList<OpeningInterval> day = [new(new TimeOnly(8, 0), new TimeOnly(17, 0))];
            var hours = Enum.GetValues<DayOfWeek>().ToDictionary(d => d, _ => day);
            return new ClinicFacts(id, name, "Pasay City", true, true, new HashSet<int> { 1 }, new ClinicCalendarFacts(Manila, 30, 2, hours, new HashSet<DateOnly>()));
        }

        private static readonly List<ClinicFacts> Clinics = [Clinic(ClinicId, "WellCare Medical Clinic"), Clinic(OtherClinicId, "HealthFirst Medical Center")];

        // IRequestSchedulingStore and its session.
        public Task<IRequestSchedulingSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            return Task.FromResult<IRequestSchedulingSession?>(requestId == RequestId ? this : null);
        }

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken) =>
            Task.FromResult(Clinics.Find(c => c.Id == clinicId));

        public Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<int> CountBookingsAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken) =>
            Task.FromResult(Bookings.GetValueOrDefault((clinicId, date, startTime)));

        public Task<bool> IsStageDocumentAsync(int documentId, CancellationToken cancellationToken) => Task.FromResult(documentId == 301);

        public Task<IReadOnlyList<ProcedureTemplate>> PackageProceduresAsync(int packageId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ProcedureTemplate>>([new("Medical History & Physical Exam", ProcedureKind.Examination, false, 10)]);

        public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
            Task.FromResult(reasonCode is "crew-unavailable" or "clinic-request" or "vessel-schedule-change" or "other");

        public Task<uint> ConfirmAsync(ScheduleConfirmation confirmation, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Confirmed.Add(confirmation);
            keys[confirmation.IdempotencyKey] = KeyUse.ConfirmSchedule;
            State = State with
            {
                Stage = MedicalRequestStage.Scheduled,
                ScheduleConfirmed = true,
                Version = State.Version + 1,
                AppointmentDate = confirmation.AppointmentDate,
                AppointmentStartTime = confirmation.AppointmentStartTime,
            };
            return Task.FromResult(State.Version);
        }

        public Task<uint> RescheduleAsync(ScheduleChangeDetails change, int maxReschedules, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Moved.Add(change);
            keys[change.IdempotencyKey] = KeyUse.Reschedule;
            State = State with
            {
                ClinicId = change.ClinicId,
                AppointmentDate = change.AppointmentDate,
                AppointmentStartTime = change.AppointmentStartTime,
                RescheduleCount = State.RescheduleCount + 1,
                Version = State.Version + 1,
            };
            return Task.FromResult(State.Version);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        // IScheduleOptionsStore.
        public Task<ScheduleOptionsRequest?> GetRequestAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(requestId == RequestId
                ? new ScheduleOptionsRequest(
                    RequestId, State.Stage, State.ScheduleConfirmed, State.ClinicId, State.AppointmentDate, State.AppointmentStartTime, State.TimeZoneId,
                    State.ServiceTypeIds, new ScheduleWarningFacts(HeldDate.AddDays(20), 4, null), State.RescheduleCount)
                : null);

        public Task<IReadOnlyList<RescheduleReasonView>> ListReasonsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RescheduleReasonView>>([new("crew-unavailable", "Crew unavailable")]);

        // IClinicScheduleStore (only the clinic reads are used).
        public Task<IReadOnlyList<ClinicFacts>> ListOfferedClinicsAsync(IReadOnlyCollection<int> serviceTypeIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClinicFacts>>(Clinics);

        public Task<SlotBookings> CountBookingsAsync(
            IReadOnlyCollection<int> clinicIds, DateOnly from, DateOnly to, int? excludeDraftId, CancellationToken cancellationToken) =>
            Task.FromResult(new SlotBookings(Bookings.ToDictionary(b => (b.Key.Clinic, b.Key.Date, b.Key.Time), b => b.Value)));

        public Task<DraftScheduleFacts?> GetDraftFactsAsync(int draftId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ClinicScheduleDetails details, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<StoredClinicSchedule?> GetStoredAsync(int draftId, CancellationToken cancellationToken) => throw new NotSupportedException();

        // IStageDocumentStore.
        Task<StageRequestFacts?> IStageDocumentStore.GetRequestAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(requestId == RequestId
                ? new StageRequestFacts(RequestId, Client, CrewMemberId, State.Stage, State.ScheduleConfirmed, AttachmentCount: 2)
                : null);

        public Task<DocumentTypeFacts?> GetDocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
            Task.FromResult(documentTypeId == 6 ? AppointmentConfirmation : null);

        public Task<IReadOnlyList<DocumentTypeFacts>> ListDocumentTypesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<DocumentTypeFacts>>([AppointmentConfirmation]);

        public Task<StageStoreResult> AddAsync(int requestId, NewAttachment attachment, string stage, int maxFiles, CancellationToken cancellationToken)
        {
            Uploaded = attachment;
            return Task.FromResult(new StageStoreResult(
                StageStoreOutcome.Done,
                new StageDocumentUploaded(301, attachment.FileName, "Appointment Confirmation", attachment.ContentType, attachment.SizeBytes, stage, DateTimeOffset.UtcNow)));
        }

        private static DocumentTypeFacts AppointmentConfirmation =>
            new(6, StandardDocumentTypes.AppointmentConfirmationCode, "Appointment Confirmation", true);
    }
}
