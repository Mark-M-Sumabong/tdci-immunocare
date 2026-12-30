using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>POST .../drafts/{id}/submit as the browser sends it (section 14.12). The idempotency key is a header.</summary>
/// <param name="Version">The request's concurrency token, as for Steps 1–4.</param>
/// <param name="Attested">"I confirm the details are correct and the crew member has been informed."</param>
/// <param name="DuplicateReason">
/// Why another request is needed while one is still open for the same crew member and purpose (section 14.24). Asked for
/// by the 409 <c>duplicate-request</c>; ignored when nothing else is open.
/// </param>
public sealed record SubmitInput(uint? Version, bool? Attested, string? DuplicateReason = null);

/// <summary>The submission's field keys (section 14.12).</summary>
public static class SubmissionFields
{
    public const string Version = "version";
    public const string Attested = "attested";
    public const string IdempotencyKey = "idempotencyKey";
    public const string Readiness = "readiness";
    public const string DuplicateReason = "duplicateReason";
    public const string AppointmentStartTime = ClinicScheduleFields.AppointmentStartTime;
}

/// <summary>The <c>code</c> of a refused submission's problem (section 14.12).</summary>
public static class SubmissionCodes
{
    public const string AttestationRequired = "attestation-required";
    public const string IdempotencyKey = "idempotency-key";
    public const string NotReady = "not-ready";
    public const string SlotTaken = "slot-taken";
    public const string DuplicateRequest = "duplicate-request";
}

/// <summary>The readiness results kept with a submitted request (section 14.9): rule keys and outcomes, no messages.</summary>
public sealed record SubmissionReadinessSnapshot(int SchemaVersion, DateTimeOffset EvaluatedAt, bool Ready, IReadOnlyList<ReadinessSnapshotRule> Rules)
{
    public const int CurrentSchemaVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static SubmissionReadinessSnapshot From(ReadinessResult result, DateTimeOffset evaluatedAt) => new(
        CurrentSchemaVersion,
        evaluatedAt,
        result.Ready,
        result.Rules.Select(r => new ReadinessSnapshotRule(r.Key, r.Step, r.Passed, r.Attached, r.Required)).ToList());

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    /// <summary>Reads a stored snapshot; null when there is none or it can't be read.</summary>
    public static SubmissionReadinessSnapshot? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<SubmissionReadinessSnapshot>(json, Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <param name="Attached">Required documents only: how many required types had an included attachment.</param>
public sealed record ReadinessSnapshotRule(string Key, string Step, bool Passed, int? Attached = null, int? Required = null);

/// <summary>The 200 answer of a submission, and of its replay (section 14.12).</summary>
/// <param name="RequestNumber">The final <c>IMC-REQ-…</c> number.</param>
/// <param name="DraftNumber">The draft's <c>MR-…</c> number.</param>
public sealed record SubmissionResult(
    int Id,
    string RequestNumber,
    string DraftNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    DateTimeOffset SubmittedAt,
    uint Version,
    SubmissionReadinessSnapshot? Readiness);

public enum SubmitOutcome
{
    Submitted,

    /// <summary>The same idempotency key already submitted this request: the first answer again.</summary>
    Replayed,

    /// <summary>Field errors (and a <see cref="SubmitResult.Code"/> for attestation and key problems).</summary>
    Invalid,

    /// <summary>A readiness rule failed; nothing was saved.</summary>
    NotReady,

    /// <summary>Only the slot failed, because it filled up; nothing was saved.</summary>
    SlotTaken,

    /// <summary>Other requests are open for the same crew member and purpose, and no reason was given; nothing was saved.</summary>
    Duplicate,

    NotFound,
    StaleVersion,
    NotADraft,
}

/// <param name="Code">The problem's <c>code</c> (<see cref="SubmissionCodes"/>), when it has one.</param>
/// <param name="Refusal">
/// For a refused attempt worth auditing (attestation, not ready, slot taken): the access log's detail, e.g.
/// "draft 1924: not-ready (required-documents)". Ids and rule keys only.
/// </param>
/// <param name="Duplicates">For <see cref="SubmitOutcome.Duplicate"/>: what is open already.</param>
public sealed record SubmitResult(
    SubmitOutcome Outcome,
    SubmissionResult? Submitted = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    ReadinessResult? Readiness = null,
    string? Code = null,
    string? Refusal = null,
    OpenRequests? Duplicates = null);

/// <summary>What the store knows about a request, for the submission's checks.</summary>
/// <param name="DraftNumber">The request's <c>MR-…</c> number.</param>
public sealed record SubmissionState(
    int Id,
    string DraftNumber,
    MedicalRequestStage Stage,
    uint Version,
    Guid? IdempotencyKey,
    string? SubmissionNumber,
    DateTimeOffset? SubmittedAt,
    string? ReadinessSnapshot,
    int? ClinicId,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime);

/// <summary>The outbox message a submission writes (section 14.13). Ids only.</summary>
public sealed record MedicalRequestSubmittedEvent(
    int MedicalRequestId,
    int ClientId,
    int? ClinicId,
    int CrewMemberId,
    int SubmittedBy,
    DateTimeOffset SubmittedAt,
    IReadOnlyList<int> AttachmentIds)
{
    public const string Type = "MedicalRequestSubmitted";
    public const int PayloadVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);
}

/// <summary>
/// The submission's database work (Infrastructure). Everything is limited to the caller's own requests in the
/// session's client; another user's or client's request is simply not found.
/// </summary>
public interface ISubmissionStore
{
    /// <summary>The caller's own request in any status, without locking; null when not visible.</summary>
    Task<SubmissionState?> FindAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// Starts the submission transaction and locks the request row (<c>FOR UPDATE</c>) until it ends; null when the
    /// request isn't visible. Disposing the session without <see cref="ISubmissionSession.CommitAsync"/> rolls back.
    /// </summary>
    Task<ISubmissionSession?> BeginAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>One submission transaction. Readiness checks made while it is open read inside it.</summary>
public interface ISubmissionSession : IAsyncDisposable
{
    /// <summary>The request as read under the row lock.</summary>
    SubmissionState State { get; }

