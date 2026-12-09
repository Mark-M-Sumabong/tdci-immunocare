using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Finalize &amp; Release (docs/architecture/medical-request-detail.md, section 13.3): move a Results &amp; Clearance
/// request to Completed, and the dialog's options. Visibility follows decision 8 (anyone else gets 404). A missing
/// <c>medical-requests.finalize</c> permission is refused and logged by the filter; the outcome access the command also
/// needs (F8) is checked by the service.
/// <list type="bullet">
/// <item>Finalizing is audited in its transaction (status history, crew clearance row, outbox, change history).</item>
/// <item>A refusal by a rule (wrong status, Pending, missing final documents) is written to the access log as
/// <c>finalize-refused</c>, and a closed request as <c>closed-change-refused</c>, after the transaction, so a rollback
/// can't lose it; ids and codes only, never a result or a name.</item>
/// <item>Request bodies are never logged.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
[RequirePermission(Permissions.MedicalRequestsFinalize)]
public sealed class FinalizationController(
    IRequestFinalization finalization,
    IAccessLog accessLog,
    ILogger<FinalizationController> logger) : ControllerBase
{
    private const string Command = "finalize";

    /// <summary>
    /// ForReview → Completed for Cleared, Conditionally Cleared and Not Cleared, with an optional closing note and, for
    /// Not Cleared only, a disposition code. Needs the <c>Idempotency-Key</c> header; the same key answers the same
    /// again with <c>Idempotent-Replayed: true</c>.
    /// </summary>
    [HttpPost("{id:int}/finalize")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DecisionResult>> Finalize(
        int id,
        FinalizeInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await finalization.FinalizeAsync(id, request ?? new FinalizeInput(null, null, null), idempotencyKey, cancellationToken);
        await RecordRefusalAsync(id, result, cancellationToken);

        switch (result.Outcome)
        {
            case FinalizeOutcome.Done:
                return Ok(result.Result);
            case FinalizeOutcome.Replayed:
                Response.Headers[SubmissionController.ReplayedHeader] = "true";
                return Ok(result.Result);
            case FinalizeOutcome.Invalid:
                return Validation(result.Errors, result.Code);
            case FinalizeOutcome.NotFound:
                return RequestNotFound();
            case FinalizeOutcome.Forbidden:
                return Problem(title: "Forbidden", detail: "You can't finalize this request.", statusCode: StatusCodes.Status403Forbidden);
            case FinalizeOutcome.WrongStatus:
                var conflict = Coded("Status changed", "This request's status doesn't allow this. Reload it to see its status.", result.Code);
                ((ProblemDetails)conflict.Value!).Extensions["status"] = result.Status?.ToString();
                return conflict;
            case FinalizeOutcome.StaleVersion:
                return Coded("Request changed", "This request was changed since you opened it. Reload it and try again.", result.Code);
            case FinalizeOutcome.KeyReused:
                return Coded("Key already used", "This Idempotency-Key was already used for another change.", result.Code);
            case FinalizeOutcome.ResultsPending:
                return Coded("Clearance pending", "A request pending further evaluation can't be finalized.", result.Code);
            case FinalizeOutcome.DocumentsMissing:
                var missing = Coded("Final documents missing", "Upload the required final documents before finalizing.", result.Code);
                ((ProblemDetails)missing.Value!).Extensions["missing"] = result.Missing ?? [];
                return missing;
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    /// <summary>What the Finalize dialog offers: the required final documents and whether each is met, the disposition reasons and the receiving team.</summary>
    [HttpGet("{id:int}/finalize-options")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<FinalizeOptionsView>> Options(int id, CancellationToken cancellationToken) =>
        await finalization.OptionsAsync(id, cancellationToken) is { } options ? Ok(options) : RequestNotFound();

    /// <summary>
    /// Closed → <c>closed-change-refused</c>; another rule → <c>finalize-refused</c> with its code; no outcome access →
    /// <c>access.denied</c>. Field errors, a stale version and a reused key aren't logged, as for the other commands.
    /// </summary>
    private async Task RecordRefusalAsync(int id, FinalizeCommandResult result, CancellationToken cancellationToken)
    {
        var entry = ClosedRequestRefusals.EntryFor(id, Command, result.Code) ?? result.Outcome switch
        {
            FinalizeOutcome.WrongStatus or FinalizeOutcome.ResultsPending or FinalizeOutcome.DocumentsMissing => new AccessEntry(
                AccessEvents.FinalizeRefused,
                Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: {Command} refused, {result.Code}")),
            FinalizeOutcome.Forbidden => new AccessEntry(
                AccessEvents.AccessDenied,
                Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: {Command} refused, no outcome access")),
            _ => null,
        };

        if (entry is null)
        {
            return;
        }

        // The answer is already decided; failing to log must not turn it into a 500. Logged without the detail.
        try
        {
            await accessLog.RecordAsync(entry, cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused finalization in the access log.");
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
