using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The answer of a draft endpoint for a request that is no longer a draft (section 14.12). For the caller's own
/// submitted request it is 409 <c>not-a-draft</c> with <c>request: { id, status }</c>, so the wizard can open the
/// request's submitted page; for anything else it stays the endpoint's own 404.
/// </summary>
internal static class DraftProblems
{
    public const string NotADraftTitle = "Not a draft";
    public const string NotADraftDetail = "This request has already been submitted, so it can no longer be changed as a draft.";

    public static ObjectResult NotADraft(ControllerBase controller, SubmittedRequestReference? submitted = null)
    {
        var problem = controller.ProblemDetailsFactory.CreateProblemDetails(
            controller.HttpContext, StatusCodes.Status409Conflict, NotADraftTitle, detail: NotADraftDetail);
        problem.Extensions["code"] = MedicalRequestsController.NotADraftCode;
        if (submitted is not null)
        {
            // Not "status": that is the problem's own HTTP status.
            problem.Extensions["request"] = submitted;
        }

        return new ObjectResult(problem) { StatusCode = StatusCodes.Status409Conflict, ContentTypes = { "application/problem+json" } };
    }

    /// <summary>409 for the caller's own submitted request, otherwise <paramref name="notFound"/>.</summary>
    public static async Task<ActionResult> MissingDraftAsync(
        ControllerBase controller, ISubmittedRequests submitted, int id, Func<ObjectResult> notFound, CancellationToken cancellationToken) =>
        await submitted.FindAsync(id, cancellationToken) is { } request ? NotADraft(controller, request) : notFound();
}
