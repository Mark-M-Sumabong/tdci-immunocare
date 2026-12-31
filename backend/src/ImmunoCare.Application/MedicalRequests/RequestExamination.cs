using System.Globalization;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Medical Examination stage (medical-request-detail.md, section 11): POST /api/medical-requests/{id}/check-in and
// /progress. Staff record what the clinic reports; no result values are recorded here (Results & Clearance).
// TODO(clinic-integration): a clinic integration calls the same commands.

/// <summary>POST .../{id}/check-in as the browser sends it. The idempotency key is a header.</summary>
/// <param name="CheckedInAt">When the crew member arrived; left out means now.</param>
public sealed record CheckInInput(uint? Version, DateTimeOffset? CheckedInAt);

/// <summary>POST .../{id}/progress as the browser sends it.</summary>
public sealed record ProgressInput(uint? Version, IReadOnlyList<ProcedureProgressInput>? Procedures);

/// <param name="Status">A <see cref="ProcedureStatus"/> name: Scheduled, InProgress, Completed, Waived or NotRequired.</param>
/// <param name="CompletedAt">Only for Completed; left out means now.</param>
/// <param name="ReasonCode">Only for Waived: a <see cref="WaiveReason"/> code of the client.</param>
public sealed record ProcedureProgressInput(int? Id, string? Status, DateTimeOffset? CompletedAt, string? ReasonCode);

/// <summary>The examination commands' field keys. A procedure's fields are <c>procedures[i].status</c> and so on.</summary>
public static class ExaminationFields
{
    public const string Version = "version";
    public const string CheckedInAt = "checkedInAt";
    public const string Procedures = "procedures";
    public const string IdempotencyKey = "idempotencyKey";

    public static string Procedure(int index, string field) => string.Create(CultureInfo.InvariantCulture, $"procedures[{index}].{field}");
}

/// <summary>The <c>code</c> of a refused examination command's problem (section 11.3).</summary>
public static class ExaminationCodes
{
    /// <summary>Check-in: the request isn't a confirmed schedule.</summary>
    public const string NotScheduled = SchedulingCodes.NotScheduled;

    /// <summary>Check-in: the appointment day hasn't come yet on the clinic's clock.</summary>
    public const string BeforeAppointment = "before-appointment";

    /// <summary>Update Progress: the request isn't checked in.</summary>
    public const string NotInExamination = "not-in-examination";

    /// <summary>A procedure sent isn't one of the request's (the page is out of date).</summary>
    public const string ProcedureNotOnRequest = "procedure-not-on-request";
}

public enum ExaminationOutcome
{
    Done,

    /// <summary>The same key already made the same command on this request: the same answer again.</summary>
    Replayed,

    /// <summary>Field errors, or a missing or malformed key (<see cref="ExaminationResult.Code"/>).</summary>
    Invalid,

    NotFound,

    /// <summary>The viewer can't track the examination (the API's filter normally answers first).</summary>
    Forbidden,

    /// <summary>Not a confirmed schedule (check-in) or not checked in (progress): 409, with the current status.</summary>
    WrongStatus,

    /// <summary>The appointment day hasn't come yet.</summary>
    BeforeAppointment,

    StaleVersion,

    /// <summary>The key already made another change on this request.</summary>
    KeyReused,

    ProcedureNotOnRequest,
}

/// <param name="Status">For <see cref="ExaminationOutcome.WrongStatus"/>: the request's current status.</param>
/// <param name="Refusal">For a refusal worth auditing (check-in before the appointment day): ids and codes only.</param>
public sealed record ExaminationResult(
    ExaminationOutcome Outcome,
    DecisionResult? Result = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null,
    string? Refusal = null);

/// <summary>One of the request's procedures as the commands need it.</summary>
public sealed record ProcedureState(
    int Id,
    ProcedureKind Kind,
    bool IsConditional,
    ProcedureStatus Status,
    DateTimeOffset? CompletedAt,
    string? WaiveReasonCode);

