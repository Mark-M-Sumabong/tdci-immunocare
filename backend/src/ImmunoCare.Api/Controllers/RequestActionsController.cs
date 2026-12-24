using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Cancel (docs/architecture/medical-request-actions.md, section 3). Visibility follows decision 8 (anyone
/// else gets 404). A change is audited in its transaction (status history and change history); a refused
/// attempt is written to the access log on its own (<c>access.denied</c> or <c>closed-change-refused</c>), so a rollback
/// can't lose it. A missing permission is refused and logged by the filter.
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class RequestActionsController(
    IRequestActions actions,
    IAccessLog accessLog,
    ILogger<RequestActionsController> logger) : ControllerBase
{
    /// <summary>The reasons the Cancel dialog offers, in display order. Whether the viewer may cancel is the command's check.</summary>
    [HttpGet("{id:int}/cancel-reasons")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<CancelReasonView>>> CancelReasons(int id, CancellationToken cancellationToken) =>
        await actions.CancelReasonsAsync(id, cancellationToken) is { } reasons ? Ok(reasons) : RequestNotFound();

    /// <summary>
    /// Cancels the request (C1–C4). Needs the <c>Idempotency-Key</c> header; the same key answers the same again with
    /// <c>Idempotent-Replayed: true</c>. The creator (with <c>medical-requests.create</c>) or an approver may cancel.
    /// </summary>
    [HttpPost("{id:int}/cancel")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> Cancel(
        int id,
        CancelInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await actions.CancelAsync(id, request ?? new CancelInput(null, null, null), idempotencyKey, cancellationToken);
        return await AnswerAsync(id, result, cancellationToken);
    }

    private async Task<ActionResult> AnswerAsync(int id, RequestActionResult result, CancellationToken cancellationToken)
    {
        if (ClosedRequestRefusals.EntryFor(id, "cancel", result.Code) is { } closed)
        {
            await RecordRefusalAsync(closed, cancellationToken);
        }
        else if (result.Refusal is { } refusal)
        {
            await RecordRefusalAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: refusal), cancellationToken);
        }

        switch (result.Outcome)
        {
            case ActionOutcome.Done:
                return Ok(result.Result);
            case ActionOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Result);
            case ActionOutcome.Invalid:
                return Validation(result);
            case ActionOutcome.NotFound:
                return RequestNotFound();
            case ActionOutcome.Forbidden:
                return Problem(
                    title: "Forbidden",
                    detail: "Only the person who raised this request or an approver can cancel it.",
                    statusCode: StatusCodes.Status403Forbidden);
            case ActionOutcome.WrongStatus:
                var problem = Coded(
                    StatusCodes.Status409Conflict,
                    result.Code == ClosedRequests.Code ? "Request closed" : "Not allowed now",
                    "This request can no longer be cancelled. Reload it to see its status.",
                    result.Code);
                ((ProblemDetails)problem.Value!).Extensions["status"] = result.Status?.ToString();
                return problem;
            case ActionOutcome.StaleVersion:
                return Coded(StatusCodes.Status409Conflict, "Request changed", "This request was changed since you opened it. Reload it and try again.", result.Code);
            case ActionOutcome.KeyReused:
                return Coded(StatusCodes.Status409Conflict, "Key already used", "This Idempotency-Key was already used for another change.", result.Code);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    private ObjectResult RequestNotFound() =>
        Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);

    /// <summary>The refusal is already the answer; failing to log it must not turn it into a 500. Logged without the detail's ids.</summary>
    private async Task RecordRefusalAsync(AccessEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(entry, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused cancel in the access log.");
        }
    }

    private ObjectResult Coded(int status, string title, string detail, string? code)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private ObjectResult Validation(RequestActionResult result)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in result.Errors ?? new Dictionary<string, string[]>())
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, StatusCodes.Status400BadRequest);
        if (result.Code is { } code)
        {
            problem.Extensions["code"] = code;
        }

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
    }
}
