using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The Results & Clearance stage (medical-request-detail.md, section 12): POST /api/medical-requests/{id}/results and
// /results/corrections, and GET /result-options. Summary-level results only; detailed values stay in the reports.
// TODO(clinic-integration): a clinic portal or integration calls the same commands (R2).

/// <summary>POST .../{id}/results as the browser sends it. The idempotency key is a header.</summary>
/// <param name="MedicalResult">A <see cref="Domain.Medical.MedicalResult"/> name, e.g. FitToWork.</param>
/// <param name="Clearance">A <see cref="MedicalClearance"/> name, e.g. Cleared.</param>
/// <param name="ValidUntil">Only for Cleared and Conditionally Cleared.</param>
/// <param name="DocumentIds">The final documents: attachments of the request (R12).</param>
public sealed record ResultsInput(
    uint? Version,
    IReadOnlyList<ProcedureResultInput>? Procedures,
    string? MedicalResult,
    string? Clearance,
    string? RestrictionSummary,
    DateTimeOffset? ReleasedAt,
    DateOnly? ValidUntil,
    IReadOnlyList<int>? DocumentIds);

/// <param name="ResultCode">A <see cref="Domain.Medical.ResultCode"/> code of the client for the test's kind.</param>
/// <param name="ResultStatus">Cleared or Flagged.</param>
public sealed record ProcedureResultInput(int? Id, string? ResultCode, string? ResultStatus);

/// <summary>
/// POST .../{id}/results/corrections (R7): only what changes; a field left out keeps its value. A restriction summary
/// or Valid Until that no longer applies to the new outcome is dropped.
/// </summary>
/// <param name="ReasonCode">A <see cref="ResultCorrectionReason"/> code of the client; required.</param>
public sealed record ResultsCorrectionInput(
    uint? Version,
    string? ReasonCode,
    IReadOnlyList<ProcedureResultInput>? Procedures,
    string? MedicalResult,
    string? Clearance,
    string? RestrictionSummary,
    DateTimeOffset? ReleasedAt,
    DateOnly? ValidUntil,
    IReadOnlyList<int>? DocumentIds);

/// <summary>The results commands' field keys. A test's fields are <c>procedures[i].resultCode</c> and so on.</summary>
public static class ResultsFields
{
    public const string Version = "version";
    public const string Procedures = "procedures";
    public const string MedicalResult = "medicalResult";
    public const string Clearance = "clearance";
    public const string RestrictionSummary = "restrictionSummary";
    public const string ReleasedAt = "releasedAt";
    public const string ValidUntil = "validUntil";
    public const string DocumentIds = "documentIds";
    public const string ReasonCode = "reasonCode";
    public const string IdempotencyKey = "idempotencyKey";

    public static string Procedure(int index, string field) => string.Create(CultureInfo.InvariantCulture, $"procedures[{index}].{field}");
}

/// <summary>The <c>code</c> of a refused results command's problem (section 12.3).</summary>
public static class ResultsCodes
{
    /// <summary>Record: the request isn't checked in.</summary>
    public const string NotInExamination = ExaminationCodes.NotInExamination;

    /// <summary>Record: a test isn't Completed, Waived or Not Required yet.</summary>
    public const string TestsUnfinished = "tests-unfinished";

    /// <summary>Correction: the request has no recorded results in Results &amp; Clearance.</summary>
    public const string NotForReview = "not-for-review";

    public const string ProcedureNotOnRequest = ExaminationCodes.ProcedureNotOnRequest;

    public const string DocumentNotOnRequest = SchedulingCodes.DocumentNotOnRequest;
}

public enum ResultsOutcome
{
    Done,

    /// <summary>The same key already made the same command on this request: the same answer again.</summary>
    Replayed,

    /// <summary>Field errors, or a missing or malformed key (<see cref="ResultsCommandResult.Code"/>).</summary>
    Invalid,

    NotFound,

    /// <summary>The viewer can't record results (the API's filter normally answers first).</summary>
    Forbidden,

    /// <summary>Not checked in (record) or no recorded results (correction): 409, with the current status.</summary>
    WrongStatus,

    TestsUnfinished,

    StaleVersion,

    /// <summary>The key already made another change on this request.</summary>
    KeyReused,

    ProcedureNotOnRequest,

    DocumentNotOnRequest,
}

/// <param name="Status">For <see cref="ResultsOutcome.WrongStatus"/>: the request's current status.</param>
public sealed record ResultsCommandResult(
    ResultsOutcome Outcome,
    DecisionResult? Result = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null);

/// <summary>One of the request's procedures as the results commands need it.</summary>
public sealed record ProcedureResultState(int Id, string Name, ProcedureKind Kind, bool IsConditional, ProcedureStatus Status, string? ResultCode, ResultStatus? ResultStatus);

/// <summary>One of the request's attachments as the results commands need it: its type, for the required final documents.</summary>
public sealed record ResultDocumentState(int Id, string DocumentTypeCode);

