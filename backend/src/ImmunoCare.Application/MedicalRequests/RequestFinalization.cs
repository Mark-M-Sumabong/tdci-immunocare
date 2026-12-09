using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Fit-to-Work / Final stage (medical-request-detail.md, section 13): POST /api/medical-requests/{id}/finalize and
// GET /finalize-options, the closed-request guard every command shares (F2), and the pure rules the final Overview
// uses: readiness on read (F5), the SLA variance (F7) and the required final documents (F4).

/// <summary>
/// Closed requests are read-only (F2): Completed, Rejected and Cancelled. Every command that changes a submitted
/// request checks this after the key's replay and answers 409 <see cref="Code"/> with the status, through its own
/// wrong-status outcome. The API logs the refusal as <c>medical-request.closed-change-refused</c>.
/// </summary>
public static class ClosedRequests
{
    public const string Code = "request-closed";

    public static bool IsClosed(MedicalRequestStage stage) => MedicalRequest.IsClosed(stage);

    /// <summary>The access log's detail, ids only: e.g. "request 1949: check-in refused, request-closed".</summary>
    public static string Refusal(int requestId, string command) => $"request {requestId}: {command} refused, {Code}";
}

/// <summary>Readiness as shown (F5): the stored readiness, or Expired once Valid Until has passed on the client's clock. Pure.</summary>
public static class ClearanceReadinessResolver
{
    /// <param name="clientToday">Today in the client's time zone (<see cref="WorkingCalendar.DateOf"/>).</param>
    public static ClearanceReadiness Resolve(MedicalClearance clearance, DateOnly? validUntil, DateOnly clientToday)
    {
        var stored = FinalizationRules.ReadinessFor(clearance);
        // Valid Until is the last valid day: the clearance expires the day after.
        return stored != ClearanceReadiness.NotReady && validUntil is { } until && clientToday > until ? ClearanceReadiness.Expired : stored;
    }

    public static ClearanceReadiness Resolve(MedicalClearance clearance, DateOnly? validUntil, string timeZoneId, DateTimeOffset now) =>
        Resolve(clearance, validUntil, LocalNow.In(timeZoneId, now).Today);

    /// <summary>The browser's code: <c>ready-for-onboarding</c>, <c>ready-with-restrictions</c>, <c>not-ready</c> or <c>expired</c>.</summary>
    public static string Code(ClearanceReadiness readiness) => readiness switch
    {
        ClearanceReadiness.ReadyForOnboarding => "ready-for-onboarding",
        ClearanceReadiness.ReadyWithRestrictions => "ready-with-restrictions",
        ClearanceReadiness.NotReady => "not-ready",
        _ => "expired",
    };

    /// <summary>The final status badge (F1): <c>cleared</c>, <c>cleared-with-restrictions</c> or <c>not-cleared</c>.</summary>
    public static string FinalStatus(MedicalClearance clearance) => clearance switch
    {
        MedicalClearance.Cleared => "cleared",
        MedicalClearance.ConditionallyCleared => "cleared-with-restrictions",
        MedicalClearance.NotCleared => "not-cleared",
        _ => throw new ArgumentOutOfRangeException(nameof(clearance), clearance, "A pending clearance isn't finalized."),
    };
}

/// <param name="ActualDays">The final turnaround (R6), one decimal.</param>
/// <param name="VarianceDays">Actual − target: negative is faster.</param>
/// <param name="VariancePercent">|variance| / target × 100, a whole percent.</param>
public sealed record SlaVariance(decimal ActualDays, decimal VarianceDays, int VariancePercent);

/// <summary>The final turnaround against the target (F7). Pure.</summary>
public static class SlaVarianceCalculator
{
    /// <summary>Null without a final turnaround (before approval, older data).</summary>
    public static SlaVariance? Calculate(decimal? actualDays, int targetWorkingDays)
    {
        if (actualDays is not { } actual || targetWorkingDays <= 0)
        {
            return null;
        }

        var variance = actual - targetWorkingDays;
        var percent = (int)Math.Round(Math.Abs(variance) / targetWorkingDays * 100m, MidpointRounding.AwayFromZero);
        return new SlaVariance(actual, variance, percent);
    }
}

