using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The approval decision (docs/architecture/medical-request-detail.md, section 9.3): approve or reject a request
/// pending approval. Visibility follows decision 8 (anyone else gets 404). A decision is audited in its transaction
/// (change history); the submitter's refused attempt is written to the access log as <c>access.denied</c>, on its own,
/// so a rollback can't lose it. A missing permission is refused and logged by the filter.
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
[RequirePermission(Permissions.MedicalRequestsApprove)]
public sealed class RequestDecisionController(
    IRequestDecisions decisions,
    IAccessLog accessLog,
    ILogger<RequestDecisionController> logger) : ControllerBase
{
    /// <summary>
    /// Approves the request. Needs the <c>Idempotency-Key</c> header; the same key answers the same decision again
    /// with <c>Idempotent-Replayed: true</c>.
    /// </summary>
    [HttpPost("{id:int}/approve")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> Approve(
        int id,
        ApproveInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(id, "approve", await decisions.ApproveAsync(id, request ?? new ApproveInput(null, null), idempotencyKey, cancellationToken), cancellationToken);

    /// <summary>Rejects the request with a reason (no medical details: it is kept in the append-only history).</summary>
    [HttpPost("{id:int}/reject")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> Reject(
        int id,
        RejectInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(id, "reject", await decisions.RejectAsync(id, request ?? new RejectInput(null, null), idempotencyKey, cancellationToken), cancellationToken);

    private async Task<ActionResult<DecisionResult>> AnswerAsync(int id, string command, DecideResult result, CancellationToken cancellationToken)
    {
        if (ClosedRequestRefusals.EntryFor(id, command, result.Code) is { } closed)
        {
            await RecordRefusalAsync(closed, cancellationToken);
        }
        else if (result.Refusal is { } refusal)
        {
            await RecordRefusalAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: refusal), cancellationToken);
        }

        switch (result.Outcome)
        {
            case DecideOutcome.Decided:
                return Ok(result.Result);
            case DecideOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Result);
            case DecideOutcome.Invalid:
                return Validation(result);
            case DecideOutcome.NotFound:
                return Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);
            case DecideOutcome.Forbidden:
                return Problem(title: "Forbidden", detail: "You can't approve or reject requests.", statusCode: StatusCodes.Status403Forbidden);
            case DecideOutcome.OwnRequest:
                return Coded(StatusCodes.Status403Forbidden, "Your own request", "You submitted this request, so someone else must approve or reject it.", result);
            case DecideOutcome.NotPendingApproval:
                var problem = Coded(StatusCodes.Status409Conflict, "Not pending approval", "This request is no longer pending approval. Reload it to see its status.", result);
                ((ProblemDetails)problem.Value!).Extensions["status"] = result.Status?.ToString();
                if (result.Earlier is { } earlier)
                {
                    // X-17: "Already decided by {name}".
                    ((ProblemDetails)problem.Value!).Extensions["decidedBy"] = earlier.DecidedByName;
                    ((ProblemDetails)problem.Value!).Extensions["decidedAt"] = earlier.At;
                }

                return problem;
            case DecideOutcome.StaleVersion:
                return Coded(StatusCodes.Status409Conflict, "Request changed", "This request was changed since you opened it. Reload it and try again.", result);
            case DecideOutcome.ClarificationOpen:
                return Coded(StatusCodes.Status409Conflict, "Clarification open", "A clarification about this request is waiting for an answer. Decide after it is answered, or withdraw it.", result);
            case DecideOutcome.KeyReused:
                return Coded(StatusCodes.Status409Conflict, "Key already used", "This Idempotency-Key was already used for the other decision.", result);
            case DecideOutcome.DocumentsNotVerified:
                // D4: document types and states only; never file names.
                var unverified = Coded(
                    StatusCodes.Status409Conflict, "Documents not verified", "Every required document must be verified before the request is approved.", result);
                ((ProblemDetails)unverified.Value!).Extensions["missing"] = result.Missing;
                return unverified;
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    /// <summary>The refusal is already the answer; failing to log it must not turn it into a 500. Logged without the detail's ids.</summary>
    private async Task RecordRefusalAsync(AccessEntry entry, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(entry, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused approval decision in the access log.");
        }
    }

    private ObjectResult Coded(int status, string title, string detail, DecideResult result)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        problem.Extensions["code"] = result.Code;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private ObjectResult Validation(DecideResult result)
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