/// <summary>What the store reads about a request under the command's row lock.</summary>
/// <param name="ScheduleConfirmed">A Scheduled request confirmed with Confirm Schedule (S10).</param>
/// <param name="CheckedInAt">The recorded check-in; null before it (and for older InProgress requests, M11).</param>
public sealed record ExaminationState(
    int Id,
    MedicalRequestStage Stage,
    uint Version,
    int ClientId,
    int CrewMemberId,
    int? ClinicId,
    DateOnly? AppointmentDate,
    string? TimeZoneId,
    bool ScheduleConfirmed,
    DateTimeOffset? CheckedInAt,
    IReadOnlyList<ProcedureState> Procedures);

/// <summary>The outbox message a check-in writes (M12): ids and times only.</summary>
public sealed record MedicalRequestCheckedInEvent(
    int RequestId,
    int ClientId,
    int CrewMemberId,
    int ClinicId,
    DateTimeOffset CheckedInAt,
    int CheckedInBy)
{
    public const string Type = "MedicalRequestCheckedIn";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}

/// <summary>The outbox message an Update Progress writes (M12): ids, kinds, statuses and codes; never a test's name.</summary>
public sealed record MedicalRequestProgressUpdatedEvent(
    int RequestId,
    int ClientId,
    int CrewMemberId,
    IReadOnlyList<ProcedureProgressEvent> Procedures,
    int ChangedBy,
    DateTimeOffset ChangedAt)
{
    public const string Type = "MedicalRequestProgressUpdated";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}

public sealed record ProcedureProgressEvent(int ProcedureId, string Kind, string Status, string? ReasonCode);

/// <summary>
/// The examination commands' database work (Infrastructure). Scoped to the session's client by the query filter;
/// visibility follows decision 8.
/// </summary>
public interface IRequestExaminationStore
{
    /// <summary>
    /// Starts the transaction and locks the request row (<c>FOR UPDATE</c>) until it ends; null when the request
    /// isn't visible or is a draft. Disposing the session without committing rolls back.
    /// </summary>
    Task<IRequestExaminationSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>The client's active waive reasons in display order; null when the request isn't visible or is a draft.</summary>
    Task<IReadOnlyList<WaiveReasonView>?> WaiveReasonsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);
}

/// <summary>A reason the Update Progress dialog offers for Waived (M4): its code and its name in the client.</summary>
public sealed record WaiveReasonView(string Code, string Name);

/// <summary>One examination transaction.</summary>
public interface IRequestExaminationSession : IAsyncDisposable
{
    ExaminationState State { get; }