/// <summary>The results as recorded, for a correction to start from.</summary>
public sealed record RecordedResults(
    MedicalResult MedicalResult,
    MedicalClearance Clearance,
    string? RestrictionSummary,
    DateTimeOffset ReleasedAt,
    DateOnly? ValidUntil,
    IReadOnlyList<int> DocumentIds);

/// <summary>What the store reads about a request under the command's row lock.</summary>
/// <param name="TimeZoneId">The appointment's zone: the dates (released, valid until) are on the clinic's clock.</param>
/// <param name="CheckedInAt">The recorded check-in; null before it (and for older requests, M11).</param>
/// <param name="Recorded">The recorded results; null until recorded (and for older ForReview requests, R11).</param>
public sealed record ResultsState(
    int Id,
    MedicalRequestStage Stage,
    uint Version,
    int ClientId,
    int PurposeId,
    string? TimeZoneId,
    DateTimeOffset? CheckedInAt,
    RecordedResults? Recorded,
    IReadOnlyList<ProcedureResultState> Procedures,
    IReadOnlyList<ResultDocumentState> Documents);

/// <summary>A result code the dialog offers (R4).</summary>
public sealed record ResultCodeView(
    string Code,
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ResultStatus>))] ResultStatus SuggestedStatus);

/// <summary>A validity rule (R5).</summary>
public sealed record ValidityRuleFacts(int? PurposeId, int DefaultMonths, int MaxMonths);

/// <summary>Resolves the validity rule for a request and the dates it allows (R5). Pure.</summary>
public static class ClearanceValidity
{
    /// <summary>Used when the client has no rule at all; the seeds give every client a default rule (12, 24).</summary>
    public static readonly ValidityRuleFacts Fallback = new(null, 12, 24);

    /// <summary>The purpose's active rule, else the client's default rule, else <see cref="Fallback"/>.</summary>
    public static ValidityRuleFacts Resolve(IReadOnlyList<ValidityRuleFacts> activeRules, int purposeId) =>
        activeRules.FirstOrDefault(r => r.PurposeId == purposeId)
        ?? activeRules.FirstOrDefault(r => r.PurposeId is null)
        ?? Fallback;

    public static DateOnly DefaultUntil(DateOnly released, ValidityRuleFacts rule) => released.AddMonths(rule.DefaultMonths);

    public static DateOnly MaxUntil(DateOnly released, ValidityRuleFacts rule) => released.AddMonths(rule.MaxMonths);
}

/// <summary>GET .../{id}/result-options: what the Record Results dialog offers (section 12.3).</summary>
/// <param name="Procedures">Every procedure; only Completed tests but the evaluation take a result.</param>
/// <param name="Clearances">The clearances allowed with each medical result (R4).</param>
public sealed record ResultOptionsView(
    IReadOnlyList<ProcedureResultOptions> Procedures,
    ValidityRuleView Validity,
    IReadOnlyDictionary<string, IReadOnlyList<string>> Clearances,
    int RestrictionSummaryMaxLength);

/// <param name="Codes">The result codes for its kind; empty when it takes no result here.</param>
public sealed record ProcedureResultOptions(
    int Id,
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ProcedureKind>))] ProcedureKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ProcedureStatus>))] ProcedureStatus Status,
    IReadOnlyList<ResultCodeView> Codes);

public sealed record ValidityRuleView(int DefaultMonths, int MaxMonths);

/// <summary>
/// GET .../{id}/results/correction-options (R7): the recorded values the Correct Results form starts from, the reasons,
/// and what recording offers. Clinical data: each answer is logged as a clinical read.
/// </summary>
/// <param name="Version">The version these values belong to: the correction sends it back.</param>
/// <param name="TimeZoneId">The clinic's zone, for the release time.</param>
public sealed record CorrectionOptionsView(
    uint Version,
    DateTimeOffset? CheckedInAt,
    string? TimeZoneId,
    IReadOnlyList<CorrectionReasonView> Reasons,
    RecordedResultsView Recorded,
    ResultOptionsView Options);

/// <summary>An active <see cref="ResultCorrectionReason"/>.</summary>
public sealed record CorrectionReasonView(string Code, string Name);

/// <param name="Procedures">The tests with a result; the evaluation's is the medical result.</param>
public sealed record RecordedResultsView(
    IReadOnlyList<RecordedProcedureResultView> Procedures,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalResult>))] MedicalResult MedicalResult,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalClearance>))] MedicalClearance Clearance,
    string? RestrictionSummary,
    DateTimeOffset ReleasedAt,
    DateOnly? ValidUntil,
    IReadOnlyList<int> DocumentIds);

/// <param name="ResultName">The code's name, also when it was deactivated since.</param>
public sealed record RecordedProcedureResultView(
    int Id,
    string ResultCode,
    string ResultName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ResultStatus>))] ResultStatus ResultStatus);