/// <summary>A required final document row as the store reads it (F4).</summary>
public sealed record FinalRequirementFacts(int? PurposeId, int? PackageId, string DocumentTypeCode, string DocumentTypeName, bool ClearedOnly);

/// <summary>One of the request's documents as the final-document rules need it.</summary>
/// <param name="LinkedToResults">Linked to the results as final (R12).</param>
/// <param name="Stage">The stage it was uploaded at (S6).</param>
public sealed record FinalDocumentState(int Id, string DocumentTypeCode, string Stage, bool LinkedToResults)
{
    public bool IsFinal => FinalDocuments.IsFinal(LinkedToResults, Stage);
}

public sealed record DocumentTypeReference(string Code, string Name);

/// <param name="DocumentId">The latest final document of the type, when met.</param>
public sealed record FinalRequirementView(
    DocumentTypeReference DocumentType,
    bool Met,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? DocumentId = null);

/// <summary>What counts as a final document, and which ones a request needs (F4). Pure.</summary>
public static class FinalDocuments
{
    /// <summary>Linked to the results (R12), or uploaded during Results &amp; Clearance, where everything is final-stage material.</summary>
    public static bool IsFinal(bool linkedToResults, string stage) => linkedToResults || stage == DocumentStage.ResultsClearance;

    /// <summary>
    /// The union of the rows that apply to the request's purpose and package, each type once, in the rows' order;
    /// a cleared-only row only for Cleared and Conditionally Cleared. Met when a final document of the type exists.
    /// </summary>
    public static IReadOnlyList<FinalRequirementView> Evaluate(
        IReadOnlyList<FinalRequirementFacts> rows,
        int purposeId,
        int? packageId,
        MedicalClearance clearance,
        IReadOnlyList<FinalDocumentState> documents)
    {
        var cleared = ClearanceRules.NeedsValidity(clearance);
        return rows
            .Where(r => (r.PurposeId is null || r.PurposeId == purposeId) && (r.PackageId is null || r.PackageId == packageId))
            .Where(r => !r.ClearedOnly || cleared)
            .DistinctBy(r => r.DocumentTypeCode, StringComparer.Ordinal)
            .Select(r =>
            {
                var latest = documents.Where(d => d.IsFinal && d.DocumentTypeCode == r.DocumentTypeCode).MaxBy(d => d.Id);
                return new FinalRequirementView(new DocumentTypeReference(r.DocumentTypeCode, r.DocumentTypeName), latest is not null, latest?.Id);
            })
            .ToList();
    }
}

/// <summary>The receiving team when the client has none set (F6).</summary>
public static class ReceivingTeams
{
    public const string Default = "Planning & Deployment";

    public static string Of(string? clientSetting) => MedicalRequestText.Normalize(clientSetting) ?? Default;
}

/// <summary>POST .../{id}/finalize as the browser sends it. The idempotency key is a header.</summary>
/// <param name="ClosingNote">Optional, at most 500 characters; no medical details.</param>
/// <param name="DispositionCode">A <see cref="DispositionReason"/> code: required for Not Cleared, refused otherwise.</param>
public sealed record FinalizeInput(uint? Version, string? ClosingNote, string? DispositionCode);

/// <summary>The finalize command's field keys.</summary>
public static class FinalizeFields
{
    public const string Version = "version";
    public const string ClosingNote = "closingNote";
    public const string DispositionCode = "dispositionCode";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a refused finalize command's problem (section 13.3).</summary>
public static class FinalizeCodes
{
    public const string RequestClosed = ClosedRequests.Code;