    /// <summary>What this key already did on the request; null when it isn't used on it.</summary>
    Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Whether the code is one of the client's active waive reasons.</summary>
    Task<bool> IsActiveWaiveReasonAsync(string reasonCode, CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.CheckIn"/>, adds the outbox message, saves (with the change history) and
    /// commits. Returns the request's new version.
    /// </summary>
    Task<uint> CheckInAsync(CheckInDetails checkIn, OutboxEvent outbox, CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.UpdateProgress"/>, adds the outbox message, saves and commits. Returns the
    /// request's new version (its row is touched, so the version moves on even though only procedures changed).
    /// </summary>
    Task<uint> UpdateProgressAsync(ProgressUpdate update, OutboxEvent outbox, CancellationToken cancellationToken);
}

/// <summary>Check In and Update Progress. Implemented by <see cref="RequestExaminationService"/>.</summary>
public interface IRequestExamination
{
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> header as sent (null when missing).</param>
    Task<ExaminationResult> CheckInAsync(int requestId, CheckInInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ExaminationResult> UpdateProgressAsync(int requestId, ProgressInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>
    /// The Update Progress dialog's waive reasons; null when the viewer can't open the request or can't track the
    /// examination (404). Offered whatever the request's status, like the upload dialog's types.
    /// </summary>
    Task<IReadOnlyList<WaiveReasonView>?> WaiveReasonsAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>
/// Records the check-in and the procedures' progress in one transaction each (M3, M4): row lock; the key (a replay
/// answers the same again), the status, the version and the command's own rules; then the change with its history,
/// the outbox message and the change history. Anything refused saves nothing.
/// </summary>
public sealed class RequestExaminationService(
    IRequestExaminationStore store,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRequestExamination
{
    public const string CheckInInFuture = "The check-in time can't be in the future.";
    public const string CheckInBeforeAppointmentDay = "The check-in can't be before the appointment day.";
    public const string ChooseProcedures = "Send at least one procedure.";
    public const string ProcedureUnknown = "Choose one of this request's procedures.";
    public const string ProcedureTwice = "This procedure is listed more than once.";
    public const string StatusUnknown = "Choose Scheduled, In Progress, Completed, Waived or Not Required.";
    public const string EvaluationNotHere = "The Fit-to-Work evaluation is recorded with the results.";
    public const string NotRequiredOnlyConditional = "Only a procedure done \"if required\" can be not required.";
    public const string WaivedNotConditional = "A procedure done \"if required\" is not required rather than waived.";
    public const string ReasonRequired = "Choose why the procedure was waived.";
    public const string ReasonUnavailable = "This reason is not available.";
    public const string CompletedInFuture = "The completed time can't be in the future.";
    public const string CompletedBeforeCheckIn = "The completed time can't be before the check-in.";

    public async Task<ExaminationResult> CheckInAsync(int requestId, CheckInInput input, string? idempotencyKey, CancellationToken cancellationToken)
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
            errors.Add(ExaminationFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var now = clock.GetUtcNow();
        if (input.CheckedInAt > now)
        {
            errors.Add(ExaminationFields.CheckedInAt, CheckInInFuture);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ExaminationResult(ExaminationOutcome.NotFound);
        }

        var state = session.State;
        if (await Replay(session, key, KeyUse.CheckIn, MedicalRequestStage.InProgress, cancellationToken) is { } replay)
        {
            return replay;
        }

        if (ClosedRequests.IsClosed(state.Stage))
        {
            return new ExaminationResult(ExaminationOutcome.WrongStatus, Code: ClosedRequests.Code, Status: state.Stage);
        }

        if (state is not { Stage: MedicalRequestStage.Scheduled, ScheduleConfirmed: true, ClinicId: { } clinicId, AppointmentDate: { } date, TimeZoneId: { } zone })
        {
            return new ExaminationResult(ExaminationOutcome.WrongStatus, Code: ExaminationCodes.NotScheduled, Status: state.Stage);
        }

        if (state.Version != input.Version)
        {
            return new ExaminationResult(ExaminationOutcome.StaleVersion, Code: SchedulingCodes.StaleVersion);
        }

        if (LocalNow.In(zone, now).Today < date)
        {
            return new ExaminationResult(
                ExaminationOutcome.BeforeAppointment, Code: ExaminationCodes.BeforeAppointment,
                Refusal: $"request {requestId}: check-in refused, {ExaminationCodes.BeforeAppointment}");
        }

        var checkedInAt = input.CheckedInAt ?? now;
        if (LocalNow.In(zone, checkedInAt).Today < date)
        {
            errors.Add(ExaminationFields.CheckedInAt, CheckInBeforeAppointmentDay);
            return Invalid(errors);
        }

        var checkIn = new CheckInDetails(checkedInAt, userId, now, key);
        var outbox = new MedicalRequestCheckedInEvent(state.Id, state.ClientId, state.CrewMemberId, clinicId, checkedInAt, userId).ToOutbox();
        var version = await session.CheckInAsync(checkIn, outbox, cancellationToken);
        return new ExaminationResult(ExaminationOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.InProgress, version));
    }

    public async Task<ExaminationResult> UpdateProgressAsync(int requestId, ProgressInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (Start(idempotencyKey) is { } refused)
        {
            return refused;
        }

        var key = Guid.ParseExact(idempotencyKey!.Trim(), "D");
        var userId = currentUser.UserId!.Value;
        var now = clock.GetUtcNow();
        var errors = new FieldErrors();
        if (input.Version is null)
        {
            errors.Add(ExaminationFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var items = Parse(input.Procedures, now, errors);
        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ExaminationResult(ExaminationOutcome.NotFound);
        }

        var state = session.State;
        if (await Replay(session, key, KeyUse.UpdateProgress, MedicalRequestStage.InProgress, cancellationToken) is { } replay)
        {
            return replay;
        }

        if (ClosedRequests.IsClosed(state.Stage))
        {
            return new ExaminationResult(ExaminationOutcome.WrongStatus, Code: ClosedRequests.Code, Status: state.Stage);
        }

        if (state is not { Stage: MedicalRequestStage.InProgress, CheckedInAt: { } checkedInAt })
        {
            return new ExaminationResult(ExaminationOutcome.WrongStatus, Code: ExaminationCodes.NotInExamination, Status: state.Stage);
        }

        if (state.Version != input.Version)
        {
            return new ExaminationResult(ExaminationOutcome.StaleVersion, Code: SchedulingCodes.StaleVersion);
        }

        var procedures = state.Procedures.ToDictionary(p => p.Id);
        if (items.Any(item => !procedures.ContainsKey(item.Progress.ProcedureId)))
        {
            return new ExaminationResult(ExaminationOutcome.ProcedureNotOnRequest, Code: ExaminationCodes.ProcedureNotOnRequest);
        }

        items = [.. items.Select(i => (i.Index, i.Progress with { CompletedAt = i.Progress.CompletedAt is { } at ? CheckInMinute.Adjust(at, checkedInAt) : null }))];

        var reasons = new Dictionary<string, bool>(StringComparer.Ordinal);
        var changed = new List<ProcedureProgressEvent>();
        foreach (var (index, progress) in items)
        {
            var procedure = procedures[progress.ProcedureId];
            if (await CheckAsync(session, procedure, progress, index, checkedInAt, reasons, errors, cancellationToken)
                && (procedure.Status != progress.Status || procedure.CompletedAt != progress.CompletedAt || procedure.WaiveReasonCode != progress.ReasonCode))
            {
                changed.Add(new ProcedureProgressEvent(procedure.Id, procedure.Kind.ToString(), progress.Status.ToString(), progress.ReasonCode));
            }
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        // Nothing changed: nothing to save, so the key isn't used up and the version stays.
        if (changed.Count == 0)
        {
            return new ExaminationResult(ExaminationOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.InProgress, state.Version));
        }

        var update = new ProgressUpdate(items.Select(i => i.Progress).ToList(), userId, now, key);
        var outbox = new MedicalRequestProgressUpdatedEvent(state.Id, state.ClientId, state.CrewMemberId, changed, userId, now).ToOutbox();
        var version = await session.UpdateProgressAsync(update, outbox, cancellationToken);
        return new ExaminationResult(ExaminationOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.InProgress, version));
    }

    /// <summary>The fields that need no data: present, known statuses, a reason for Waived, no time in the future.</summary>
    private static List<(int Index, ProcedureProgress Progress)> Parse(IReadOnlyList<ProcedureProgressInput>? input, DateTimeOffset now, FieldErrors errors)
    {
        var items = new List<(int, ProcedureProgress)>();
        if (input is not { Count: > 0 })
        {
            errors.Add(ExaminationFields.Procedures, ChooseProcedures);
            return items;
        }

        var seen = new HashSet<int>();
        for (var index = 0; index < input.Count; index++)
        {
            var item = input[index];
            if (item.Id is not > 0 || !seen.Add(item.Id.Value))
            {
                errors.Add(ExaminationFields.Procedure(index, "id"), item.Id is > 0 ? ProcedureTwice : ProcedureUnknown);
                continue;
            }

            // Exact names only, as the other enums the API takes ("InProgress"); numbers are refused.
            var statusText = item.Status?.Trim();
            if (statusText is null || !Enum.TryParse<ProcedureStatus>(statusText, ignoreCase: false, out var status)
                || !Enum.IsDefined(status) || char.IsDigit(statusText[0]) || !ProcedureStatuses.Settable.Contains(status))
            {
                errors.Add(ExaminationFields.Procedure(index, "status"), StatusUnknown);
                continue;
            }

            var reason = status == ProcedureStatus.Waived ? MedicalRequestText.Normalize(item.ReasonCode) : null;
            if (status == ProcedureStatus.Waived && reason is null)
            {
                errors.Add(ExaminationFields.Procedure(index, "reasonCode"), ReasonRequired);
            }

            var completedAt = status == ProcedureStatus.Completed ? item.CompletedAt ?? now : (DateTimeOffset?)null;
            if (completedAt > now)
            {
                errors.Add(ExaminationFields.Procedure(index, "completedAt"), CompletedInFuture);
            }

            items.Add((index, new ProcedureProgress(item.Id.Value, status, completedAt, reason)));
        }

        return items;
    }

    /// <summary>The rules that need the procedure (M4). False when one failed (its error added).</summary>
    private static async Task<bool> CheckAsync(
        IRequestExaminationSession session,
        ProcedureState procedure,
        ProcedureProgress progress,
        int index,
        DateTimeOffset checkedInAt,
        Dictionary<string, bool> reasons,
        FieldErrors errors,
        CancellationToken cancellationToken)
    {
        var statusField = ExaminationFields.Procedure(index, "status");
        if (procedure.Kind == ProcedureKind.Evaluation)
        {
            errors.Add(statusField, EvaluationNotHere);
            return false;
        }

        if (progress.Status == ProcedureStatus.NotRequired && !procedure.IsConditional)
        {
            errors.Add(statusField, NotRequiredOnlyConditional);
            return false;
        }

        if (progress.Status == ProcedureStatus.Waived && procedure.IsConditional)
        {
            errors.Add(statusField, WaivedNotConditional);
            return false;
        }

        if (progress.CompletedAt < checkedInAt)
        {
            errors.Add(ExaminationFields.Procedure(index, "completedAt"), CompletedBeforeCheckIn);
            return false;
        }

        if (progress.ReasonCode is { } reason)
        {
            if (!reasons.TryGetValue(reason, out var active))
            {
                reasons[reason] = active = await session.IsActiveWaiveReasonAsync(reason, cancellationToken);
            }

            if (!active)
            {
                errors.Add(ExaminationFields.Procedure(index, "reasonCode"), ReasonUnavailable);
                return false;
            }
        }

        return true;
    }

    /// <summary>The checks before any field: the key, a signed-in user, the permission. Null when they pass.</summary>
    public async Task<IReadOnlyList<WaiveReasonView>?> WaiveReasonsAsync(int requestId, CancellationToken cancellationToken) =>
        currentUser.UserId is { } userId && permissions.Has(Permissions.MedicalRequestsTrackExamination)
            ? await store.WaiveReasonsAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken)
            : null;

    private ExaminationResult? Start(string? idempotencyKey)
    {
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            var keyErrors = new FieldErrors();
            keyErrors.Add(ExaminationFields.IdempotencyKey, RequestSchedulingService.IdempotencyKeyRequired);
            return new ExaminationResult(ExaminationOutcome.Invalid, Errors: keyErrors.ToDictionary(), Code: SchedulingCodes.IdempotencyKey);
        }

        if (currentUser.UserId is null)
        {
            return new ExaminationResult(ExaminationOutcome.NotFound);
        }

        return permissions.Has(Permissions.MedicalRequestsTrackExamination) ? null : new ExaminationResult(ExaminationOutcome.Forbidden);
    }

    /// <summary>A key already used on the request: the same answer for the same command, a conflict otherwise.</summary>
    private static async Task<ExaminationResult?> Replay(
        IRequestExaminationSession session, Guid key, KeyUse command, MedicalRequestStage status, CancellationToken cancellationToken)
    {
        if (await session.KeyUseAsync(key, cancellationToken) is not { } used)
        {
            return null;
        }

        return used == command
            ? new ExaminationResult(ExaminationOutcome.Replayed, new DecisionResult(session.State.Id, status, session.State.Version))
            : new ExaminationResult(ExaminationOutcome.KeyReused, Code: SchedulingCodes.IdempotencyKeyReused);
    }

    private static ExaminationResult Invalid(FieldErrors errors) => new(ExaminationOutcome.Invalid, Errors: errors.ToDictionary());
}