/// <param name="Outcome">Done, NotFound, Forbidden or WrongStatus (with <paramref name="Code"/> and <paramref name="Status"/>).</param>
/// <param name="CrewMemberId">For the access log only.</param>
public sealed record CorrectionOptionsResult(
    ResultsOutcome Outcome,
    CorrectionOptionsView? View = null,
    int CrewMemberId = 0,
    string? Code = null,
    MedicalRequestStage? Status = null);

/// <summary>
/// The outbox message recording or correcting results writes (R8): ids and the time only. Version 1 also had the result,
/// the clearance and its date (Q15); whoever needs them reads the request, with its access rules.
/// </summary>
public sealed record MedicalClearanceRecordedEvent(
    int RequestId,
    int ClientId,
    int RecordedBy,
    DateTimeOffset RecordedAt)
{
    public const string Type = "MedicalClearanceRecorded";
    public const int PayloadVersion = 2;

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, DecisionJson.Options));
}

/// <summary>The results commands' database work (Infrastructure). Scoped to the session's client; visibility follows decision 8.</summary>
public interface IRequestResultsStore
{
    /// <summary>Starts the transaction and locks the request row until it ends; null when the request isn't visible or is a draft.</summary>
    Task<IRequestResultsSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>The request's procedures, purpose and the client's options; null when the request isn't visible or is a draft.</summary>
    Task<ResultOptionsData?> OptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>The recorded results and what a correction offers; null when the request isn't visible or is a draft.</summary>
    Task<CorrectionOptionsData?> CorrectionOptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);
}

/// <summary>What the result options are built from.</summary>
public sealed record ResultOptionsData(
    int PurposeId,
    IReadOnlyList<ProcedureResultState> Procedures,
    IReadOnlyDictionary<ProcedureKind, IReadOnlyList<ResultCodeView>> Codes,
    IReadOnlyList<ValidityRuleFacts> ValidityRules);

/// <summary>What the correction options are built from.</summary>
/// <param name="Version">Read before the values, so a change in between makes the correction stale, never silently wrong.</param>
/// <param name="Recorded">Null until recorded, and for older ForReview requests (R11).</param>
/// <param name="ResultNames">The recorded codes' names by procedure id, deactivated codes included.</param>
public sealed record CorrectionOptionsData(
    int CrewMemberId,
    MedicalRequestStage Stage,
    uint Version,
    string? TimeZoneId,
    DateTimeOffset? CheckedInAt,
    RecordedResults? Recorded,
    IReadOnlyDictionary<int, string> ResultNames,
    IReadOnlyList<CorrectionReasonView> Reasons,
    ResultOptionsData Options);

/// <summary>One results transaction.</summary>
public interface IRequestResultsSession : IAsyncDisposable
{
    ResultsState State { get; }

    /// <summary>What this key already did on the request; null when it isn't used on it.</summary>
    Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The client's active result codes, by kind.</summary>
    Task<IReadOnlyDictionary<ProcedureKind, IReadOnlyList<ResultCodeView>>> ResultCodesAsync(CancellationToken cancellationToken);

    /// <summary>The client's active validity rules.</summary>
    Task<IReadOnlyList<ValidityRuleFacts>> ValidityRulesAsync(CancellationToken cancellationToken);

    Task<bool> IsActiveCorrectionReasonAsync(string reasonCode, CancellationToken cancellationToken);

    /// <summary>Applies <see cref="MedicalRequest.RecordResults"/>, adds the outbox message, saves (with the change history) and commits. Returns the new version.</summary>
    Task<uint> RecordAsync(ResultsRecord record, OutboxEvent outbox, CancellationToken cancellationToken);

    /// <summary>Applies <see cref="MedicalRequest.CorrectResults"/>, adds the outbox message, saves and commits. Returns the new version.</summary>
    Task<uint> CorrectAsync(ResultsRecord record, string reasonCode, OutboxEvent outbox, CancellationToken cancellationToken);
}

