using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Clinic Scheduled stage (medical-request-detail.md, section 10): POST /api/medical-requests/{id}/confirm-schedule
// and /reschedule. Staff record the clinic's confirmation on its behalf. TODO(clinic-integration): a clinic
// integration calls the same commands.

/// <summary>POST .../{id}/confirm-schedule as the browser sends it. The idempotency key is a header.</summary>
/// <param name="AppointmentDate">Left out (with the time) to confirm the requested slot.</param>
/// <param name="AppointmentStartTime"><c>HH:mm</c> on the clinic's clock.</param>
/// <param name="ReferenceNumber">The clinic's reference: required, 1–50 letters, digits and <c>-/_.</c>.</param>
/// <param name="DocumentId">An appointment confirmation already uploaded to this request (S6); optional.</param>
public sealed record ConfirmScheduleInput(
    uint? Version,
    DateOnly? AppointmentDate,
    string? AppointmentStartTime,
    string? ReferenceNumber,
    int? DocumentId);

/// <summary>POST .../{id}/reschedule as the browser sends it.</summary>
/// <param name="ReasonCode">A <see cref="RescheduleReason"/> code of the client.</param>
/// <param name="Note">Optional, at most 500 characters, no medical details.</param>
/// <param name="ReferenceNumber">Required when the clinic changes; left out keeps the current one.</param>
public sealed record RescheduleInput(
    uint? Version,
    int? ClinicId,
    DateOnly? AppointmentDate,
    string? AppointmentStartTime,
    string? ReasonCode,
    string? Note,
    string? ReferenceNumber);

/// <summary>The scheduling commands' field keys.</summary>
public static class SchedulingFields
{
    public const string Version = "version";
    public const string ClinicId = "clinicId";
    public const string AppointmentDate = "appointmentDate";
    public const string AppointmentStartTime = "appointmentStartTime";
    public const string ReferenceNumber = "referenceNumber";
    public const string DocumentId = "documentId";
    public const string ReasonCode = "reasonCode";
    public const string Note = "note";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a refused scheduling command's problem (section 10.3).</summary>
public static class SchedulingCodes
{
    public const string IdempotencyKey = "idempotency-key";
    public const string NotApproved = "not-approved";
    public const string NotScheduled = "not-scheduled";
    public const string SlotTaken = "slot-taken";
    public const string StaleVersion = "stale-version";
    public const string IdempotencyKeyReused = "idempotency-key-reused";
    public const string RescheduleLimit = "reschedule-limit";
    public const string AppointmentStarted = "appointment-started";
    public const string DocumentNotOnRequest = "document-not-on-request";
}

/// <summary>Scheduling's settings; <c>Scheduling:MaxReschedules</c> in the configuration.</summary>
public sealed class SchedulingSettings
{
    public const string Section = "Scheduling";
    public const int DefaultMaxReschedules = 3;

    /// <summary>The most times a confirmed appointment may be moved (S5).</summary>
    public int MaxReschedules { get; init; } = DefaultMaxReschedules;

    /// <summary>
    /// A reschedule request's new date is at least this many working days after today (request actions, decision 7).
    /// TODO(business-review): 1 is the mockup's "at least 1 business day".
    /// </summary>
    public int MinRescheduleNoticeWorkingDays { get; init; } = 1;
}

public enum ScheduleCommand
{
    Confirm,
    Reschedule,
}

public enum ScheduleOutcome
{
    Done,

    /// <summary>The same key already made the same command on this request: the same answer again.</summary>
    Replayed,

    /// <summary>Field errors, or a missing or malformed key (<see cref="ScheduleResult.Code"/>).</summary>
    Invalid,

    NotFound,

    /// <summary>The viewer can't schedule (the API's filter normally answers first).</summary>
    Forbidden,

    /// <summary>Not approved (confirm) or not a confirmed schedule (reschedule): 409, with the current status.</summary>
    WrongStatus,

    /// <summary>The slot is full, or the clinic closed that day.</summary>
    SlotTaken,

    StaleVersion,

    /// <summary>The key already made another change on this request.</summary>
    KeyReused,

    RescheduleLimit,

