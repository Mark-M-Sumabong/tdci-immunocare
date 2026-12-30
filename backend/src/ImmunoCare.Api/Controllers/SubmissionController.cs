using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Create Medical Request Step 5, Submit Request &amp; Confirmation (docs/architecture/medical-request-draft.md, section
/// 14.12): the submission and the confirmation page's data. The caller's own requests only. The submission's success
/// is audited in its transaction (change history); a refused attempt is written to the access log afterwards, on its
/// own, so a rollback can't lose it.
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class SubmissionController(
    ISubmitMedicalRequests submissions,
    ISubmissionConfirmations confirmations,
    IAccessLog accessLog,
    ILogger<SubmissionController> logger) : ControllerBase
{
    public const string IdempotencyKeyHeader = "Idempotency-Key";
    public const string ReplayedHeader = "Idempotent-Replayed";

    /// <summary>
    /// Submits the caller's own draft (section 14.5). Needs the <c>Idempotency-Key</c> header; the same key answers the
    /// first success again with <c>Idempotent-Replayed: true</c>.
    /// </summary>
    [HttpPost("drafts/{id:int}/submit")]
    [RequirePermission(Permissions.MedicalRequestsCreate)]
    [RequirePermission(Permissions.MedicalRequestsSubmit)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SubmissionResult>> Submit(
        int id,
        SubmitInput? request,
        [FromHeader(Name = IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken)
    {
        var result = await submissions.SubmitAsync(id, request ?? new SubmitInput(null, null), idempotencyKey, cancellationToken);
        if (result.Refusal is { } refusal)
        {
            await RecordRefusalAsync(refusal, cancellationToken);
        }

        switch (result.Outcome)
        {
            case SubmitOutcome.Submitted:
                return Ok(result.Submitted);
            case SubmitOutcome.Replayed:
                Response.Headers[ReplayedHeader] = "true";
                return Ok(result.Submitted);
            case SubmitOutcome.Invalid:
            case SubmitOutcome.NotReady:
                return Validation(StatusCodes.Status400BadRequest, result);
            case SubmitOutcome.SlotTaken:
            case SubmitOutcome.Duplicate:
                return Validation(StatusCodes.Status409Conflict, result);
            case SubmitOutcome.NotFound:
                return Problem(title: "Draft not found", detail: "This draft is not available.", statusCode: StatusCodes.Status404NotFound);
            case SubmitOutcome.StaleVersion:
                var problem = ProblemDetailsFactory.CreateProblemDetails(
                    HttpContext,
                    StatusCodes.Status409Conflict,
                    "Draft changed",
                    detail: "This draft was changed since you opened it. Reload it to see the latest version.");
                problem.Extensions["code"] = MedicalRequestsController.StaleVersionCode;
                return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
            case SubmitOutcome.NotADraft:
                return DraftProblems.NotADraft(this);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    /// <summary>
    /// The confirmation page of the caller's own submitted request. A draft, or anyone else's request, is 404. Logged
    /// before anything is returned (fail closed), with the crew member as subject.
    /// </summary>
    [HttpGet("{id:int}/confirmation")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<SubmissionConfirmationView>> Confirmation(int id, CancellationToken cancellationToken)
    {
        var view = await confirmations.GetAsync(id, cancellationToken);
        if (view is null)
        {
            return Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);
        }

        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.MedicalRequestViewed,
                SubjectType: SubjectTypes.CrewMember,
                SubjectIds: [view.CrewMember.Id],
                Detail: string.Create(CultureInfo.InvariantCulture, $"request {view.Id}: confirmation")),
            cancellationToken);
        return Ok(view);
    }

    /// <summary>
    /// The refusal is already the answer; failing to log it must not turn it into a 500 (nothing was saved or shown).
    /// The failure itself is logged without the detail's ids.
    /// </summary>
    private async Task RecordRefusalAsync(string detail, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(new AccessEntry(AccessEvents.SubmitRefused, Detail: detail), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused submission in the access log.");
        }
    }

    /// <summary>A validation problem with <c>errors</c>, the <c>code</c> and, when checked, the <c>readiness</c> or <c>duplicates</c>.</summary>
    private ObjectResult Validation(int status, SubmitResult result)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in result.Errors ?? new Dictionary<string, string[]>())
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        var problem = ProblemDetailsFactory.CreateValidationProblemDetails(HttpContext, modelState, status);
        if (result.Code is { } code)
        {
            problem.Extensions["code"] = code;
        }

        if (result.Readiness is { } readiness)
        {
            problem.Extensions["readiness"] = readiness;
        }

        if (result.Duplicates is { } duplicates)
        {
            problem.Extensions["duplicates"] = duplicates;
        }

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }
}