/// <summary>Record Results &amp; Clearance and its correction. Implemented by <see cref="RequestResultsService"/>.</summary>
public interface IRequestResults
{
    /// <param name="idempotencyKey">The <c>Idempotency-Key</c> header as sent (null when missing).</param>
    Task<ResultsCommandResult> RecordAsync(int requestId, ResultsInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ResultsCommandResult> CorrectAsync(int requestId, ResultsCorrectionInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The dialog's options; null when the viewer can't open the request or can't record results (404).</summary>
    Task<ResultOptionsView?> OptionsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The Correct Results form's values and options. Needs clinical access as well as recording results.</summary>
    Task<CorrectionOptionsResult> CorrectionOptionsAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>
/// Records the results and the clearance in one transaction (section 12): row lock; the key (a replay answers the same
/// again), the status, the version, every test finished; the codes, the outcome's rules, the release time, the
/// validity rule and the final documents; then the change with its history, the outbox message and the change
/// history. Anything refused saves nothing.
/// </summary>
public sealed class RequestResultsService(
    IRequestResultsStore store,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRequestResults
{
    public const string ChooseMedicalResult = "Choose Fit to Work, Fit with Restrictions, Unfit or Pending Further Evaluation.";
    public const string ChooseClearance = "Choose Cleared, Conditionally Cleared, Not Cleared or Pending.";
    public const string ClearanceInconsistent = "This clearance doesn't go with the medical result.";
    public const string RestrictionSummaryRequired = "Summarize the restrictions.";
    public const string RestrictionSummaryTooLong = "Keep the restriction summary to 500 characters.";
    public const string RestrictionSummaryNotApplicable = "Only Fit with Restrictions has a restriction summary.";
    public const string ReleasedAtRequired = "Enter when the results were released.";
    public const string ReleasedInFuture = "The release time can't be in the future.";
    public const string ReleasedBeforeCheckIn = "The release time can't be before the check-in.";
    public const string ValidUntilRequired = "Enter until when the clearance is valid.";
    public const string ValidUntilNotApplicable = "Only Cleared and Conditionally Cleared have a Valid Until date.";
    public const string ValidUntilBeforeRelease = "Valid Until can't be before the release date.";
    public const string ValidUntilOverMaximum = "Valid Until can't be later than {0} ({1} months after the release).";
    public const string ProcedureUnknown = "Choose one of this request's tests.";
    public const string ProcedureTwice = "This test is listed more than once.";
    public const string ResultRequired = "Choose this test's result.";
    public const string ResultUnavailable = "This result isn't available for this test.";
    public const string ResultStatusUnknown = "Choose Cleared or Flagged.";
    public const string NoResultHere = "Only a completed test takes a result here; the Fit-to-Work evaluation takes the medical result.";
    public const string ResultsMissing = "Record a result for every completed test.";
    public const string DocumentsRequired = "Choose the final documents.";
    public const string DocumentTwice = "This document is listed more than once.";
    public const string ReportRequired = "Include the Medical Examination Report.";
    public const string CertificateRequired = "Include the Medical Clearance Certificate.";
    public const string CorrectionReasonRequired = "Choose why the results are corrected.";
    public const string CorrectionReasonUnavailable = "This reason is not available.";
    public const string NothingToCorrect = "Change at least one value.";

    /// <summary>The final report every recording needs (R12).</summary>
    public const string ReportTypeCode = StandardDocumentTypes.MedicalExamReportCode;

    /// <summary>The certificate a Cleared or Conditionally Cleared outcome needs (R12).</summary>
    public const string CertificateTypeCode = StandardDocumentTypes.ClearanceCertificateCode;

    public async Task<ResultsCommandResult> RecordAsync(int requestId, ResultsInput input, string? idempotencyKey, CancellationToken cancellationToken)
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
            errors.Add(ResultsFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var outcome = ParseOutcome(input.MedicalResult, input.Clearance, errors);
        var releasedAt = ParseReleasedAt(input.ReleasedAt, now, errors);
        var results = ParseResults(input.Procedures ?? [], errors);
        var documentIds = ParseDocuments(input.DocumentIds, errors);
        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ResultsCommandResult(ResultsOutcome.NotFound);
        }

        var state = session.State;
        if (await Replay(session, key, KeyUse.RecordResults, cancellationToken) is { } replay)
        {
            return replay;
        }

        if (ClosedRequests.IsClosed(state.Stage))
        {
            return new ResultsCommandResult(ResultsOutcome.WrongStatus, Code: ClosedRequests.Code, Status: state.Stage);
        }

        if (state is not { Stage: MedicalRequestStage.InProgress, CheckedInAt: { } checkedInAt })
        {
            return new ResultsCommandResult(ResultsOutcome.WrongStatus, Code: ResultsCodes.NotInExamination, Status: state.Stage);
        }

        if (state.Version != input.Version)
        {
            return new ResultsCommandResult(ResultsOutcome.StaleVersion, Code: SchedulingCodes.StaleVersion);
        }

        if (state.Procedures.Any(p => p.Kind != ProcedureKind.Evaluation && !ProcedureStatuses.IsFinished(p.Status)))
        {
            return new ResultsCommandResult(ResultsOutcome.TestsUnfinished, Code: ResultsCodes.TestsUnfinished);
        }

        var record = new Draft(outcome!.Value.Result, outcome.Value.Clearance, input.RestrictionSummary, InCheckInMinute(releasedAt!.Value, checkedInAt), input.ValidUntil, results, documentIds);
        if (await CheckAsync(session, state, record, checkedInAt, errors, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        var resultsRecord = record.ToRecord(userId, now, key);
        var outbox = Event(state, resultsRecord);
        var version = await session.RecordAsync(resultsRecord, outbox, cancellationToken);
        return new ResultsCommandResult(ResultsOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.ForReview, version));
    }

    public async Task<ResultsCommandResult> CorrectAsync(int requestId, ResultsCorrectionInput input, string? idempotencyKey, CancellationToken cancellationToken)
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
            errors.Add(ResultsFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var reason = MedicalRequestText.Normalize(input.ReasonCode);
        if (reason is null)
        {
            errors.Add(ResultsFields.ReasonCode, CorrectionReasonRequired);
        }

        MedicalResult? result = input.MedicalResult is null ? null : ParseEnum<MedicalResult>(input.MedicalResult, ResultsFields.MedicalResult, ChooseMedicalResult, errors);
        MedicalClearance? clearance = input.Clearance is null ? null : ParseEnum<MedicalClearance>(input.Clearance, ResultsFields.Clearance, ChooseClearance, errors);
        var releasedAt = input.ReleasedAt is null ? null : ParseReleasedAt(input.ReleasedAt, now, errors);
        var results = ParseResults(input.Procedures ?? [], errors);
        var documentIds = input.DocumentIds is null ? null : ParseDocuments(input.DocumentIds, errors);
        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        await using var session = await store.BeginAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (session is null)
        {
            return new ResultsCommandResult(ResultsOutcome.NotFound);
        }

        var state = session.State;
        if (await Replay(session, key, KeyUse.CorrectResults, cancellationToken) is { } replay)
        {
            return replay;
        }

        if (ClosedRequests.IsClosed(state.Stage))
        {
            return new ResultsCommandResult(ResultsOutcome.WrongStatus, Code: ClosedRequests.Code, Status: state.Stage);
        }

        if (state is not { Stage: MedicalRequestStage.ForReview, Recorded: { } recorded })
        {
            return new ResultsCommandResult(ResultsOutcome.WrongStatus, Code: ResultsCodes.NotForReview, Status: state.Stage);
        }

        if (state.Version != input.Version)
        {
            return new ResultsCommandResult(ResultsOutcome.StaleVersion, Code: SchedulingCodes.StaleVersion);
        }

        if (!await session.IsActiveCorrectionReasonAsync(reason!, cancellationToken))
        {
            errors.Add(ResultsFields.ReasonCode, CorrectionReasonUnavailable);
            return Invalid(errors);
        }

        // The recorded values, with what was sent in their place. A detail the new outcome doesn't have is dropped.
        var newResult = result ?? recorded.MedicalResult;
        var newClearance = clearance ?? recorded.Clearance;
        var summary = input.RestrictionSummary ?? (ClearanceRules.NeedsRestrictionSummary(newResult) ? recorded.RestrictionSummary : null);
        var validUntil = input.ValidUntil ?? (ClearanceRules.NeedsValidity(newClearance) ? recorded.ValidUntil : null);
        var merged = state.Procedures
            .Where(p => p is { ResultCode: not null, ResultStatus: not null } && p.Kind != ProcedureKind.Evaluation)
            .Select(p => (Index: -1, Result: new ProcedureResult(p.Id, p.ResultCode!, p.ResultStatus!.Value)))
            .Where(p => results.All(r => r.Result.ProcedureId != p.Result.ProcedureId))
            .Concat(results)
            .ToList();
        var released = releasedAt is { } sent ? InCheckInMinute(sent, state.CheckedInAt) : recorded.ReleasedAt;
        var record = new Draft(newResult, newClearance, summary, released, validUntil, merged, documentIds ?? recorded.DocumentIds);

        var unchanged = newResult == recorded.MedicalResult && newClearance == recorded.Clearance
            && MedicalRequestText.Normalize(summary) == recorded.RestrictionSummary && record.ReleasedAt == recorded.ReleasedAt
            && validUntil == recorded.ValidUntil && record.DocumentIds.Order().SequenceEqual(recorded.DocumentIds.Order())
            && results.All(r => state.Procedures.Any(p => p.Id == r.Result.ProcedureId && p.ResultCode == r.Result.ResultCode && p.ResultStatus == r.Result.Status));
        if (unchanged)
        {
            errors.Add(ResultsFields.ReasonCode, NothingToCorrect);
            return Invalid(errors);
        }

        if (await CheckAsync(session, state, record, state.CheckedInAt ?? DateTimeOffset.MinValue, errors, cancellationToken) is { } conflict)
        {
            return conflict;
        }

        if (!errors.IsEmpty)
        {
            return Invalid(errors);
        }

        var resultsRecord = record.ToRecord(userId, now, key);
        var outbox = Event(state, resultsRecord);
        var version = await session.CorrectAsync(resultsRecord, reason!, outbox, cancellationToken);
        return new ResultsCommandResult(ResultsOutcome.Done, new DecisionResult(state.Id, MedicalRequestStage.ForReview, version));
    }

    public async Task<ResultOptionsView?> OptionsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || !permissions.Has(Permissions.MedicalRequestsRecordResults))
        {
            return null;
        }

        if (await store.OptionsAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken) is not { } data)
        {
            return null;
        }

        return OptionsView(data);
    }

    public async Task<CorrectionOptionsResult> CorrectionOptionsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return new CorrectionOptionsResult(ResultsOutcome.NotFound);
        }

