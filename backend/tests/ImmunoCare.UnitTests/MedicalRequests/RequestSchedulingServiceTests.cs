using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleTestData;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// Confirm Schedule and Reschedule (medical-request-detail.md, S3, S5, 10.3): the checks, their order and what is
/// saved. "Now" is Friday 20 February 2026, 09:10 in Manila; the requested slot is Monday 23 February at 10:00.
/// </summary>
public sealed class RequestSchedulingServiceTests
{
    private const int RequestId = 1949;
    private const int Scheduler = 23;
    private const int OtherClinicId = 9;
    private const string KeyText = "5c2d8e1f-0a3b-4c5d-8e6f-7a8b9c0d1e2f";
    private static readonly Guid Key = Guid.Parse(KeyText);
    private static readonly TimeOnly Ten = new(10, 0);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static SchedulingState Approved(uint version = 41) => new(
        RequestId, MedicalRequestStage.Approved, version, ClientId: 3, CrewMemberId: 458, ClinicId, Monday, Ten, Manila,
        ScheduleConfirmed: false, RescheduleCount: 0, PackageId: 5, ServiceTypeIds: [Peme], JoiningDate: null);

    private static SchedulingState Confirmed(uint version = 41, int count = 0) =>
        Approved(version) with { Stage = MedicalRequestStage.Scheduled, ScheduleConfirmed = true, RescheduleCount = count };

    private static ConfirmScheduleInput Confirm(uint? version = 41, DateOnly? date = null, string? time = null, string? reference = "WC-PEME-2026-10402", int? documentId = null) =>
        new(version, date, time, reference, documentId);

    private static RescheduleInput Move(
        uint? version = 41, int? clinicId = ClinicId, DateOnly? date = null, string? time = "09:00", string? reason = "crew-unavailable",
        string? note = null, string? reference = null) =>
        new(version, clinicId, date ?? Tuesday, time, reason, note, reference);

    private static (RequestSchedulingService Service, FakeStore Store) Service(
        SchedulingState? state, bool canSchedule = true, bool canApprove = false, int max = 3, DateTimeOffset? now = null)
    {
        var store = new FakeStore(state);
        var granted = new List<string>();
        if (canSchedule)
        {
            granted.Add(Permissions.MedicalRequestsSchedule);
        }

        if (canApprove)
        {
            granted.Add(Permissions.MedicalRequestsApprove);
        }

        var service = new RequestSchedulingService(
            store, new FakeUser(Scheduler), new FakePermissions([.. granted]), new SchedulingSettings { MaxReschedules = max }, new FixedClock(now));
        return (service, store);
    }

    // ---- Confirm Schedule ----