    /// <summary>
    /// Serialises submissions for one slot until the transaction ends (<c>pg_advisory_xact_lock</c>, section 14.5).
    /// Bookings counted after this see every submission for the slot that committed first.
    /// </summary>
    Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken);

    /// <summary>
    /// The other open requests for the crew member and purpose, as the caller may see them. Serialises submissions for
    /// the two first, so of two submitted at once the second sees the first. Call it after <see cref="LockSlotAsync"/>:
    /// one order for every submission, so they can't deadlock.
    /// </summary>
    Task<OpenRequests> OtherOpenRequestsAsync(CancellationToken cancellationToken);

    /// <summary>Takes the next <c>IMC-REQ</c> number of the client for <paramref name="year"/>, inside the transaction.</summary>
    Task<string> NextSubmissionNumberAsync(int year, CancellationToken cancellationToken);

    /// <summary>The ids of the attachments that are included and not deleted.</summary>
    Task<IReadOnlyList<int>> IncludedAttachmentIdsAsync(CancellationToken cancellationToken);

    /// <summary>The request's crew member and client, for the outbox event.</summary>
    Task<(int ClientId, int CrewMemberId)> OwnerAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.Submit"/>, adds the outbox message, saves (the change history is written in
    /// the same save) and commits. Returns the request's new version.
    /// </summary>
    Task<uint> CommitAsync(SubmissionDetails details, MedicalRequestSubmittedEvent submitted, CancellationToken cancellationToken);
}

/// <summary>The caller's own request that is past Draft: what a draft endpoint's 409 tells the browser (section 14.12).</summary>
public sealed record SubmittedRequestReference(
    int Id,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status);

/// <summary>
/// Tells the draft endpoints whether a request they can't show as a draft is the caller's own submitted request, so
/// they answer 409 <c>not-a-draft</c> (and the wizard can open its submitted page) instead of 404.
/// </summary>
public interface ISubmittedRequests
{
    /// <summary>Null for a draft, and for a request that isn't the caller's own.</summary>
    Task<SubmittedRequestReference?> FindAsync(int requestId, CancellationToken cancellationToken);
}

public sealed class SubmittedRequests(ISubmissionStore store) : ISubmittedRequests
{
    public async Task<SubmittedRequestReference?> FindAsync(int requestId, CancellationToken cancellationToken) =>
        await store.FindAsync(requestId, cancellationToken) is { } state && state.Stage != MedicalRequestStage.Draft
            ? new SubmittedRequestReference(state.Id, state.Stage)
            : null;
}

/// <summary>POST .../drafts/{id}/submit. Implemented by <see cref="SubmitMedicalRequestService"/>.</summary>
public interface ISubmitMedicalRequests
{
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> header as sent (null when missing).</param>
    Task<SubmitResult> SubmitAsync(int requestId, SubmitInput input, string? idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>
/// Submits a draft (section 14.5) in one transaction: replay check, row lock and version, slot lock, the Step 4
/// readiness rules (whose slot count is then the authoritative capacity recount), the duplicate warning, the final number, the domain
/// transition with its history, the outbox message and the change history. Anything refused saves nothing.
/// </summary>
public sealed class SubmitMedicalRequestService(
    ISubmissionStore store,
    ISubmissionReadiness readiness,
    IMedicalRequestDraftStore drafts,
    ICurrentUser currentUser,
    TimeProvider clock) : ISubmitMedicalRequests
{
    public const string IdempotencyKeyRequired = "Send an Idempotency-Key header (a UUID) with the submission.";
    public const string AttestationRequired = "Confirm the details before submitting.";
    public const string SlotTakenMessage = "This time is no longer available.";
    public const string DuplicateReasonRequired = "Another request is open for this crew member and purpose. Say why this one is needed too.";
    public const string DuplicateReasonTooLong = "Use 500 characters or fewer.";

    public async Task<SubmitResult> SubmitAsync(int requestId, SubmitInput input, string? idempotencyKey, CancellationToken cancellationToken)
    {
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            var keyErrors = new FieldErrors();
            keyErrors.Add(SubmissionFields.IdempotencyKey, IdempotencyKeyRequired);
            return new SubmitResult(SubmitOutcome.Invalid, Errors: keyErrors.ToDictionary(), Code: SubmissionCodes.IdempotencyKey);
        }

        if (currentUser.UserId is not { } userId)
        {
            return new SubmitResult(SubmitOutcome.NotFound);
        }

        // A replay is answered before anything else: its body (version, attestation) no longer matters.
        var state = await store.FindAsync(requestId, cancellationToken);
        if (state is null)
        {
            return new SubmitResult(SubmitOutcome.NotFound);
        }

        if (AlreadyDecided(state, key) is { } decided)
        {
            return decided;
        }

        if (input.Version is null)
        {
            var errors = new FieldErrors();
            errors.Add(SubmissionFields.Version, MedicalRequestDraftValidator.VersionRequired);
            return new SubmitResult(SubmitOutcome.Invalid, Errors: errors.ToDictionary());
        }

        if (input.Attested != true)
        {
            var errors = new FieldErrors();
            errors.Add(SubmissionFields.Attested, AttestationRequired);
            return new SubmitResult(
                SubmitOutcome.Invalid, Errors: errors.ToDictionary(), Code: SubmissionCodes.AttestationRequired,
                Refusal: $"draft {requestId}: {SubmissionCodes.AttestationRequired}");
        }

        var duplicateReason = MedicalRequestText.Normalize(input.DuplicateReason);
        if (duplicateReason?.Length > MedicalRequestStatusChange.NoteMaxLength)
        {
            var errors = new FieldErrors();
            errors.Add(SubmissionFields.DuplicateReason, DuplicateReasonTooLong);
            return new SubmitResult(SubmitOutcome.Invalid, Errors: errors.ToDictionary());
        }

        await using var session = await store.BeginAsync(requestId, cancellationToken);
        if (session is null)
        {
            return new SubmitResult(SubmitOutcome.NotFound);
        }

        // Checked again under the row lock: a double click or a second tab waited here for the first submission.
        var locked = session.State;
        if (AlreadyDecided(locked, key) is { } decidedMeanwhile)
        {
            return decidedMeanwhile;
        }

        if (locked.Version != input.Version)
        {
            return new SubmitResult(SubmitOutcome.StaleVersion);
        }

        if (locked is { ClinicId: { } clinicId, AppointmentDate: { } date, AppointmentStartTime: { } time })
        {
            await session.LockSlotAsync(clinicId, date, time, cancellationToken);
        }

        var check = await readiness.CheckAsync(requestId, cancellationToken);
        if (check is null)
        {
            return new SubmitResult(SubmitOutcome.NotFound);
        }

        if (!check.Ready)
        {
            return Refused(requestId, check);
        }

        var duplicates = await session.OtherOpenRequestsAsync(cancellationToken);
        if (duplicates.Any && duplicateReason is null)
        {
            var errors = new FieldErrors();
            errors.Add(SubmissionFields.DuplicateReason, DuplicateReasonRequired);
            return new SubmitResult(
                SubmitOutcome.Duplicate, Errors: errors.ToDictionary(), Code: SubmissionCodes.DuplicateRequest,
                Refusal: $"draft {requestId}: {SubmissionCodes.DuplicateRequest}", Duplicates: duplicates);
        }

        var now = clock.GetUtcNow();
        var year = (await drafts.GetClientTodayAsync(cancellationToken)).Year;
        var number = await session.NextSubmissionNumberAsync(year, cancellationToken);
        var snapshot = SubmissionReadinessSnapshot.From(check, now);
        var (clientId, crewMemberId) = await session.OwnerAsync(cancellationToken);
        var submitted = new MedicalRequestSubmittedEvent(
            requestId, clientId, locked.ClinicId, crewMemberId, userId, now, await session.IncludedAttachmentIdsAsync(cancellationToken));

        var version = await session.CommitAsync(
            new SubmissionDetails(number, now, userId, Attested: true, key, snapshot.ToJson(), duplicates.Any ? duplicateReason : null), submitted, cancellationToken);

        return new SubmitResult(
            SubmitOutcome.Submitted,
            new SubmissionResult(requestId, number, locked.DraftNumber, MedicalRequestStage.PendingApproval, now, version, snapshot));
    }

    /// <summary>A request past Draft: the stored answer for the same key, otherwise "not a draft". Null for a draft.</summary>
    private static SubmitResult? AlreadyDecided(SubmissionState state, Guid key)
    {
        if (state.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        if (state.IdempotencyKey == key && state is { SubmissionNumber: { } number, SubmittedAt: { } submittedAt })
        {
            // The status the submission set; the request may have moved on since, but the answer is the original.
            return new SubmitResult(
                SubmitOutcome.Replayed,
                new SubmissionResult(
                    state.Id, number, state.DraftNumber, MedicalRequestStage.PendingApproval, submittedAt, state.Version,
                    SubmissionReadinessSnapshot.FromJson(state.ReadinessSnapshot)));
        }

        return new SubmitResult(SubmitOutcome.NotADraft);
    }

    /// <summary>
    /// A failed check. When the only failure is the slot having filled up, it is "slot taken" (409); anything else,
    /// including a slot now past or no longer offered, is "not ready" (400) with every rule.
    /// </summary>
    private static SubmitResult Refused(int requestId, ReadinessResult check)
    {
        var failed = check.Failed.ToList();
        var errors = new FieldErrors();
        if (failed is [{ Key: ReadinessRuleKeys.SlotAvailable, Message: SlotAvailableRule.Full }])
        {
            errors.Add(SubmissionFields.AppointmentStartTime, SlotTakenMessage);
            return new SubmitResult(
                SubmitOutcome.SlotTaken, Errors: errors.ToDictionary(), Readiness: check, Code: SubmissionCodes.SlotTaken,
                Refusal: $"draft {requestId}: {SubmissionCodes.SlotTaken}");
        }

        foreach (var rule in failed)
        {
            errors.Add(SubmissionFields.Readiness, rule.Message ?? ReviewDraftService.ReadinessFailed);
        }

        return new SubmitResult(
            SubmitOutcome.NotReady, Errors: errors.ToDictionary(), Readiness: check, Code: SubmissionCodes.NotReady,
            Refusal: $"draft {requestId}: {SubmissionCodes.NotReady} ({string.Join(", ", failed.Select(r => r.Key))})");
    }
}