    /// <summary>Confirming: the held slot's time has passed.</summary>
    AppointmentStarted,

    /// <summary>The linked document isn't one of this request's own clinic-scheduling uploads.</summary>
    DocumentNotOnRequest,
}

/// <param name="Status">For <see cref="ScheduleOutcome.WrongStatus"/>: the request's current status.</param>
/// <param name="Refusal">For a refusal worth auditing (slot taken, limit, a held slot past): the access log's detail, ids and codes only.</param>
public sealed record ScheduleResult(
    ScheduleOutcome Outcome,
    DecisionResult? Result = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null,
    string? Refusal = null);

/// <summary>What the store reads about a request under the command's row lock.</summary>
/// <param name="ScheduleConfirmed">The clinic's schedule was confirmed (<see cref="MedicalRequest.IsScheduleConfirmed"/>).</param>
/// <param name="ServiceTypeIds">The request's selected services: a new clinic must offer them all.</param>
/// <param name="JoiningDate">The deployment's joining date, if any: the appointment can't be after it.</param>
public sealed record SchedulingState(
    int Id,
    MedicalRequestStage Stage,
    uint Version,
    int ClientId,
    int CrewMemberId,
    int? ClinicId,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    string? TimeZoneId,
    bool ScheduleConfirmed,
    int RescheduleCount,
    int? PackageId,
    IReadOnlyList<int> ServiceTypeIds,
    DateOnly? JoiningDate);

/// <summary>What an idempotency key already did on a request.</summary>
public enum KeyUse
{
    ConfirmSchedule,
    Reschedule,

    /// <summary>The check-in (Medical Examination, M3).</summary>
    CheckIn,

    /// <summary>An Update Progress (M4).</summary>
    UpdateProgress,

    /// <summary>Record Results &amp; Clearance (section 12).</summary>
    RecordResults,

    /// <summary>A correction of recorded results (R7).</summary>
    CorrectResults,

    /// <summary>Finalize &amp; Release to Deployment (section 13).</summary>
    Finalize,

    /// <summary>A cancellation (medical-request-actions.md, C4).</summary>
    Cancel,

    /// <summary>An edit of the details that changed something (E5); an edit that changed nothing leaves no trace.</summary>
    EditDetails,

    /// <summary>A document review: verify, reject, replace or set applicability (document verification, D3 to D5).</summary>
    DocumentReview,

    /// <summary>A change request created or submitted, or a decision on one of its steps (medical-request-actions.md, decision 3).</summary>
    ChangeRequest,

    /// <summary>Another transition (an approval, say).</summary>
    Other,
}

/// <summary>The outbox message a confirmation writes (S11): ids, dates and times only.</summary>
public sealed record MedicalRequestScheduledEvent(
    int RequestId,
    int ClientId,
    int CrewMemberId,
    int ClinicId,
    DateOnly AppointmentDate,
    TimeOnly AppointmentStartTime,
    string TimeZoneId,
    int ConfirmedBy,
    DateTimeOffset ConfirmedAt)
{
    public const string Type = "MedicalRequestScheduled";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}

/// <summary>The outbox message a reschedule writes (S11). The note is never included.</summary>
public sealed record MedicalRequestRescheduledEvent(
    int RequestId,
    int ClientId,
    int CrewMemberId,
    int OldClinicId,
    DateOnly OldAppointmentDate,
    TimeOnly OldAppointmentStartTime,
    int NewClinicId,
    DateOnly NewAppointmentDate,
    TimeOnly NewAppointmentStartTime,
    string TimeZoneId,
    string ReasonCode,
    int ChangedBy,
    DateTimeOffset ChangedAt)
{
    public const string Type = "MedicalRequestRescheduled";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}

/// <summary>
/// The scheduling commands' database work (Infrastructure). Scoped to the session's client by the query filter;
/// visibility follows decision 8 (a submitted request the viewer created, or any when they can approve).
/// </summary>
public interface IRequestSchedulingStore
{
    /// <summary>
    /// Starts the transaction and locks the request row (<c>FOR UPDATE</c>) until it ends; null when the request
    /// isn't visible or is a draft. Disposing the session without committing rolls back.
    /// </summary>
    Task<IRequestSchedulingSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);
}

