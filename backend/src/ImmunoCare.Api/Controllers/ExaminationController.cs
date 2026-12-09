using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Medical Examination stage (docs/architecture/medical-request-detail.md, section 11.3): record the check-in,
/// record the procedures' progress, and the progress dialog's waive reasons. Visibility follows decision 8 (anyone
/// else gets 404). A missing permission is refused and logged by the filter.
/// <list type="bullet">
/// <item>A check-in or progress update is audited in its transaction (status history or procedure changes, outbox,
/// change history). A check-in refused because the appointment day hasn't come is written to the access log on its
/// own, after the transaction, so a rollback can't lose it; ids and codes only.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class ExaminationController(
    IRequestExamination examination,
    IAccessLog accessLog,
    ILogger<ExaminationController> logger) : ControllerBase
{
    /// <summary>
    /// Scheduled → InProgress, on or after the appointment day. Leave <c>checkedInAt</c> out for now. Needs the
    /// <c>Idempotency-Key</c> header; the same key answers the same again with <c>Idempotent-Replayed: true</c>.
    /// </summary>
    [HttpPost("{id:int}/check-in")]
    [RequirePermission(Permissions.MedicalRequestsTrackExamination)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> CheckIn(
        int id,
        CheckInInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "check-in",
            await examination.CheckInAsync(id, request ?? new CheckInInput(null, null), idempotencyKey, cancellationToken),
            cancellationToken);

    /// <summary>
    /// Records the procedures' progress (stays InProgress). Only the procedures sent change, and only if something
    /// changed; nothing changed answers 200 with the same version. Same key rules as the check-in.
    /// </summary>
    [HttpPost("{id:int}/progress")]
    [RequirePermission(Permissions.MedicalRequestsTrackExamination)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> UpdateProgress(
        int id,
        ProgressInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "progress",
            await examination.UpdateProgressAsync(id, request ?? new ProgressInput(null, null), idempotencyKey, cancellationToken),
            cancellationToken);

    /// <summary>The reasons the progress dialog offers for Waived, in display order.</summary>
    [HttpGet("{id:int}/waive-reasons")]
    [RequirePermission(Permissions.MedicalRequestsTrackExamination)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<WaiveReasonView>>> WaiveReasons(int id, CancellationToken cancellationToken) =>
        await examination.WaiveReasonsAsync(id, cancellationToken) is { } reasons ? Ok(reasons) : RequestNotFound();

    private async Task<ActionResult<DecisionResult>> AnswerAsync(int id, string command, ExaminationResult result, CancellationToken cancellationToken)
    {
        if (ClosedRequestRefusals.EntryFor(id, command, result.Code) is { } closed)
        {
            await RecordAsync(closed, cancellationToken);
        }
        else if (result.Refusal is { } refusal)
        {
            await RecordAsync(new AccessEntry(AccessEvents.ExaminationRefused, Detail: refusal), cancellationToken);
        }

        switch (result.Outcome)
        {
            case ExaminationOutcome.Done:
                return Ok(result.Result);
            case ExaminationOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Result);
            case ExaminationOutcome.Invalid:
                return Validation(result.Errors, result.Code);
            case ExaminationOutcome.NotFound:
                return RequestNotFound();
            case ExaminationOutcome.Forbidden:
                return Problem(title: "Forbidden", detail: "You can't record the examination.", statusCode: StatusCodes.Status403Forbidden);
            case ExaminationOutcome.WrongStatus:
                var conflict = Coded("Status changed", "This request's status doesn't allow this. Reload it to see its status.", result.Code);
                ((ProblemDetails)conflict.Value!).Extensions["status"] = result.Status?.ToString();
                return conflict;
            case ExaminationOutcome.BeforeAppointment:
                return Coded("Before the appointment", "The crew member can be checked in from the appointment day.", result.Code);
            case ExaminationOutcome.StaleVersion:
                return Coded("Request changed", "This request was changed since you opened it. Reload it and try again.", result.Code);
            case ExaminationOutcome.KeyReused:
                return Coded("Key already used", "This Idempotency-Key was already used for another change.", result.Code);
            case ExaminationOutcome.ProcedureNotOnRequest:
                return Coded("Procedure not on this request", "Reload the request to see its procedures.", result.Code);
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
            logger.LogError(e, "Could not record a refused examination change in the access log.");
        }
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
