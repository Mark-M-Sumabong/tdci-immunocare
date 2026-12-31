using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// Check In and Update Progress (medical-request-detail.md, M3, M4, 11.3): the checks, their order and what is saved.
/// The appointment is Tuesday 15 December 2026 in Manila; "now" is 10:30 that day (02:30 UTC).
/// </summary>
public sealed class RequestExaminationServiceTests
{
    private const int RequestId = 1949;
    private const int Tracker = 31;
    private const string Manila = "Asia/Manila";
    private const string KeyText = "6d7e8f9a-0b1c-4d2e-8f3a-4b5c6d7e8f9a";
    private static readonly Guid Key = Guid.Parse(KeyText);
    private static readonly DateOnly AppointmentDay = new(2026, 12, 15);
    private static readonly DateTimeOffset Now = new(2026, 12, 15, 2, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset CheckedInAt = new(2026, 12, 15, 2, 5, 0, TimeSpan.Zero);
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private const int PhysicalExam = 101;
    private const int DrugTest = 102;
    private const int Evaluation = 103;
    private const int ChestXray = 104;

    private static readonly ProcedureState[] Procedures =
    [
        new(PhysicalExam, ProcedureKind.Examination, false, ProcedureStatus.Scheduled, null, null),
        new(DrugTest, ProcedureKind.DrugTest, true, ProcedureStatus.Scheduled, null, null),
        new(Evaluation, ProcedureKind.Evaluation, false, ProcedureStatus.Pending, null, null),
        new(ChestXray, ProcedureKind.Imaging, false, ProcedureStatus.Completed, CheckedInAt.AddMinutes(10), null),
    ];

    private static ExaminationState Scheduled(uint version = 41) => new(
        RequestId, MedicalRequestStage.Scheduled, version, ClientId: 3, CrewMemberId: 458, ClinicId: 7, AppointmentDay, Manila,
        ScheduleConfirmed: true, CheckedInAt: null, Procedures);

    private static ExaminationState InExamination(uint version = 42) =>
        Scheduled(version) with { Stage = MedicalRequestStage.InProgress, CheckedInAt = CheckedInAt };

    private static ProgressInput Progress(uint? version = 42, params ProcedureProgressInput[] procedures) => new(version, procedures);

    private static ProcedureProgressInput Item(int id, string status, DateTimeOffset? completedAt = null, string? reason = null) =>
        new(id, status, completedAt, reason);

    private static (RequestExaminationService Service, FakeStore Store) Service(
        ExaminationState? state, bool canTrack = true, bool canApprove = false, DateTimeOffset? now = null)
    {
        var store = new FakeStore(state);
        var granted = new List<string>();
        if (canTrack)
        {
            granted.Add(Permissions.MedicalRequestsTrackExamination);
        }

        if (canApprove)
        {
            granted.Add(Permissions.MedicalRequestsApprove);
        }

        return (new RequestExaminationService(store, new FakeUser(Tracker), new FakePermissions([.. granted]), new FixedClock(now ?? Now)), store);
    }

    // ---- Check In ----

    [Fact]
    public async Task CheckIn_Now_CommitsWithAnOutboxEventOfIdsOnly()
    {
        var (service, store) = Service(Scheduled());

        var result = await service.CheckInAsync(RequestId, new CheckInInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.InProgress, 42), result.Result);
        var (checkIn, outbox) = store.CheckedIn!.Value;
        Assert.Equal(new CheckInDetails(Now, Tracker, Now, Key), checkIn);
        Assert.Equal((MedicalRequestCheckedInEvent.Type, 1), (outbox.Type, outbox.PayloadVersion));
        Assert.Equal(
            new MedicalRequestCheckedInEvent(RequestId, 3, 458, 7, Now, Tracker),
            JsonSerializer.Deserialize<MedicalRequestCheckedInEvent>(outbox.Payload, Web));
    }

    [Fact]
    public async Task CheckIn_AtAnEarlierTimeThatDay_KeepsThatTime()
    {
        var (service, store) = Service(Scheduled());

        await service.CheckInAsync(RequestId, new CheckInInput(41, CheckedInAt), KeyText, CancellationToken.None);

        Assert.Equal(CheckedInAt, store.CheckedIn!.Value.CheckIn.CheckedInAt);
    }