        if (!permissions.Has(Permissions.MedicalRequestsRecordResults) || !permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments))
        {
            return new CorrectionOptionsResult(ResultsOutcome.Forbidden);
        }

        if (await store.CorrectionOptionsAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken) is not { } data)
        {
            return new CorrectionOptionsResult(ResultsOutcome.NotFound);
        }

        if (ClosedRequests.IsClosed(data.Stage))
        {
            return new CorrectionOptionsResult(ResultsOutcome.WrongStatus, Code: ClosedRequests.Code, Status: data.Stage);
        }

        if (data is not { Stage: MedicalRequestStage.ForReview, Recorded: { } recorded })
        {
            return new CorrectionOptionsResult(ResultsOutcome.WrongStatus, Code: ResultsCodes.NotForReview, Status: data.Stage);
        }

        var tests = data.Options.Procedures
            .Where(p => p is { ResultCode: not null, ResultStatus: not null } && p.Kind != ProcedureKind.Evaluation)
            .Select(p => new RecordedProcedureResultView(p.Id, p.ResultCode!, data.ResultNames.GetValueOrDefault(p.Id, p.ResultCode!), p.ResultStatus!.Value))
            .ToList();
        return new CorrectionOptionsResult(
            ResultsOutcome.Done,
            new CorrectionOptionsView(
                data.Version, data.CheckedInAt, data.TimeZoneId, data.Reasons,
                new RecordedResultsView(
                    tests, recorded.MedicalResult, recorded.Clearance, recorded.RestrictionSummary, recorded.ReleasedAt, recorded.ValidUntil, recorded.DocumentIds),
                OptionsView(data.Options)),
            data.CrewMemberId);
    }

    private static ResultOptionsView OptionsView(ResultOptionsData data)
    {
        var rule = ClearanceValidity.Resolve(data.ValidityRules, data.PurposeId);
        return new ResultOptionsView(
            data.Procedures
                .Select(p => new ProcedureResultOptions(
                    p.Id, p.Name, p.Kind, p.Status,
                    TakesResult(p) && data.Codes.TryGetValue(p.Kind, out var codes) ? codes : []))
                .ToList(),
            new ValidityRuleView(rule.DefaultMonths, rule.MaxMonths),
            Enum.GetValues<MedicalResult>().ToDictionary(r => r.ToString(), r => (IReadOnlyList<string>)ClearanceRules.AllowedFor(r).Select(c => c.ToString()).ToList()),
            ClearanceRules.RestrictionSummaryMaxLength);
    }

    /// <summary>A Completed test but the evaluation: the only procedures that take a result here (R4).</summary>
    private static bool TakesResult(ProcedureResultState procedure) =>
        procedure.Kind != ProcedureKind.Evaluation && procedure.Status == ProcedureStatus.Completed;

    /// <summary>The values being recorded, before who and when.</summary>
    private sealed record Draft(
        MedicalResult MedicalResult,
        MedicalClearance Clearance,
        string? RestrictionSummary,
        DateTimeOffset ReleasedAt,
        DateOnly? ValidUntil,
        IReadOnlyList<(int Index, ProcedureResult Result)> Results,
        IReadOnlyList<int> DocumentIds)
    {
        public ResultsRecord ToRecord(int userId, DateTimeOffset now, Guid key) => new(
            Results.Select(r => r.Result).ToList(), MedicalResult, Clearance, MedicalRequestText.Normalize(RestrictionSummary),
            ReleasedAt, ValidUntil, DocumentIds, userId, now, key);
    }

    /// <summary>The rules that need the request and the client's lookups. Returns a conflict, or adds field errors.</summary>
    private static async Task<ResultsCommandResult?> CheckAsync(
        IRequestResultsSession session, ResultsState state, Draft record, DateTimeOffset checkedInAt, FieldErrors errors, CancellationToken cancellationToken)
    {
        var procedures = state.Procedures.ToDictionary(p => p.Id);
        if (record.Results.Any(r => !procedures.ContainsKey(r.Result.ProcedureId)))
        {
            return new ResultsCommandResult(ResultsOutcome.ProcedureNotOnRequest, Code: ResultsCodes.ProcedureNotOnRequest);
        }

        var documents = state.Documents.ToDictionary(d => d.Id);
        if (record.DocumentIds.Any(id => !documents.ContainsKey(id)))
        {
            return new ResultsCommandResult(ResultsOutcome.DocumentNotOnRequest, Code: ResultsCodes.DocumentNotOnRequest);
        }

        if (!ClearanceRules.IsConsistent(record.MedicalResult, record.Clearance))
        {
            errors.Add(ResultsFields.Clearance, ClearanceInconsistent);
        }

        var summary = MedicalRequestText.Normalize(record.RestrictionSummary);
        if (ClearanceRules.NeedsRestrictionSummary(record.MedicalResult))
        {
            if (summary is null)
            {
                errors.Add(ResultsFields.RestrictionSummary, RestrictionSummaryRequired);
            }
            else if (summary.Length > ClearanceRules.RestrictionSummaryMaxLength)
            {
                errors.Add(ResultsFields.RestrictionSummary, RestrictionSummaryTooLong);
            }
        }
        else if (summary is not null)
        {
            errors.Add(ResultsFields.RestrictionSummary, RestrictionSummaryNotApplicable);
        }

        if (record.ReleasedAt < checkedInAt)
        {
            errors.Add(ResultsFields.ReleasedAt, ReleasedBeforeCheckIn);
        }

        await CheckValidityAsync(session, state, record, errors, cancellationToken);
        await CheckResultsAsync(session, procedures, record, errors, cancellationToken);

        var types = record.DocumentIds.Select(id => documents[id].DocumentTypeCode).ToHashSet(StringComparer.Ordinal);
        if (!types.Contains(ReportTypeCode))
        {
            errors.Add(ResultsFields.DocumentIds, ReportRequired);
        }

        if (ClearanceRules.NeedsCertificate(record.Clearance) && !types.Contains(CertificateTypeCode))
        {
            errors.Add(ResultsFields.DocumentIds, CertificateRequired);
        }

        return null;
    }

    /// <summary>Valid Until (R5): only where it applies, from the release date (on the clinic's clock) up to the rule's maximum.</summary>
    private static async Task CheckValidityAsync(
        IRequestResultsSession session, ResultsState state, Draft record, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (!ClearanceRules.NeedsValidity(record.Clearance))
        {
            if (record.ValidUntil is not null)
            {
                errors.Add(ResultsFields.ValidUntil, ValidUntilNotApplicable);
            }

            return;
        }

        if (record.ValidUntil is not { } validUntil)
        {
            errors.Add(ResultsFields.ValidUntil, ValidUntilRequired);
            return;
        }

        var released = ReleasedDate(record.ReleasedAt, state.TimeZoneId);
        var rule = ClearanceValidity.Resolve(await session.ValidityRulesAsync(cancellationToken), state.PurposeId);
        var max = ClearanceValidity.MaxUntil(released, rule);
        if (validUntil < released)
        {
            errors.Add(ResultsFields.ValidUntil, ValidUntilBeforeRelease);
        }
        else if (validUntil > max)
        {
            errors.Add(ResultsFields.ValidUntil, string.Format(CultureInfo.InvariantCulture, ValidUntilOverMaximum, max.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), rule.MaxMonths));
        }
    }

    /// <summary>Each test's result (R4): a result for every Completed test but the evaluation, each a code of its kind.</summary>
    private static async Task CheckResultsAsync(
        IRequestResultsSession session,
        IReadOnlyDictionary<int, ProcedureResultState> procedures,
        Draft record,
        FieldErrors errors,
        CancellationToken cancellationToken)
    {
        var codes = await session.ResultCodesAsync(cancellationToken);
        foreach (var (index, result) in record.Results)
        {
            var procedure = procedures[result.ProcedureId];
            if (!TakesResult(procedure))
            {
                errors.Add(index >= 0 ? ResultsFields.Procedure(index, "id") : ResultsFields.Procedures, NoResultHere);
            }
            // A result carried over unchanged by a correction (index -1) keeps its code even if deactivated since.
            else if (index >= 0 && (!codes.TryGetValue(procedure.Kind, out var allowed) || allowed.All(c => c.Code != result.ResultCode)))
            {
                errors.Add(index >= 0 ? ResultsFields.Procedure(index, "resultCode") : ResultsFields.Procedures, ResultUnavailable);
            }
        }

        var given = record.Results.Select(r => r.Result.ProcedureId).ToHashSet();
        if (procedures.Values.Any(p => TakesResult(p) && !given.Contains(p.Id)))
        {
            errors.Add(ResultsFields.Procedures, ResultsMissing);
        }
    }

    private static DateOnly ReleasedDate(DateTimeOffset releasedAt, string? timeZoneId) =>
        timeZoneId is not null ? LocalNow.In(timeZoneId, releasedAt).Today : DateOnly.FromDateTime(releasedAt.UtcDateTime);

    private static (MedicalResult Result, MedicalClearance Clearance)? ParseOutcome(string? result, string? clearance, FieldErrors errors)
    {
        var medicalResult = ParseEnum<MedicalResult>(result, ResultsFields.MedicalResult, ChooseMedicalResult, errors);
        var medicalClearance = ParseEnum<MedicalClearance>(clearance, ResultsFields.Clearance, ChooseClearance, errors);
        return medicalResult is { } r && medicalClearance is { } c ? (r, c) : null;
    }

    /// <summary>Exact names only, as the other enums the API takes ("FitToWork"); numbers are refused.</summary>
    private static T? ParseEnum<T>(string? text, string field, string message, FieldErrors errors)
        where T : struct, Enum
    {
        var trimmed = text?.Trim();
        if (trimmed is { Length: > 0 } && !char.IsDigit(trimmed[0]) && Enum.TryParse<T>(trimmed, ignoreCase: false, out var value) && Enum.IsDefined(value))
        {
            return value;
        }

        errors.Add(field, message);
        return null;
    }

    private static DateTimeOffset? ParseReleasedAt(DateTimeOffset? releasedAt, DateTimeOffset now, FieldErrors errors)
    {
        if (releasedAt is not { } at)
        {
            errors.Add(ResultsFields.ReleasedAt, ReleasedAtRequired);
            return null;
        }

        if (at > now)
        {
            errors.Add(ResultsFields.ReleasedAt, ReleasedInFuture);
            return null;
        }

        return at;
    }

    /// <summary>
    /// The form's time has no seconds, but a check-in does: a release in the check-in's own minute, but before its
    /// seconds, is taken as the check-in itself. Earlier minutes stay as they are, and are refused.
    /// </summary>
    private static DateTimeOffset InCheckInMinute(DateTimeOffset releasedAt, DateTimeOffset? checkedInAt) =>
        checkedInAt is { } arrived && releasedAt < arrived && releasedAt.UtcTicks / TimeSpan.TicksPerMinute == arrived.UtcTicks / TimeSpan.TicksPerMinute
            ? arrived
            : releasedAt;

    private static List<(int Index, ProcedureResult Result)> ParseResults(IReadOnlyList<ProcedureResultInput> input, FieldErrors errors)
    {
        var items = new List<(int, ProcedureResult)>();
        var seen = new HashSet<int>();
        for (var index = 0; index < input.Count; index++)
        {
            var item = input[index];
            if (item.Id is not > 0 || !seen.Add(item.Id.Value))
            {
                errors.Add(ResultsFields.Procedure(index, "id"), item.Id is > 0 ? ProcedureTwice : ProcedureUnknown);
                continue;
            }

            var code = MedicalRequestText.Normalize(item.ResultCode);
            if (code is null || code.Length > ResultCode.CodeMaxLength)
            {
                errors.Add(ResultsFields.Procedure(index, "resultCode"), code is null ? ResultRequired : ResultUnavailable);
                continue;
            }

            if (ParseEnum<ResultStatus>(item.ResultStatus, ResultsFields.Procedure(index, "resultStatus"), ResultStatusUnknown, errors) is not { } status)
            {
                continue;
            }

            items.Add((index, new ProcedureResult(item.Id.Value, code, status)));
        }

        return items;
    }

    private static List<int> ParseDocuments(IReadOnlyList<int>? ids, FieldErrors errors)
    {
        if (ids is not { Count: > 0 })
        {
            errors.Add(ResultsFields.DocumentIds, DocumentsRequired);
            return [];
        }

        if (ids.Any(id => id <= 0) || ids.Distinct().Count() != ids.Count)
        {
            errors.Add(ResultsFields.DocumentIds, ids.Any(id => id <= 0) ? DocumentsRequired : DocumentTwice);
        }

        return ids.ToList();
    }

    private static OutboxEvent Event(ResultsState state, ResultsRecord record) =>
        new MedicalClearanceRecordedEvent(state.Id, state.ClientId, record.RecordedBy, record.RecordedAt).ToOutbox();

    /// <summary>The checks before any field: the key, a signed-in user, the permission. Null when they pass.</summary>
    private ResultsCommandResult? Start(string? idempotencyKey)
    {
        if (!Guid.TryParseExact(idempotencyKey?.Trim(), "D", out var key) || key == Guid.Empty)
        {
            var keyErrors = new FieldErrors();
            keyErrors.Add(ResultsFields.IdempotencyKey, RequestSchedulingService.IdempotencyKeyRequired);
            return new ResultsCommandResult(ResultsOutcome.Invalid, Errors: keyErrors.ToDictionary(), Code: SchedulingCodes.IdempotencyKey);
        }

        if (currentUser.UserId is null)
        {
            return new ResultsCommandResult(ResultsOutcome.NotFound);
        }

        return permissions.Has(Permissions.MedicalRequestsRecordResults) ? null : new ResultsCommandResult(ResultsOutcome.Forbidden);
    }

    /// <summary>A key already used on the request: the same answer for the same command, a conflict otherwise.</summary>
    private static async Task<ResultsCommandResult?> Replay(IRequestResultsSession session, Guid key, KeyUse command, CancellationToken cancellationToken)
    {
        if (await session.KeyUseAsync(key, cancellationToken) is not { } used)
        {
            return null;
        }

        return used == command
            ? new ResultsCommandResult(ResultsOutcome.Replayed, new DecisionResult(session.State.Id, MedicalRequestStage.ForReview, session.State.Version))
            : new ResultsCommandResult(ResultsOutcome.KeyReused, Code: SchedulingCodes.IdempotencyKeyReused);
    }

    private static ResultsCommandResult Invalid(FieldErrors errors) => new(ResultsOutcome.Invalid, Errors: errors.ToDictionary());
}