/// <summary>One scheduling transaction.</summary>
public interface IRequestSchedulingSession : IAsyncDisposable
{
    SchedulingState State { get; }

    /// <summary>What this key already did on the request; null when it isn't used on it.</summary>
    Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>A clinic of the client, whatever its status; null when it doesn't exist in the client.</summary>
    Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken);

    /// <summary>Serialises bookings of one slot until the transaction ends (the same lock as submission).</summary>
    Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken);

    /// <summary>Requests holding the slot (<see cref="MedicalRequest.HoldsSlot"/>), not counting this one.</summary>
    Task<int> CountBookingsAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken);

    /// <summary>Whether the document is one of this request's own clinic-scheduling uploads, not deleted.</summary>
    Task<bool> IsStageDocumentAsync(int documentId, CancellationToken cancellationToken);

    /// <summary>The package's inclusions with their kinds, in order.</summary>
    Task<IReadOnlyList<ProcedureTemplate>> PackageProceduresAsync(int packageId, CancellationToken cancellationToken);

    /// <summary>Whether the code is one of the client's active reschedule reasons.</summary>
    Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.ConfirmSchedule"/>, adds the outbox message, saves (with the change history)
    /// and commits. Returns the request's new version.
    /// </summary>
    Task<uint> ConfirmAsync(ScheduleConfirmation confirmation, OutboxEvent outbox, CancellationToken cancellationToken);

    /// <summary>Applies <see cref="MedicalRequest.Reschedule"/>, as <see cref="ConfirmAsync"/>.</summary>
    Task<uint> RescheduleAsync(ScheduleChangeDetails change, int maxReschedules, OutboxEvent outbox, CancellationToken cancellationToken);
}