    [Fact]
    public async Task CheckIn_BeforeTheAppointmentDay_IsRefused_AndWorthAuditing()
    {
        // 23:59 on 14 December in Manila.
        var dayBefore = new DateTimeOffset(2026, 12, 14, 15, 59, 0, TimeSpan.Zero);
        var (service, store) = Service(Scheduled(), now: dayBefore);

        var result = await service.CheckInAsync(RequestId, new CheckInInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.BeforeAppointment, ExaminationCodes.BeforeAppointment, "request 1949: check-in refused, before-appointment"),
            (result.Outcome, result.Code, result.Refusal));
        Assert.Null(store.CheckedIn);
    }

    [Fact]
    public async Task CheckIn_ATimeBeforeTheAppointmentDay_IsAFieldError()
    {
        var lastNight = new DateTimeOffset(2026, 12, 14, 15, 0, 0, TimeSpan.Zero);

        var result = await Service(Scheduled()).Service.CheckInAsync(RequestId, new CheckInInput(41, lastNight), KeyText, CancellationToken.None);

        Assert.Equal(ExaminationOutcome.Invalid, result.Outcome);
        Assert.Equal([RequestExaminationService.CheckInBeforeAppointmentDay], result.Errors![ExaminationFields.CheckedInAt]);
    }

    [Fact]
    public async Task CheckIn_ATimeInTheFuture_IsRefusedBeforeAnythingIsRead()
    {
        var (service, store) = Service(Scheduled());

        var result = await service.CheckInAsync(RequestId, new CheckInInput(41, Now.AddMinutes(1)), KeyText, CancellationToken.None);

        Assert.Equal([RequestExaminationService.CheckInInFuture], result.Errors![ExaminationFields.CheckedInAt]);
        Assert.False(store.Began);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Approved, true)]
    [InlineData(MedicalRequestStage.Scheduled, false)]
    [InlineData(MedicalRequestStage.InProgress, true)]
    public async Task CheckIn_OnlyAConfirmedSchedule_ChecksIn(MedicalRequestStage stage, bool confirmed)
    {
        var result = await Service(Scheduled() with { Stage = stage, ScheduleConfirmed = confirmed }).Service
            .CheckInAsync(RequestId, new CheckInInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.WrongStatus, ExaminationCodes.NotScheduled, stage), (result.Outcome, result.Code, result.Status!.Value));
    }

    [Fact]
    public async Task CheckIn_AStaleVersion_IsAConflict()
    {
        var result = await Service(Scheduled(version: 44)).Service.CheckInAsync(RequestId, new CheckInInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal(ExaminationOutcome.StaleVersion, result.Outcome);
    }

    [Fact]
    public async Task CheckIn_TheSameKeyAgain_AnswersTheSame_EvenAfterTheRequestMovedOn()
    {
        var (service, store) = Service(InExamination(version: 42));
        store.Keys[Key] = KeyUse.CheckIn;

        var result = await service.CheckInAsync(RequestId, new CheckInInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.Replayed, new DecisionResult(RequestId, MedicalRequestStage.InProgress, 42)), (result.Outcome, result.Result!));
        Assert.Null(store.CheckedIn);
    }

    [Fact]
    public async Task CheckIn_AKeyUsedForAnotherChange_IsAConflict()
    {
        var (service, store) = Service(Scheduled());
        store.Keys[Key] = KeyUse.Reschedule;

        var result = await service.CheckInAsync(RequestId, new CheckInInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.KeyReused, SchedulingCodes.IdempotencyKeyReused), (result.Outcome, result.Code));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task CheckIn_WithoutAValidKey_IsInvalid(string? key)
    {
        var (service, store) = Service(Scheduled());

        var result = await service.CheckInAsync(RequestId, new CheckInInput(41, null), key, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.Invalid, SchedulingCodes.IdempotencyKey), (result.Outcome, result.Code));
        Assert.False(store.Began);
    }

    [Fact]
    public async Task CheckIn_WithoutThePermission_IsForbidden_AndReadsNothing()
    {
        var (service, store) = Service(Scheduled(), canTrack: false);

        var result = await service.CheckInAsync(RequestId, new CheckInInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal(ExaminationOutcome.Forbidden, result.Outcome);
        Assert.False(store.Began);
    }

    [Fact]
    public async Task CheckIn_ARequestTheViewerCantOpen_IsNotFound_AndTheStoreIsAskedWithTheViewersRights()
    {
        var (service, store) = Service(Scheduled(), canApprove: true);

        var result = await service.CheckInAsync(4040, new CheckInInput(41, null), KeyText, CancellationToken.None);

        Assert.Equal(ExaminationOutcome.NotFound, result.Outcome);
        Assert.Equal((Tracker, true), store.AskedAs);
    }

    [Fact]
    public async Task CheckIn_WithoutAVersion_IsAFieldError()
    {
        var result = await Service(Scheduled()).Service.CheckInAsync(RequestId, new CheckInInput(null, null), KeyText, CancellationToken.None);

        Assert.True(result.Errors!.ContainsKey(ExaminationFields.Version));
    }

    // ---- Update Progress ----

    [Fact]
    public async Task Progress_SavesTheChanges_WithAnOutboxEventOfIdsKindsAndStatusesOnly()
    {
        var (service, store) = Service(InExamination());
        var finished = CheckedInAt.AddMinutes(15);

        var result = await service.UpdateProgressAsync(
            RequestId,
            Progress(42, Item(PhysicalExam, "Completed", finished), Item(DrugTest, "NotRequired")),
            KeyText,
            CancellationToken.None);

        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.InProgress, 43), result.Result);
        var (update, outbox) = store.Updated!.Value;
        Assert.Equal((Tracker, Now, Key), (update.ChangedBy, update.ChangedAt, update.IdempotencyKey));
        Assert.Equal(
            [new ProcedureProgress(PhysicalExam, ProcedureStatus.Completed, finished, null), new ProcedureProgress(DrugTest, ProcedureStatus.NotRequired, null, null)],
            update.Procedures);
        var payload = JsonSerializer.Deserialize<MedicalRequestProgressUpdatedEvent>(outbox.Payload, Web)!;
        Assert.Equal((MedicalRequestProgressUpdatedEvent.Type, RequestId, 458, Tracker), (outbox.Type, payload.RequestId, payload.CrewMemberId, payload.ChangedBy));
        Assert.Equal(
            [new ProcedureProgressEvent(PhysicalExam, "Examination", "Completed", null), new ProcedureProgressEvent(DrugTest, "DrugTest", "NotRequired", null)],
            payload.Procedures);
        Assert.DoesNotContain("Physical", outbox.Payload);
    }

    [Fact]
    public async Task Progress_CompletedWithoutATime_IsCompletedNow()
    {
        var (service, store) = Service(InExamination());

        await service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal(Now, store.Updated!.Value.Update.Procedures[0].CompletedAt);
    }

    [Fact]
    public async Task Progress_AWaivedProcedure_NeedsAnActiveReason()
    {
        var (service, store) = Service(InExamination());

        var missing = await service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Waived")), KeyText, CancellationToken.None);
        var unknown = await service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Waived", reason: "retired")), KeyText, CancellationToken.None);
        var good = await service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Waived", reason: " clinic-unable ")), KeyText, CancellationToken.None);

        Assert.Equal([RequestExaminationService.ReasonRequired], missing.Errors!["procedures[0].reasonCode"]);
        Assert.Equal([RequestExaminationService.ReasonUnavailable], unknown.Errors!["procedures[0].reasonCode"]);
        Assert.Equal(ExaminationOutcome.Done, good.Outcome);
        Assert.Equal("clinic-unable", store.Updated!.Value.Update.Procedures[0].ReasonCode);
    }

    [Fact]
    public async Task Progress_TheRulesForEachKind_AreFieldErrorsAtTheProcedure()
    {
        var (service, store) = Service(InExamination());

        var result = await service.UpdateProgressAsync(
            RequestId,
            Progress(42, Item(Evaluation, "Completed"), Item(PhysicalExam, "NotRequired"), Item(DrugTest, "Waived", reason: "clinic-unable")),
            KeyText,
            CancellationToken.None);

        Assert.Equal(ExaminationOutcome.Invalid, result.Outcome);
        Assert.Equal([RequestExaminationService.EvaluationNotHere], result.Errors!["procedures[0].status"]);
        Assert.Equal([RequestExaminationService.NotRequiredOnlyConditional], result.Errors!["procedures[1].status"]);
        Assert.Equal([RequestExaminationService.WaivedNotConditional], result.Errors!["procedures[2].status"]);
        Assert.Null(store.Updated);
    }

    [Fact]
    public async Task Progress_ACompletedTime_IsAfterTheCheckIn_AndNotInTheFuture()
    {
        var service = Service(InExamination()).Service;

        var early = await service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed", CheckedInAt.AddMinutes(-1))), KeyText, CancellationToken.None);
        var future = await service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed", Now.AddMinutes(1))), KeyText, CancellationToken.None);

        Assert.Equal([RequestExaminationService.CompletedBeforeCheckIn], early.Errors!["procedures[0].completedAt"]);
        Assert.Equal([RequestExaminationService.CompletedInFuture], future.Errors!["procedures[0].completedAt"]);
    }

    [Fact]
    public async Task Progress_ACompletedTime_InTheCheckInsOwnMinute_IsTheCheckIn()
    {
        // The form sends no seconds: checked in at 02:05:40, completed "02:05".
        var arrived = CheckedInAt.AddSeconds(40);
        var (service, store) = Service(InExamination() with { CheckedInAt = arrived });

        var sameMinute = await service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed", CheckedInAt)), KeyText, CancellationToken.None);
        var minuteBefore = await service.UpdateProgressAsync(
            RequestId, Progress(42, Item(PhysicalExam, "Completed", CheckedInAt.AddMinutes(-1))), KeyText, CancellationToken.None);

        Assert.Equal(ExaminationOutcome.Done, sameMinute.Outcome);
        Assert.Equal(arrived, store.Updated!.Value.Update.Procedures[0].CompletedAt);
        Assert.Equal([RequestExaminationService.CompletedBeforeCheckIn], minuteBefore.Errors!["procedures[0].completedAt"]);
    }

    [Theory]
    [InlineData("Pending")]
    [InlineData("completed")]
    [InlineData("2")]
    [InlineData("Cleared")]
    [InlineData(null)]
    public async Task Progress_OnlyTheExactSettableNames_AreAccepted(string? status)
    {
        var result = await Service(InExamination()).Service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, status!)), KeyText, CancellationToken.None);

        Assert.Equal([RequestExaminationService.StatusUnknown], result.Errors!["procedures[0].status"]);
    }

    [Fact]
    public async Task Progress_NoProcedures_OrOneListedTwice_IsAFieldError()
    {
        var service = Service(InExamination()).Service;

        var none = await service.UpdateProgressAsync(RequestId, Progress(42), KeyText, CancellationToken.None);
        var twice = await service.UpdateProgressAsync(
            RequestId, Progress(42, Item(PhysicalExam, "InProgress"), Item(PhysicalExam, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal([RequestExaminationService.ChooseProcedures], none.Errors![ExaminationFields.Procedures]);
        Assert.Equal([RequestExaminationService.ProcedureTwice], twice.Errors!["procedures[1].id"]);
    }

    [Fact]
    public async Task Progress_AProcedureNotOnTheRequest_IsAConflict()
    {
        var result = await Service(InExamination()).Service.UpdateProgressAsync(RequestId, Progress(42, Item(999, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.ProcedureNotOnRequest, ExaminationCodes.ProcedureNotOnRequest), (result.Outcome, result.Code));
    }

    [Fact]
    public async Task Progress_NothingChanged_SavesNothing_AndKeepsTheVersion()
    {
        var (service, store) = Service(InExamination());

        var result = await service.UpdateProgressAsync(
            RequestId, Progress(42, Item(ChestXray, "Completed", CheckedInAt.AddMinutes(10)), Item(PhysicalExam, "Scheduled")), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.Done, 42u), (result.Outcome, result.Result!.Version));
        Assert.Null(store.Updated);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.ForReview)]
    public async Task Progress_OnlyACheckedInRequest_IsUpdated(MedicalRequestStage stage)
    {
        var result = await Service(InExamination() with { Stage = stage }).Service
            .UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.WrongStatus, ExaminationCodes.NotInExamination), (result.Outcome, result.Code));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task CheckIn_And_Progress_OnAClosedRequest_AreRequestClosed(MedicalRequestStage stage)
    {
        var checkedIn = await Service(Scheduled() with { Stage = stage }).Service
            .CheckInAsync(RequestId, new CheckInInput(41, null), KeyText, CancellationToken.None);
        var progressed = await Service(InExamination() with { Stage = stage }).Service
            .UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.WrongStatus, ClosedRequests.Code, stage), (checkedIn.Outcome, checkedIn.Code, checkedIn.Status!.Value));
        Assert.Equal((ExaminationOutcome.WrongStatus, ClosedRequests.Code, stage), (progressed.Outcome, progressed.Code, progressed.Status!.Value));
    }

    [Fact]
    public async Task Progress_AnOlderInProgressRequestWithoutACheckIn_IsNotUpdated()
    {
        var result = await Service(InExamination() with { CheckedInAt = null }).Service
            .UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal(ExaminationOutcome.WrongStatus, result.Outcome);
    }

    [Fact]
    public async Task Progress_AStaleVersion_IsAConflict()
    {
        var result = await Service(InExamination(version: 45)).Service
            .UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal(ExaminationOutcome.StaleVersion, result.Outcome);
    }

    [Fact]
    public async Task Progress_TheSameKeyAgain_AnswersTheSame()
    {
        var (service, store) = Service(InExamination(version: 43));
        store.Keys[Key] = KeyUse.UpdateProgress;

        var result = await service.UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal((ExaminationOutcome.Replayed, 43u), (result.Outcome, result.Result!.Version));
        Assert.Null(store.Updated);
    }

    [Fact]
    public async Task Progress_WithoutThePermission_IsForbidden()
    {
        var result = await Service(InExamination(), canTrack: false).Service
            .UpdateProgressAsync(RequestId, Progress(42, Item(PhysicalExam, "Completed")), KeyText, CancellationToken.None);

        Assert.Equal(ExaminationOutcome.Forbidden, result.Outcome);
    }

    private sealed class FakeStore(ExaminationState? state) : IRequestExaminationStore, IRequestExaminationSession
    {
        public bool Began { get; private set; }

        public (int UserId, bool CanApprove)? AskedAs { get; private set; }

        public Dictionary<Guid, KeyUse> Keys { get; } = [];

        public (CheckInDetails CheckIn, OutboxEvent Outbox)? CheckedIn { get; private set; }

        public (ProgressUpdate Update, OutboxEvent Outbox)? Updated { get; private set; }

        public ExaminationState State => state!;

        public Task<IRequestExaminationSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult<IRequestExaminationSession?>(state?.Id == requestId ? this : null);
        }

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<bool> IsActiveWaiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
            Task.FromResult(reasonCode is "clinic-unable" or "crew-declined");

        public Task<uint> CheckInAsync(CheckInDetails checkIn, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            CheckedIn = (checkIn, outbox);
            return Task.FromResult(state!.Version + 1);
        }

        public Task<uint> UpdateProgressAsync(ProgressUpdate update, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            Updated = (update, outbox);
            return Task.FromResult(state!.Version + 1);
        }

        public Task<IReadOnlyList<WaiveReasonView>?> WaiveReasonsAsync(
            int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult<IReadOnlyList<WaiveReasonView>?>(
                state?.Id == requestId ? [new WaiveReasonView("clinic-unable", "Clinic unable to perform")] : null);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    // ---- Waive reasons ----

    [Fact]
    public async Task TheWaiveReasons_AreListed_ForSomeoneWhoTracksTheExamination_WithTheirApproval()
    {
        var (service, store) = Service(InExamination(), canApprove: true);

        var reasons = await service.WaiveReasonsAsync(InExamination().Id, CancellationToken.None);

        Assert.Equal(["clinic-unable"], reasons!.Select(r => r.Code));
        Assert.Equal((Tracker, true), store.AskedAs);
    }

    [Fact]
    public async Task TheWaiveReasons_AreNotListed_WithoutThePermission_OrForARequestTheViewerCantOpen()
    {
        var (withoutPermission, store) = Service(InExamination(), canTrack: false);
        Assert.Null(await withoutPermission.WaiveReasonsAsync(InExamination().Id, CancellationToken.None));
        Assert.Null(store.AskedAs);

        Assert.Null(await Service(InExamination()).Service.WaiveReasonsAsync(InExamination().Id + 1, CancellationToken.None));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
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