    /// <summary>The request isn't in Results &amp; Clearance with recorded results.</summary>
    public const string NotForReview = ResultsCodes.NotForReview;

    /// <summary>The clearance is Pending: a follow-up evaluation comes first.</summary>
    public const string ResultsPending = "results-pending";

    /// <summary>A required final document is missing; the answer lists the type codes.</summary>
    public const string FinalDocumentsMissing = "final-documents-missing";
}

public enum FinalizeOutcome
{
    Done,

    /// <summary>The same key already finalized this request: the same answer again.</summary>
    Replayed,

    /// <summary>Field errors, or a missing or malformed key (<see cref="FinalizeCommandResult.Code"/>).</summary>
    Invalid,

    NotFound,

    /// <summary>The viewer can't finalize, or can't see the outcome (F8).</summary>
    Forbidden,

    /// <summary>Closed (<c>request-closed</c>) or not in Results &amp; Clearance (<c>not-for-review</c>): 409, with the current status.</summary>
    WrongStatus,

    StaleVersion,

    /// <summary>The key already made another change on this request.</summary>
    KeyReused,

    ResultsPending,

    DocumentsMissing,
}

/// <param name="Status">For <see cref="FinalizeOutcome.WrongStatus"/>: the request's current status.</param>
/// <param name="Missing">For <see cref="FinalizeOutcome.DocumentsMissing"/>: the missing document type codes.</param>
public sealed record FinalizeCommandResult(
    FinalizeOutcome Outcome,
    DecisionResult? Result = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null,
    IReadOnlyList<string>? Missing = null);

/// <summary>What the store reads about a request under the command's row lock.</summary>
/// <param name="Clearance">The recorded clearance; null without a results record (and for older ForReview requests, R11).</param>
/// <param name="Documents">The request's included documents.</param>
public sealed record FinalizeState(
    int Id,
    MedicalRequestStage Stage,
    uint Version,
    int ClientId,
    int CrewMemberId,
    int PurposeId,
    int? PackageId,
    MedicalClearance? Clearance,
    DateOnly? ValidUntil,
    IReadOnlyList<FinalDocumentState> Documents);

/// <summary>What the finalize options are built from.</summary>
public sealed record FinalizeOptionsData(
    int PurposeId,
    int? PackageId,
    MedicalClearance? Clearance,
    IReadOnlyList<FinalRequirementFacts> Requirements,
    IReadOnlyList<FinalDocumentState> Documents,
    IReadOnlyList<DispositionReasonView> DispositionReasons,
    string? ReceivingTeamName);

public sealed record DispositionReasonView(string Code, string Name);

/// <summary>GET .../{id}/finalize-options: what the Finalize &amp; Release dialog shows (section 13.3).</summary>
/// <param name="DispositionRequired">The outcome is Not Cleared.</param>
public sealed record FinalizeOptionsView(
    IReadOnlyList<FinalRequirementView> Requirements,
    IReadOnlyList<DispositionReasonView> DispositionReasons,
    string ReceivingTeam,
    bool DispositionRequired,
    int ClosingNoteMaxLength);

/// <summary>
/// The outbox message finalizing writes (F3): ids, codes and dates only, never a restriction or a test result. The
/// readiness is as finalized, never Expired.
/// </summary>
public sealed record MedicalRequestCompletedEvent(
    int RequestId,
    int ClientId,
    int CrewMemberId,
    string Clearance,
    DateOnly? ValidUntil,
    string Readiness,
    DateTimeOffset FinalizedAt)
{
    public const string Type = "MedicalRequestCompleted";
    public const int PayloadVersion = 1;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}

/// <summary>The finalize command's database work (Infrastructure). Scoped to the session's client; visibility follows decision 8.</summary>
public interface IRequestFinalizationStore
{
    /// <summary>Starts the transaction and locks the request row until it ends; null when the request isn't visible or is a draft.</summary>
    Task<IRequestFinalizationSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>The request's requirements, documents and the client's options; null when the request isn't visible or is a draft.</summary>
    Task<FinalizeOptionsData?> OptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);
}