/// <summary>Confirm Schedule and Reschedule. Implemented by <see cref="RequestSchedulingService"/>.</summary>
public interface IRequestScheduling
{
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> header as sent (null when missing).</param>
    Task<ScheduleResult> ConfirmAsync(int requestId, ConfirmScheduleInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ScheduleResult> RescheduleAsync(int requestId, RescheduleInput input, string? idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>
/// Confirms or moves a request's clinic appointment in one transaction (S3, S5): row lock; the key (a replay answers
/// the same again), the status, the version and the command's own rules; the slot under the slot lock; then the
/// change with its history, the outbox message and the change history. Anything refused saves nothing.
/// </summary>
public sealed class RequestSchedulingService(
    IRequestSchedulingStore store,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    SchedulingSettings settings,
    TimeProvider clock) : IRequestScheduling
{
    public const string IdempotencyKeyRequired = "Send an Idempotency-Key header (a UUID) with the request.";
    public const string ReferenceRequired = "Enter the clinic's reference number.";
    public const string ReferenceFormat = "Use 1–50 letters, digits and - / _ . only.";
    public const string DocumentUnavailable = "Choose a document uploaded to this request.";
    public const string ReasonRequired = "Choose a reason.";
    public const string ReasonUnavailable = "This reason is not available.";
    public const string NoteTooLong = "Use at most 500 characters.";
    public const string NoClinic = "This request has no clinic, so its schedule can't be confirmed.";
    public const string SameSlot = "Choose a different date, time or clinic.";
    public const string NewClinicNeedsReference = "Enter the new clinic's reference number.";

    public async Task<ScheduleResult> ConfirmAsync(
        int requestId, ConfirmScheduleInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Start(idempotencyKey) is { } refused)
        {
            return refused;
        }

        var key = Guid.ParseExact(idempotencyKey!.Trim(), "D");
        var userId = currentUser.UserId!.Value;

        var errors = new FieldErrors();
        if (input.Version is null)
        {
            errors.Add(SchedulingFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var reference = CheckReference(input.ReferenceNumber, required: true, errors);
        var slot = ParseSlot(input.AppointmentDate, input.AppointmentStartTime, required: false, errors);
        if (input.DocumentId is <= 0)
        {
            errors.Add(SchedulingFields.DocumentId, DocumentUnavailable);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ScheduleResult(ScheduleOutcome.NotFound);
        }

        var state = session.State;
        if (await Replay(session, key, KeyUse.ConfirmSchedule, cancellationToken) is { } replay)
        {
            return replay;
        }

        if (ClosedRequests.IsClosed(state.Stage))
        {
            return new ScheduleResult(ScheduleOutcome.WrongStatus, Code: ClosedRequests.Code, Status: state.Stage);
        }

        if (state.Stage != MedicalRequestStage.Approved)
        {
            return new ScheduleResult(ScheduleOutcome.WrongStatus, Code: SchedulingCodes.NotApproved, Status: state.Stage);
        }

        if (state.Version != input.Version)
        {
            return new ScheduleResult(ScheduleOutcome.StaleVersion, Code: SchedulingCodes.StaleVersion);
        }

        if (input.DocumentId is { } documentId && !await session.IsStageDocumentAsync(documentId, cancellationToken))
        {
            return new ScheduleResult(ScheduleOutcome.DocumentNotOnRequest, Code: SchedulingCodes.DocumentNotOnRequest);
        }

        if (state.ClinicId is not { } clinicId)
        {
            errors.Add(SchedulingFields.ClinicId, NoClinic);
            return Invalid(errors);
        }

        // The requested slot unless another time was chosen; only the time can change here (another clinic is a reschedule).
        var held = state is { AppointmentDate: { } heldDate, AppointmentStartTime: { } heldTime } ? (heldDate, heldTime) : ((DateOnly, TimeOnly)?)null;
        var target = slot ?? held;
        if (target is not var (date, time))
        {
            errors.Add(SchedulingFields.AppointmentDate, ClinicScheduleValidator.ChooseDate);
            errors.Add(SchedulingFields.AppointmentStartTime, ClinicScheduleValidator.ChooseTime);
            return Invalid(errors);
        }

        var keeping = held == target;
        if (!keeping)
        {
            await session.LockSlotAsync(clinicId, date, time, cancellationToken);
        }

        var clinic = await session.GetClinicAsync(clinicId, cancellationToken);
        var bookings = keeping ? 0 : await session.CountBookingsAsync(clinicId, date, time, cancellationToken);
        var now = clock.GetUtcNow();
        var check = RequestSlotRules.Check(clinic, state, date, time, bookings, now, keepingHeldSlot: keeping, offerNeeded: false);
        if (Refuse(check, requestId, "confirm-schedule") is { } slotRefused)
        {
            return slotRefused;
        }

        var procedures = state.PackageId is { } packageId ? await session.PackageProceduresAsync(packageId, cancellationToken) : [];
        var confirmation = new ScheduleConfirmation(
            date, time, clinic!.Calendar.TimeZoneId, reference!, input.DocumentId, procedures, userId, now, key);
        var outbox = new MedicalRequestScheduledEvent(
            state.Id, state.ClientId, state.CrewMemberId, clinicId, date, time, confirmation.TimeZoneId, userId, now).ToOutbox();
        var version = await session.ConfirmAsync(confirmation, outbox, cancellationToken);
        return new ScheduleResult(ScheduleOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.Scheduled, version));
    }

    public async Task<ScheduleResult> RescheduleAsync(
        int requestId, RescheduleInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Start(idempotencyKey) is { } refused)
        {
            return refused;
        }

        var key = Guid.ParseExact(idempotencyKey!.Trim(), "D");
        var userId = currentUser.UserId!.Value;

        var errors = new FieldErrors();
        if (input.Version is null)
        {
            errors.Add(SchedulingFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        if (input.ClinicId is not > 0)
        {
            errors.Add(SchedulingFields.ClinicId, input.ClinicId is null ? ClinicScheduleValidator.ChooseClinic : ClinicScheduleValidator.ClinicUnavailable);
        }

        var slot = ParseSlot(input.AppointmentDate, input.AppointmentStartTime, required: true, errors);
        var reference = CheckReference(input.ReferenceNumber, required: false, errors);
        var reason = MedicalRequestText.Normalize(input.ReasonCode);
        if (reason is null)
        {
            errors.Add(SchedulingFields.ReasonCode, ReasonRequired);
        }

        var note = MedicalRequestText.Normalize(input.Note);
        if (note?.Length > MedicalRequestScheduleChange.NoteMaxLength)
        {
            errors.Add(SchedulingFields.Note, NoteTooLong);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ScheduleResult(ScheduleOutcome.NotFound);
        }

        var state = session.State;
        if (await Replay(session, key, KeyUse.Reschedule, cancellationToken) is { } replay)
        {
            return replay;
        }

        if (ClosedRequests.IsClosed(state.Stage))
        {
            return new ScheduleResult(ScheduleOutcome.WrongStatus, Code: ClosedRequests.Code, Status: state.Stage);
        }

        if (state is not { Stage: MedicalRequestStage.Scheduled, ScheduleConfirmed: true, ClinicId: { } fromClinic, AppointmentDate: { } fromDate, AppointmentStartTime: { } fromTime, TimeZoneId: not null })
        {
            return new ScheduleResult(ScheduleOutcome.WrongStatus, Code: SchedulingCodes.NotScheduled, Status: state.Stage);
        }

        if (state.Version != input.Version)
        {
            return new ScheduleResult(ScheduleOutcome.StaleVersion, Code: SchedulingCodes.StaleVersion);
        }

        if (state.RescheduleCount >= settings.MaxReschedules)
        {
            return new ScheduleResult(
                ScheduleOutcome.RescheduleLimit, Code: SchedulingCodes.RescheduleLimit,
                Refusal: $"request {requestId}: reschedule refused, {SchedulingCodes.RescheduleLimit}");
        }

        // A missed appointment can be moved until the crew member checks in (M10); after check-in the request is no
        // longer Scheduled.
        var now = clock.GetUtcNow();

        if (!await session.IsActiveReasonAsync(reason!, cancellationToken))
        {
            errors.Add(SchedulingFields.ReasonCode, ReasonUnavailable);
        }

        var clinicId = input.ClinicId!.Value;
        var (date, time) = slot!.Value;
        if (clinicId != fromClinic && reference is null)
        {
            errors.Add(SchedulingFields.ReferenceNumber, NewClinicNeedsReference);
        }

        if (clinicId == fromClinic && date == fromDate && time == fromTime)
        {
            errors.Add(SchedulingFields.AppointmentStartTime, SameSlot);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await session.LockSlotAsync(clinicId, date, time, cancellationToken);
        var clinic = await session.GetClinicAsync(clinicId, cancellationToken);
        var bookings = await session.CountBookingsAsync(clinicId, date, time, cancellationToken);
        var check = RequestSlotRules.Check(clinic, state, date, time, bookings, now, keepingHeldSlot: false, offerNeeded: clinicId != fromClinic);
        if (Refuse(check, requestId, "reschedule") is { } slotRefused)
        {
            return slotRefused;
        }

        var zone = clinic!.Calendar.TimeZoneId;
        var change = new ScheduleChangeDetails(clinicId, date, time, zone, reason!, note, reference, userId, now, key);
        var outbox = new MedicalRequestRescheduledEvent(
            state.Id, state.ClientId, state.CrewMemberId, fromClinic, fromDate, fromTime, clinicId, date, time, zone, reason!, userId, now).ToOutbox();
        var version = await session.RescheduleAsync(change, settings.MaxReschedules, outbox, cancellationToken);
        return new ScheduleResult(ScheduleOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.Scheduled, version));
    }

    /// <summary>The checks before any field: the key, a signed-in user, the permission. Null when they pass.</summary>
    private ScheduleResult? Start(string? idempotencyKey)
    {
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            var keyErrors = new FieldErrors();
            keyErrors.Add(SchedulingFields.IdempotencyKey, IdempotencyKeyRequired);
            return new ScheduleResult(ScheduleOutcome.Invalid, Errors: keyErrors.ToDictionary(), Code: SchedulingCodes.IdempotencyKey);
        }

        if (currentUser.UserId is null)
        {
            return new ScheduleResult(ScheduleOutcome.NotFound);
        }

        return permissions.Has(Permissions.MedicalRequestsSchedule) ? null : new ScheduleResult(ScheduleOutcome.Forbidden);
    }

    /// <summary>A key already used on the request: the same answer for the same command, a conflict otherwise.</summary>
    private static async Task<ScheduleResult?> Replay(IRequestSchedulingSession session, Guid key, KeyUse command, CancellationToken cancellationToken)
    {
        if (await session.KeyUseAsync(key, cancellationToken) is not { } used)
        {
            return null;
        }

        // The status this key set; the request may have moved on since, but the answer is the original.
        return used == command
            ? new ScheduleResult(ScheduleOutcome.Replayed, new DecisionResult(session.State.Id, MedicalRequestStage.Scheduled, session.State.Version))
            : new ScheduleResult(ScheduleOutcome.KeyReused, Code: SchedulingCodes.IdempotencyKeyReused);
    }

    private static string? CheckReference(string? text, bool required, FieldErrors errors)
    {
        var reference = MedicalRequestText.Normalize(text);
        if (reference is null)
        {
            if (required)
            {
                errors.Add(SchedulingFields.ReferenceNumber, ReferenceRequired);
            }
        }
        else if (!ScheduleReferenceNumber.IsValid(reference))
        {
            errors.Add(SchedulingFields.ReferenceNumber, ReferenceFormat);
        }

        return reference;
    }

    /// <summary>A date and a time together, or (when not required) neither.</summary>
    private static (DateOnly Date, TimeOnly Time)? ParseSlot(DateOnly? date, string? timeText, bool required, FieldErrors errors)
    {
        var hasTime = !string.IsNullOrWhiteSpace(timeText);
        TimeOnly? time = null;
        if (hasTime)
        {
            time = ClinicScheduleFormats.ParseTime(timeText);
            if (time is null)
            {
                errors.Add(SchedulingFields.AppointmentStartTime, ClinicScheduleValidator.EnterValidTime);
            }
        }

        if (date is null && (hasTime || required))
        {
            errors.Add(SchedulingFields.AppointmentDate, ClinicScheduleValidator.ChooseDate);
        }

        if (!hasTime && (date is not null || required))
        {
            errors.Add(SchedulingFields.AppointmentStartTime, ClinicScheduleValidator.ChooseTime);
        }

        return date is { } d && time is { } t ? (d, t) : null;
    }

    private static ScheduleResult Invalid(FieldErrors errors) => new(ScheduleOutcome.Invalid, Errors: errors.ToDictionary());

    /// <summary>
    /// A slot that can't be booked: full or closed is a conflict (409 <c>slot-taken</c>), a slot already past is
    /// <c>appointment-started</c>, anything else is a field error. Null when the slot can be booked.
    /// </summary>
    private static ScheduleResult? Refuse(SlotCheck check, int requestId, string command)
    {
        var errors = new FieldErrors();
        switch (check)
        {
            case SlotCheck.Ok:
                return null;
            case SlotCheck.Full or SlotCheck.Closed:
                errors.Add(SchedulingFields.AppointmentStartTime, ClinicScheduleValidator.SlotTaken);
                return new ScheduleResult(
                    ScheduleOutcome.SlotTaken, Errors: errors.ToDictionary(), Code: SchedulingCodes.SlotTaken,
                    Refusal: $"request {requestId}: {command} refused, {SchedulingCodes.SlotTaken}");
            case SlotCheck.HeldSlotPast:
                return new ScheduleResult(
                    ScheduleOutcome.AppointmentStarted, Code: SchedulingCodes.AppointmentStarted,
                    Refusal: $"request {requestId}: {command} refused, {SchedulingCodes.AppointmentStarted}");
            case SlotCheck.ClinicUnavailable:
                errors.Add(SchedulingFields.ClinicId, ClinicScheduleValidator.ClinicUnavailable);
                break;
            case SlotCheck.ClinicMissingServices:
                errors.Add(SchedulingFields.ClinicId, ClinicScheduleValidator.ClinicMissingServices);
                break;
            case SlotCheck.DateInPast:
                errors.Add(SchedulingFields.AppointmentDate, ClinicScheduleValidator.DateInPast);
                break;
            case SlotCheck.DateAfterJoining:
                errors.Add(SchedulingFields.AppointmentDate, ClinicScheduleValidator.DateAfterJoining);
                break;
            case SlotCheck.NotASlot:
                errors.Add(SchedulingFields.AppointmentStartTime, ClinicScheduleValidator.NotASlot);
                break;
            case SlotCheck.TimePast:
                errors.Add(SchedulingFields.AppointmentStartTime, ClinicScheduleValidator.SlotTaken);
                break;
        }

        return Invalid(errors);
    }
}

public enum SlotCheck
{
    Ok,

    /// <summary>The clinic doesn't exist, or (for a new clinic) isn't active and accredited.</summary>
    ClinicUnavailable,

    ClinicMissingServices,
    DateInPast,
    DateAfterJoining,

    /// <summary>No opening hours that day, or a closure.</summary>
    Closed,

    NotASlot,

    /// <summary>Today, and the start time has passed.</summary>
    TimePast,

    /// <summary>The slot already held (confirming it unchanged) has passed.</summary>
    HeldSlotPast,

    Full,
}

/// <summary>
/// The Step 3 hard rules for a submitted request's new or confirmed slot (S3, S5). The Step 3 warnings don't block.
/// </summary>
public static class RequestSlotRules
{
    /// <param name="keepingHeldSlot">
    /// Confirming the slot the request already holds: no capacity check (it is one of the bookings), only that the
    /// clinic is still open then and the time hasn't passed.
    /// </param>
    /// <param name="offerNeeded">A new clinic must be active, accredited and offer the request's services.</param>
    public static SlotCheck Check(
        ClinicFacts? clinic,
        SchedulingState request,
        DateOnly date,
        TimeOnly time,
        int bookingsAtSlot,
        DateTimeOffset now,
        bool keepingHeldSlot,
        bool offerNeeded)
    {
        if (clinic is null)
        {
            return SlotCheck.ClinicUnavailable;
        }

        if (offerNeeded && !clinic.IsOffered)
        {
            return SlotCheck.ClinicUnavailable;
        }

        if (offerNeeded && !Clinic.OffersAll(clinic.ServiceTypeIds, request.ServiceTypeIds))
        {
            return SlotCheck.ClinicMissingServices;
        }

        var calendar = clinic.Calendar;
        var clinicNow = LocalNow.In(calendar.TimeZoneId, now);
        if (keepingHeldSlot)
        {
            if (date < clinicNow.Today || (date == clinicNow.Today && time <= clinicNow.Time))
            {
                return SlotCheck.HeldSlotPast;
            }

            return calendar.SlotsOn(date).Contains(time) ? SlotCheck.Ok : SlotCheck.Closed;
        }

        if (date < clinicNow.Today)
        {
            return SlotCheck.DateInPast;
        }

        if (date > request.JoiningDate)
        {
            return SlotCheck.DateAfterJoining;
        }

        var slots = calendar.SlotsOn(date);
        if (slots.Count == 0)
        {
            return SlotCheck.Closed;
        }

        if (!slots.Contains(time))
        {
            return SlotCheck.NotASlot;
        }

        var bookings = new SlotBookings(new Dictionary<(int, DateOnly, TimeOnly), int> { [(clinic.Id, date, time)] = bookingsAtSlot });
        return ClinicAvailabilityCalculator.StatusOf(clinic.Id, calendar, date, time, bookings, clinicNow) switch
        {
            SlotStatus.Past => SlotCheck.TimePast,
            SlotStatus.Full => SlotCheck.Full,
            _ => SlotCheck.Ok,
        };
    }
}

/// <summary>An appointment's date and time on its clinic's clock, against an instant.</summary>
public static class AppointmentTimes
{
    /// <summary>Whether the appointment's start time has been reached on the clinic's clock.</summary>
    public static bool HasStarted(DateOnly date, TimeOnly startTime, string timeZoneId, DateTimeOffset now)
    {
        var clinicNow = LocalNow.In(timeZoneId, now);
        return date < clinicNow.Today || (date == clinicNow.Today && startTime <= clinicNow.Time);
    }
}
