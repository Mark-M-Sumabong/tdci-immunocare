using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Results &amp; Clearance stage (docs/architecture/medical-request-detail.md, section 12.3): record the results
/// and the clearance, correct them, and the dialog's options. Visibility follows decision 8 (anyone else gets 404). A
/// missing permission is refused and logged by the filter.
/// <list type="bullet">
/// <item>A recording or correction is audited in its transaction (status history, results history, outbox, change
/// history). A refusal by a rule (wrong status, unfinished tests) is written to the access log on its own, after the
/// transaction, so a rollback can't lose it; ids and codes only, never a result.</item>
/// <item>Request bodies are never logged: they carry health data.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class ResultsController(
    IRequestResults results,
    IAccessLog accessLog,
    ILogger<ResultsController> logger) : ControllerBase
{
    /// <summary>
    /// InProgress → ForReview once every test is finished: each completed test's result, the medical result, the
    /// clearance, its details and the final documents. Needs the <c>Idempotency-Key</c> header; the same key answers
    /// the same again with <c>Idempotent-Replayed: true</c>.
    /// </summary>
    [HttpPost("{id:int}/results")]
    [RequirePermission(Permissions.MedicalRequestsRecordResults)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> Record(
        int id,
        ResultsInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "results",
            await results.RecordAsync(id, request ?? new ResultsInput(null, null, null, null, null, null, null, null), idempotencyKey, cancellationToken),
            cancellationToken);

    /// <summary>
    /// Corrects recorded results while in Results &amp; Clearance (R7): only the fields that change, with a reason
    /// code. The status and the SLA stop don't move. Same key rules as recording.
    /// </summary>
    [HttpPost("{id:int}/results/corrections")]
    [RequirePermission(Permissions.MedicalRequestsRecordResults)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> Correct(
        int id,
        ResultsCorrectionInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "correction",
            await results.CorrectAsync(
                id, request ?? new ResultsCorrectionInput(null, null, null, null, null, null, null, null, null), idempotencyKey, cancellationToken),
            cancellationToken);

    /// <summary>What the Record Results dialog offers: each test's result codes, the validity rule and the allowed clearances.</summary>
    [HttpGet("{id:int}/result-options")]
    [RequirePermission(Permissions.MedicalRequestsRecordResults)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ResultOptionsView>> Options(int id, CancellationToken cancellationToken) =>
        await results.OptionsAsync(id, cancellationToken) is { } options ? Ok(options) : RequestNotFound();

    /// <summary>
    /// What the Correct Results form starts from (R7): the recorded values with their version, the reasons and the same
    /// options as recording. Only in Results &amp; Clearance with recorded results (409 otherwise). It holds clinical
    /// results, so it also needs clinical access, and each answer is logged as a clinical read before it is sent.
    /// </summary>
    [HttpGet("{id:int}/results/correction-options")]
    [RequirePermission(Permissions.MedicalRequestsRecordResults)]
    [RequirePermission(Permissions.MedicalRequestsViewClinicalDocuments)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<CorrectionOptionsView>> CorrectionOptions(int id, CancellationToken cancellationToken)
    {
        var result = await results.CorrectionOptionsAsync(id, cancellationToken);
        switch (result.Outcome)
        {
            case ResultsOutcome.Done:
                // Fail closed: no clinical results without a record that they were shown. The request only, never a value.
                await accessLog.RecordAsync(
                    new AccessEntry(
                        AccessEvents.ClinicalResultsRead,
                        SubjectType: SubjectTypes.CrewMember,
                        SubjectIds: [result.CrewMemberId],
                        Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: results")),
                    cancellationToken);
                return Ok(result.View);
            case ResultsOutcome.NotFound:
                return RequestNotFound();
            case ResultsOutcome.Forbidden:
                return Problem(title: "Forbidden", detail: "You can't correct results.", statusCode: StatusCodes.Status403Forbidden);
            case ResultsOutcome.WrongStatus:
                return WrongStatus(result.Code, result.Status);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private async Task<ActionResult<DecisionResult>> AnswerAsync(int id, string command, ResultsCommandResult result, CancellationToken cancellationToken)
    {
        if (ClosedRequestRefusals.EntryFor(id, command, result.Code) is { } closed)
        {
            await RecordAsync(closed, cancellationToken);
        }
        else if (result.Outcome is ResultsOutcome.WrongStatus or ResultsOutcome.TestsUnfinished)
        {
            await RecordAsync(
                new AccessEntry(
                    AccessEvents.ResultsRefused,
                    Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: {command} refused, {result.Code}")),
                cancellationToken);
        }

        switch (result.Outcome)
        {
            case ResultsOutcome.Done:
                return Ok(result.Result);
            case ResultsOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Result);
            case ResultsOutcome.Invalid:
                return Validation(result.Errors, result.Code);
            case ResultsOutcome.NotFound:
                return RequestNotFound();
            case ResultsOutcome.Forbidden:
                return Problem(title: "Forbidden", detail: "You can't record results.", statusCode: StatusCodes.Status403Forbidden);
            case ResultsOutcome.WrongStatus:
                return WrongStatus(result.Code, result.Status);
            case ResultsOutcome.TestsUnfinished:
                return Coded("Tests not finished", "Every test must be completed, waived or not required before the results are recorded.", result.Code);
            case ResultsOutcome.StaleVersion:
                return Coded("Request changed", "This request was changed since you opened it. Reload it and try again.", result.Code);
            case ResultsOutcome.KeyReused:
                return Coded("Key already used", "This Idempotency-Key was already used for another change.", result.Code);
            case ResultsOutcome.ProcedureNotOnRequest:
                return Coded("Procedure not on this request", "Reload the request to see its procedures.", result.Code);
            case ResultsOutcome.DocumentNotOnRequest:
                return Coded("Document not on this request", "Reload the request to see its documents.", result.Code);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    /// <summary>The answer is already decided; failing to log must not turn it into a 500. Logged without the detail.</summary>
    private async Task RecordAsync(AccessEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(entry, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused results change in the access log.");
        }
    }

    /// <summary>The 409 for a status that doesn't allow the command, with the current <c>status</c>.</summary>
    private ObjectResult WrongStatus(string? code, MedicalRequestStage? status)
    {
        var conflict = Coded("Status changed", "This request's status doesn't allow this. Reload it to see its status.", code);
        ((ProblemDetails)conflict.Value!).Extensions["status"] = status?.ToString();
        return conflict;
    }

    /// <summary>A 409 problem with the machine-readable <c>code</c>.</summary>
    private ObjectResult Coded(string title, string detail, string? code)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, StatusCodes.Status409Conflict, title, detail: detail);
        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
    }

    private ObjectResult Validation(IReadOnlyDictionary<string, string[]>? errors, string? code)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors ?? new Dictionary<string, string[]>())
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, StatusCodes.Status400BadRequest);
        if (code is not null)
        {
            problem.Extensions["code"] = code;
        }

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
    }

    private ObjectResult RequestNotFound() =>
        Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);
}