    [Fact]
    public async Task Confirm_TheRequestedSlot_CommitsWithTheProcedures_AndAnOutboxEventOfIdsOnly()
    {
        var (service, store) = Service(Approved());

        var result = await service.ConfirmAsync(RequestId, Confirm(reference: " WC-PEME-2026-10402 "), KeyText, CancellationToken.None);

        Assert.Equal(ScheduleOutcome.Done, result.Outcome);
        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Scheduled, 42), result.Result);
        var (confirmation, outbox) = store.Confirmed!.Value;
        Assert.Equal((Monday, Ten, Manila, "WC-PEME-2026-10402", Scheduler, Now, Key),
            (confirmation.AppointmentDate, confirmation.AppointmentStartTime, confirmation.TimeZoneId, confirmation.ReferenceNumber,
                confirmation.ConfirmedBy, confirmation.ConfirmedAt, confirmation.IdempotencyKey));
        Assert.Same(FakeStore.Package, confirmation.Procedures);
        Assert.False(store.SlotLocked);
        Assert.Equal((MedicalRequestScheduledEvent.Type, 1), (outbox.Type, outbox.PayloadVersion));
        Assert.Equal(
            new MedicalRequestScheduledEvent(RequestId, 3, 458, ClinicId, Monday, Ten, Manila, Scheduler, Now),
            JsonSerializer.Deserialize<MedicalRequestScheduledEvent>(outbox.Payload, Web));
        Assert.DoesNotContain("WC-PEME", outbox.Payload);
    }

    [Fact]
    public async Task Confirm_AnotherTimeAtTheSameClinic_TakesTheSlotLock_AndCountsTheSlot()
    {
        var (service, store) = Service(Approved());

        var result = await service.ConfirmAsync(RequestId, Confirm(date: Tuesday, time: "14:30"), KeyText, CancellationToken.None);

        Assert.Equal(ScheduleOutcome.Done, result.Outcome);
        Assert.True(store.SlotLocked);
        Assert.Equal((Tuesday, new TimeOnly(14, 30)), (store.Confirmed!.Value.Confirmation.AppointmentDate, store.Confirmed.Value.Confirmation.AppointmentStartTime));
    }

    [Fact]
    public async Task Confirm_AFullSlot_IsSlotTaken_AndAuditable()
    {
        var (service, store) = Service(Approved());
        store.Bookings = 2;

        var result = await service.ConfirmAsync(RequestId, Confirm(date: Tuesday, time: "14:30"), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.SlotTaken, SchedulingCodes.SlotTaken), (result.Outcome, result.Code));
        Assert.Equal("request 1949: confirm-schedule refused, slot-taken", result.Refusal);
        Assert.Null(store.Confirmed);
    }

    [Fact]
    public async Task Confirm_TheHeldSlot_NeedsNoCapacity_ButTheClinicMustStillBeOpen()
    {
        var full = Service(Approved());
        full.Store.Bookings = 99;
        var closed = Service(Approved() with { AppointmentDate = ClosureDay });

        Assert.Equal(ScheduleOutcome.Done, (await full.Service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None)).Outcome);
        Assert.Equal(ScheduleOutcome.SlotTaken, (await closed.Service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task Confirm_AHeldSlotThatHasPassed_IsAppointmentStarted()
    {
        var (service, _) = Service(Approved() with { AppointmentDate = Friday, AppointmentStartTime = new TimeOnly(9, 0) });

        var result = await service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.AppointmentStarted, SchedulingCodes.AppointmentStarted), (result.Outcome, result.Code));
    }

    [Theory]
    [InlineData("2026-02-19", "10:00", SchedulingFields.AppointmentDate)]
    [InlineData("2026-02-23", "10:10", SchedulingFields.AppointmentStartTime)]
    [InlineData("2026-02-20", "09:00", SchedulingFields.AppointmentStartTime)]
    public async Task Confirm_AnotherTime_FollowsTheStep3HardRules(string date, string time, string field)
    {
        var (service, store) = Service(Approved());

        var result = await service.ConfirmAsync(RequestId, Confirm(date: DateOnly.Parse(date), time: time), KeyText, CancellationToken.None);

        Assert.Equal(ScheduleOutcome.Invalid, result.Outcome);
        Assert.Contains(field, result.Errors!.Keys);
        Assert.Null(store.Confirmed);
    }

    [Fact]
    public async Task Confirm_AfterTheJoiningDate_IsRefused()
    {
        var (service, _) = Service(Approved() with { JoiningDate = Monday });

        var result = await service.ConfirmAsync(RequestId, Confirm(date: Tuesday, time: "09:00"), KeyText, CancellationToken.None);

        Assert.Equal([ClinicScheduleValidator.DateAfterJoining], result.Errors![SchedulingFields.AppointmentDate]);
    }

    [Fact]
    public async Task Confirm_TheFields_AreCheckedBeforeTheRowIsLocked()
    {
        var (service, store) = Service(Approved());

        var noReference = await service.ConfirmAsync(RequestId, Confirm(reference: " "), KeyText, CancellationToken.None);
        var badReference = await service.ConfirmAsync(RequestId, Confirm(reference: "WC 1"), KeyText, CancellationToken.None);
        var timeOnly = await service.ConfirmAsync(RequestId, Confirm(time: "10:00"), KeyText, CancellationToken.None);
        var noVersion = await service.ConfirmAsync(RequestId, Confirm(version: null), KeyText, CancellationToken.None);
        var badDocument = await service.ConfirmAsync(RequestId, Confirm(documentId: 0), KeyText, CancellationToken.None);

        Assert.Equal([RequestSchedulingService.ReferenceRequired], noReference.Errors![SchedulingFields.ReferenceNumber]);
        Assert.Equal([RequestSchedulingService.ReferenceFormat], badReference.Errors![SchedulingFields.ReferenceNumber]);
        Assert.Contains(SchedulingFields.AppointmentDate, timeOnly.Errors!.Keys);
        Assert.Contains(SchedulingFields.Version, noVersion.Errors!.Keys);
        Assert.Contains(SchedulingFields.DocumentId, badDocument.Errors!.Keys);
        Assert.False(store.Began);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("nope")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task AMissingOrMalformedKey_IsRefused_BeforeAnythingIsRead(string? key)
    {
        var (service, store) = Service(Approved());

        var confirm = await service.ConfirmAsync(RequestId, Confirm(), key, CancellationToken.None);
        var move = await service.RescheduleAsync(RequestId, Move(), key, CancellationToken.None);

        Assert.All(new[] { confirm, move }, r => Assert.Equal((ScheduleOutcome.Invalid, SchedulingCodes.IdempotencyKey), (r.Outcome, r.Code)));
        Assert.False(store.Began);
    }

    [Fact]
    public async Task WithoutTheSchedulePermission_NothingIsRead()
    {
        var (service, store) = Service(Approved(), canSchedule: false, canApprove: true);

        Assert.Equal(ScheduleOutcome.Forbidden, (await service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None)).Outcome);
        Assert.Equal(ScheduleOutcome.Forbidden, (await service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None)).Outcome);
        Assert.False(store.Began);
    }

    [Fact]
    public async Task TheStore_IsAskedWithTheViewersApprovePermission_AndUnknownIsNotFound()
    {
        var (service, store) = Service(null, canApprove: true);

        var result = await service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);

        Assert.Equal(ScheduleOutcome.NotFound, result.Outcome);
        Assert.Equal((Scheduler, true), store.AskedAs);
    }

    [Fact]
    public async Task Confirm_ARequestNotApproved_IsAConflict_WithItsStatus()
    {
        var (service, _) = Service(Approved() with { Stage = MedicalRequestStage.PendingApproval });

        var result = await service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.WrongStatus, SchedulingCodes.NotApproved, MedicalRequestStage.PendingApproval),
            (result.Outcome, result.Code, result.Status!.Value));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task Confirm_And_Reschedule_OnAClosedRequest_AreRequestClosed(MedicalRequestStage stage)
    {
        var confirmed = await Service(Approved() with { Stage = stage }).Service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);
        var moved = await Service(Confirmed() with { Stage = stage }).Service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.WrongStatus, ClosedRequests.Code, stage), (confirmed.Outcome, confirmed.Code, confirmed.Status!.Value));
        Assert.Equal((ScheduleOutcome.WrongStatus, ClosedRequests.Code, stage), (moved.Outcome, moved.Code, moved.Status!.Value));
    }

    [Fact]
    public async Task Confirm_AStaleVersion_IsAConflict_AfterTheStatus()
    {
        var stale = await Service(Approved(version: 44)).Service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);
        var both = await Service(Approved(version: 44) with { Stage = MedicalRequestStage.Cancelled }).Service
            .ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.StaleVersion, SchedulingCodes.StaleVersion), (stale.Outcome, stale.Code));
        Assert.Equal(ScheduleOutcome.WrongStatus, both.Outcome);
    }

    [Fact]
    public async Task Confirm_ADocumentNotOnTheRequest_IsAConflict()
    {
        var (service, store) = Service(Approved());

        var result = await service.ConfirmAsync(RequestId, Confirm(documentId: 777), KeyText, CancellationToken.None);
        var linked = await service.ConfirmAsync(RequestId, Confirm(documentId: FakeStore.StageDocumentId), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.DocumentNotOnRequest, SchedulingCodes.DocumentNotOnRequest), (result.Outcome, result.Code));
        Assert.Equal(FakeStore.StageDocumentId, store.Confirmed!.Value.Confirmation.DocumentId);
        Assert.Equal(ScheduleOutcome.Done, linked.Outcome);
    }

    [Fact]
    public async Task Confirm_WithoutAPackage_HasNoProcedures()
    {
        var (service, store) = Service(Approved() with { PackageId = null });

        await service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);

        Assert.Empty(store.Confirmed!.Value.Confirmation.Procedures);
    }

    [Fact]
    public async Task Confirm_WithoutAClinic_IsAFieldError()
    {
        var (service, _) = Service(Approved() with { ClinicId = null, AppointmentDate = null, AppointmentStartTime = null, TimeZoneId = null });

        var result = await service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);

        Assert.Equal([RequestSchedulingService.NoClinic], result.Errors![SchedulingFields.ClinicId]);
    }

    [Fact]
    public async Task Confirm_WithoutASlot_NeedsOneChosen()
    {
        var unscheduled = Approved() with { AppointmentDate = null, AppointmentStartTime = null, TimeZoneId = null };

        var missing = await Service(unscheduled).Service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);
        var chosen = await Service(unscheduled).Service.ConfirmAsync(RequestId, Confirm(date: Monday, time: "10:00"), KeyText, CancellationToken.None);

        Assert.Contains(SchedulingFields.AppointmentDate, missing.Errors!.Keys);
        Assert.Equal(ScheduleOutcome.Done, chosen.Outcome);
    }

    [Fact]
    public async Task AReplay_AnswersTheSame_AndAKeyUsedForSomethingElse_IsAConflict()
    {
        var replay = Service(Confirmed(version: 42));
        replay.Store.Keys[Key] = KeyUse.ConfirmSchedule;
        var reused = Service(Approved());
        reused.Store.Keys[Key] = KeyUse.Other;

        var replayed = await replay.Service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);
        var conflict = await reused.Service.ConfirmAsync(RequestId, Confirm(), KeyText, CancellationToken.None);
        var crossed = await replay.Service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.Replayed, new DecisionResult(RequestId, MedicalRequestStage.Scheduled, 42)), (replayed.Outcome, replayed.Result!));
        Assert.Equal((ScheduleOutcome.KeyReused, SchedulingCodes.IdempotencyKeyReused), (conflict.Outcome, conflict.Code));
        Assert.Equal(ScheduleOutcome.KeyReused, crossed.Outcome);
        Assert.Null(replay.Store.Confirmed);
    }

    // ---- Reschedule ----

    [Fact]
    public async Task Reschedule_AtTheSameClinic_Commits_WithAnOutboxEventWithoutTheNote()
    {
        var (service, store) = Service(Confirmed());

        var result = await service.RescheduleAsync(RequestId, Move(note: "Crew delayed at port."), KeyText, CancellationToken.None);

        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Scheduled, 42), result.Result);
        var (change, max, outbox) = store.Rescheduled!.Value;
        Assert.Equal((ClinicId, Tuesday, new TimeOnly(9, 0), Manila, "crew-unavailable", "Crew delayed at port.", (string?)null, Scheduler, Now, Key, 3),
            (change.ClinicId, change.AppointmentDate, change.AppointmentStartTime, change.TimeZoneId, change.ReasonCode, change.Note,
                change.ReferenceNumber, change.ChangedBy, change.ChangedAt, change.IdempotencyKey, max));
        Assert.True(store.SlotLocked);
        Assert.Equal(
            new MedicalRequestRescheduledEvent(
                RequestId, 3, 458, ClinicId, Monday, Ten, ClinicId, Tuesday, new TimeOnly(9, 0), Manila, "crew-unavailable", Scheduler, Now),
            JsonSerializer.Deserialize<MedicalRequestRescheduledEvent>(outbox.Payload, Web));
        Assert.DoesNotContain("Crew delayed", outbox.Payload);
    }

    [Fact]
    public async Task Reschedule_ToAnotherClinic_NeedsItsReference_AndAnOfferedClinicWithTheServices()
    {
        var noReference = await Service(Confirmed()).Service.RescheduleAsync(RequestId, Move(clinicId: OtherClinicId), KeyText, CancellationToken.None);
        var inactive = Service(Confirmed());
        inactive.Store.Clinics[OtherClinicId] = Clinic(OtherClinicId, active: false);
        var withoutPeme = Service(Confirmed());
        withoutPeme.Store.Clinics[OtherClinicId] = Clinic(OtherClinicId, services: [Vaccination]);
        var fine = Service(Confirmed());
        fine.Store.Clinics[OtherClinicId] = Clinic(OtherClinicId);

        var inactiveResult = await inactive.Service.RescheduleAsync(RequestId, Move(clinicId: OtherClinicId, reference: "HF-1"), KeyText, CancellationToken.None);
        var withoutPemeResult = await withoutPeme.Service.RescheduleAsync(RequestId, Move(clinicId: OtherClinicId, reference: "HF-1"), KeyText, CancellationToken.None);
        var fineResult = await fine.Service.RescheduleAsync(RequestId, Move(clinicId: OtherClinicId, reference: "HF-1"), KeyText, CancellationToken.None);

        Assert.Equal([RequestSchedulingService.NewClinicNeedsReference], noReference.Errors![SchedulingFields.ReferenceNumber]);
        Assert.Equal([ClinicScheduleValidator.ClinicUnavailable], inactiveResult.Errors![SchedulingFields.ClinicId]);
        Assert.Equal([ClinicScheduleValidator.ClinicMissingServices], withoutPemeResult.Errors![SchedulingFields.ClinicId]);
        Assert.Equal((ScheduleOutcome.Done, "HF-1"), (fineResult.Outcome, fine.Store.Rescheduled!.Value.Change.ReferenceNumber));
    }

    [Fact]
    public async Task Reschedule_TheFields_AreCheckedBeforeTheRowIsLocked()
    {
        var (service, store) = Service(Confirmed());

        var result = await service.RescheduleAsync(
            RequestId, new RescheduleInput(null, null, null, null, " ", new string('x', 501), "bad ref"), KeyText, CancellationToken.None);

        Assert.Equal(
            [SchedulingFields.Version, SchedulingFields.ClinicId, SchedulingFields.AppointmentDate, SchedulingFields.AppointmentStartTime,
                SchedulingFields.ReferenceNumber, SchedulingFields.ReasonCode, SchedulingFields.Note],
            result.Errors!.Keys);
        Assert.False(store.Began);
    }

    [Fact]
    public async Task Reschedule_AnUnknownReason_OrTheSameSlot_IsAFieldError()
    {
        var unknown = await Service(Confirmed()).Service.RescheduleAsync(RequestId, Move(reason: "weather"), KeyText, CancellationToken.None);
        var same = await Service(Confirmed()).Service.RescheduleAsync(RequestId, Move(date: Monday, time: "10:00"), KeyText, CancellationToken.None);

        Assert.Equal([RequestSchedulingService.ReasonUnavailable], unknown.Errors![SchedulingFields.ReasonCode]);
        Assert.Equal([RequestSchedulingService.SameSlot], same.Errors![SchedulingFields.AppointmentStartTime]);
    }

    [Fact]
    public async Task Reschedule_OnlyAConfirmedSchedule()
    {
        var approved = await Service(Approved()).Service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);
        var older = await Service(Confirmed() with { ScheduleConfirmed = false }).Service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.WrongStatus, SchedulingCodes.NotScheduled, MedicalRequestStage.Approved), (approved.Outcome, approved.Code, approved.Status!.Value));
        Assert.Equal((ScheduleOutcome.WrongStatus, MedicalRequestStage.Scheduled), (older.Outcome, older.Status!.Value));
    }

    [Fact]
    public async Task Reschedule_StopsAtTheLimit_FromTheSettings()
    {
        var atDefault = await Service(Confirmed(count: 3)).Service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);
        var raised = await Service(Confirmed(count: 3), max: 4).Service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.RescheduleLimit, SchedulingCodes.RescheduleLimit), (atDefault.Outcome, atDefault.Code));
        Assert.Equal("request 1949: reschedule refused, reschedule-limit", atDefault.Refusal);
        Assert.Equal(ScheduleOutcome.Done, raised.Outcome);
    }

    [Fact]
    public async Task Reschedule_AfterAMissedAppointment_IsAllowed_UntilCheckIn()
    {
        // M10. Monday 10:00 in Manila is 02:00 UTC: the appointment has started and the crew member hasn't checked in.
        var atStart = new DateTimeOffset(2026, 2, 23, 2, 0, 0, TimeSpan.Zero);
        var (service, store) = Service(Confirmed(), now: atStart);

        var result = await service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);

        Assert.Equal(ScheduleOutcome.Done, result.Outcome);
        Assert.NotNull(store.Rescheduled);
    }

    [Fact]
    public async Task Reschedule_ToAFullSlot_IsSlotTaken()
    {
        var (service, store) = Service(Confirmed());
        store.Bookings = 2;

        var result = await service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);

        Assert.Equal((ScheduleOutcome.SlotTaken, "request 1949: reschedule refused, slot-taken"), (result.Outcome, result.Refusal));
    }

    [Fact]
    public async Task Reschedule_AStaleVersion_IsAConflict()
    {
        var result = await Service(Confirmed(version: 44)).Service.RescheduleAsync(RequestId, Move(), KeyText, CancellationToken.None);

        Assert.Equal(ScheduleOutcome.StaleVersion, result.Outcome);
    }

    private sealed class FakeStore(SchedulingState? state) : IRequestSchedulingStore, IRequestSchedulingSession
    {
        public const int StageDocumentId = 140;

        public static readonly IReadOnlyList<ProcedureTemplate> Package = [new("ECG", ProcedureKind.Diagnostic, false, 10)];

        public bool Began { get; private set; }

        public (int UserId, bool CanApprove)? AskedAs { get; private set; }

        public bool SlotLocked { get; private set; }

        public int Bookings { get; set; }

        public Dictionary<Guid, KeyUse> Keys { get; } = [];

        public Dictionary<int, Application.MedicalRequests.ClinicFacts> Clinics { get; } = new() { [ClinicId] = Clinic() };

        public (ScheduleConfirmation Confirmation, OutboxEvent Outbox)? Confirmed { get; private set; }

        public (ScheduleChangeDetails Change, int Max, OutboxEvent Outbox)? Rescheduled { get; private set; }

        public SchedulingState State => state!;

        public Task<IRequestSchedulingSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult<IRequestSchedulingSession?>(state?.Id == requestId ? this : null);
        }

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<Application.MedicalRequests.ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken) =>
            Task.FromResult(Clinics.GetValueOrDefault(clinicId));

        public Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken)
        {
            SlotLocked = true;
            return Task.CompletedTask;
        }

        public Task<int> CountBookingsAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken) =>
            Task.FromResult(Bookings);

        public Task<bool> IsStageDocumentAsync(int documentId, CancellationToken cancellationToken) =>
            Task.FromResult(documentId == StageDocumentId);

        public Task<IReadOnlyList<ProcedureTemplate>> PackageProceduresAsync(int packageId, CancellationToken cancellationToken) =>
            Task.FromResult(Package);

        public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
            Task.FromResult(reasonCode is "crew-unavailable" or "clinic-request");

        public Task<uint> ConfirmAsync(ScheduleConfirmation confirmation, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Confirmed = (confirmation, outbox);
            return Task.FromResult(state!.Version + 1);
        }

        public Task<uint> RescheduleAsync(ScheduleChangeDetails change, int maxReschedules, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Rescheduled = (change, maxReschedules, outbox);
            return Task.FromResult(state!.Version + 1);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FakePermissions(params string[] granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }
}