/// <summary>One finalize transaction.</summary>
public interface IRequestFinalizationSession : IAsyncDisposable
{
    FinalizeState State { get; }

    /// <summary>What this key already did on the request; null when it isn't used on it.</summary>
    Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The client's active required final document rows.</summary>
    Task<IReadOnlyList<FinalRequirementFacts>> RequirementsAsync(CancellationToken cancellationToken);

    Task<bool> IsActiveDispositionAsync(string code, CancellationToken cancellationToken);

    /// <summary>
    /// Applies <see cref="MedicalRequest.Finalize"/>, adds its crew clearance row and marks the crew member's earlier
    /// current row of the same purpose superseded, adds the outbox message, saves (with the change history) and
    /// commits. Returns the new version.
    /// </summary>
    Task<uint> FinalizeAsync(FinalizationRecord record, OutboxEvent outbox, CancellationToken cancellationToken);
}

/// <summary>Finalize &amp; Release to Deployment. Implemented by <see cref="RequestFinalizationService"/>.</summary>
public interface IRequestFinalization
{
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> header as sent (null when missing).</param>
    Task<FinalizeCommandResult> FinalizeAsync(int requestId, FinalizeInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The dialog's options; null when the viewer can't open the request, can't finalize or see the outcome, or it has no recorded results (404).</summary>
    Task<FinalizeOptionsView?> OptionsAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>
/// Finalizes a Results &amp; Clearance request in one transaction (section 13, F9). The checks, in order: the key, a
/// signed-in user, the permission and the outcome access, the fields; then the row lock, the key's replay, the closed
/// guard, the status, the version, the outcome, the required final documents and the disposition. Then the change
/// with its status history, the crew clearance row, the outbox message and the change history. Anything refused
/// saves nothing.
/// </summary>
public sealed class RequestFinalizationService(
    IRequestFinalizationStore store,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRequestFinalization
{
    public const string ClosingNoteTooLong = "Keep the closing note to 500 characters.";
    public const string DispositionRequired = "Choose why the crew member leaves the process.";
    public const string DispositionNotApplicable = "Only a Not Cleared outcome has a disposition.";
    public const string DispositionUnavailable = "This reason is not available.";

    public async Task<FinalizeCommandResult> FinalizeAsync(int requestId, FinalizeInput input, string? idempotencyKey, CancellationToken cancellationToken)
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
            errors.Add(FinalizeFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var note = MedicalRequestText.Normalize(input.ClosingNote);
        if (note?.Length > FinalizationRules.ClosingNoteMaxLength)
        {
            errors.Add(FinalizeFields.ClosingNote, ClosingNoteTooLong);
        }

        var disposition = MedicalRequestText.Normalize(input.DispositionCode);
        if (disposition?.Length > DispositionReason.CodeMaxLength)
        {
            errors.Add(FinalizeFields.DispositionCode, DispositionUnavailable);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new FinalizeCommandResult(FinalizeOutcome.NotFound);
        }

        var state = session.State;
        if (await session.KeyUseAsync(key, cancellationToken) is { } used)
        {
            return used == KeyUse.Finalize
                ? new FinalizeCommandResult(FinalizeOutcome.Replayed, new DecisionResult(state.Id, MedicalRequestStage.Completed, state.Version))
                : new FinalizeCommandResult(FinalizeOutcome.KeyReused, Code: SchedulingCodes.IdempotencyKeyReused);
        }

        if (ClosedRequests.IsClosed(state.Stage))
        {
            return new FinalizeCommandResult(FinalizeOutcome.WrongStatus, Code: FinalizeCodes.RequestClosed, Status: state.Stage);
        }

        if (state is not { Stage: MedicalRequestStage.ForReview, Clearance: { } clearance })
        {
            return new FinalizeCommandResult(FinalizeOutcome.WrongStatus, Code: FinalizeCodes.NotForReview, Status: state.Stage);
        }

        if (state.Version != input.Version)
        {
            return new FinalizeCommandResult(FinalizeOutcome.StaleVersion, Code: SchedulingCodes.StaleVersion);
        }

        if (!FinalizationRules.CanFinalize(clearance))
        {
            return new FinalizeCommandResult(FinalizeOutcome.ResultsPending, Code: FinalizeCodes.ResultsPending);
        }

        var requirements = FinalDocuments.Evaluate(
            await session.RequirementsAsync(cancellationToken), state.PurposeId, state.PackageId, clearance, state.Documents);
        if (requirements.Where(r => !r.Met).Select(r => r.DocumentType.Code).ToList() is { Count: > 0 } missing)
        {
            return new FinalizeCommandResult(FinalizeOutcome.DocumentsMissing, Code: FinalizeCodes.FinalDocumentsMissing, Missing: missing);
        }

        if (FinalizationRules.NeedsDisposition(clearance) && disposition is null)
        {
            errors.Add(FinalizeFields.DispositionCode, DispositionRequired);
        }
        else if (!FinalizationRules.NeedsDisposition(clearance) && disposition is not null)
        {
            errors.Add(FinalizeFields.DispositionCode, DispositionNotApplicable);
        }
        else if (disposition is not null && !await session.IsActiveDispositionAsync(disposition, cancellationToken))
        {
            errors.Add(FinalizeFields.DispositionCode, DispositionUnavailable);
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        var record = new FinalizationRecord(userId, clock.GetUtcNow(), note, disposition, key);
        var outbox = new MedicalRequestCompletedEvent(
            state.Id, state.ClientId, state.CrewMemberId, clearance.ToString(), state.ValidUntil,
            FinalizationRules.ReadinessFor(clearance).ToString(), record.FinalizedAt).ToOutbox();
        var version = await session.FinalizeAsync(record, outbox, cancellationToken);
        return new FinalizeCommandResult(FinalizeOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.Completed, version));
    }

    public async Task<FinalizeOptionsView?> OptionsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || !CanFinalize())
        {
            return null;
        }

        if (await store.OptionsAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken) is not { Clearance: { } clearance } data)
        {
            return null;
        }

        return new FinalizeOptionsView(
            FinalDocuments.Evaluate(data.Requirements, data.PurposeId, data.PackageId, clearance, data.Documents),
            data.DispositionReasons,
            ReceivingTeams.Of(data.ReceivingTeamName),
            FinalizationRules.NeedsDisposition(clearance),
            FinalizationRules.ClosingNoteMaxLength);
    }

    /// <summary>The permission, and the outcome: nobody finalizes an outcome they can't see (F8).</summary>
    private bool CanFinalize() =>
        permissions.Has(Permissions.MedicalRequestsFinalize)
        && (permissions.Has(Permissions.MedicalRequestsViewClearance) || permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments));

    /// <summary>The checks before any field: the key, a signed-in user, the permissions. Null when they pass.</summary>
    private FinalizeCommandResult? Start(string? idempotencyKey)
    {
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            var keyErrors = new FieldErrors();
            keyErrors.Add(FinalizeFields.IdempotencyKey, RequestSchedulingService.IdempotencyKeyRequired);
            return new FinalizeCommandResult(FinalizeOutcome.Invalid, Errors: keyErrors.ToDictionary(), Code: SchedulingCodes.IdempotencyKey);
        }

        if (currentUser.UserId is null)
        {
            return new FinalizeCommandResult(FinalizeOutcome.NotFound);
        }

        return CanFinalize() ? null : new FinalizeCommandResult(FinalizeOutcome.Forbidden);
    }

    private static FinalizeCommandResult Invalid(FieldErrors errors) => new(FinalizeOutcome.Invalid, Errors: errors.ToDictionary());
}
