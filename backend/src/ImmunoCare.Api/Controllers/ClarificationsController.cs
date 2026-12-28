using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>What a clarification command did.</summary>
/// <param name="Id">The clarification.</param>
/// <param name="LooksClinical">The text may hold a medical detail: a warning only.</param>
public sealed record ClarificationSavedView(int Id, bool LooksClinical);

/// <summary>
/// Clarifications about a new request (medical-request-actions.md, Part 3, section 20). The services decide every rule;
/// this controller answers and logs:
/// <list type="bullet">
/// <item>A page is written to the access log before it is sent, with the crew members on it and never the search text;
/// opening a request's rounds or the dialog counts as viewing the request.</item>
/// <item>A request the user can't open answers 404, like one that doesn't exist.</item>
/// <item>What a command does is audited in its transaction; a refusal is written to the access log on its own.</item>
/// </list>
/// The lists need no approvals-queue permission: the people who are asked don't approve.
/// </summary>
[ApiController]
[Route("api")]
[RequirePermission(Permissions.MedicalRequestsView)]
[RequirePermission(Permissions.MedicalRequestsViewCommunication)]
public sealed class ClarificationsController(
    IClarificationQueries queries,
    IClarificationCommands commands,
    IRequestViewHistory viewHistory,
    IAccessLog accessLog,
    ILogger<ClarificationsController> logger) : ControllerBase
{
    private static readonly Dictionary<string, (string Title, string Detail)> Conflicts = new(StringComparer.Ordinal)
    {
        [ClarificationCodes.Open] = ("Clarification open", "A clarification about this request is already waiting for an answer."),
        [ClarificationCodes.Limit] = ("No more clarifications", "This request has had as many clarifications as allowed. Decide it, or escalate it."),
        [ClarificationCodes.NotOpen] = ("Clarification not open", "This clarification was already answered, withdrawn or closed. Reload to see it."),
        [ClarificationCodes.AlreadyDecided] = ("Already decided", "This request was already approved or rejected."),
        [ClarificationCodes.NotPendingApproval] = ("Not pending approval", "This request is no longer pending approval. Reload it to see its status."),
        [ClarificationCodes.StaleVersion] = ("Changed", "This was changed since you opened it. Reload it and try again."),
        [ClosedRequests.Code] = ("Request closed", "This request is closed and can't be changed."),
    };

    // ---- Lists ----

    /// <summary>
    /// One page of a tab: <c>tab=clarification|pending-response|revised</c>. The filters are the queue's; <c>from</c> and
    /// <c>to</c> are days of the submission.
    /// </summary>
    [HttpGet("approvals/clarifications")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ClarificationsListView>> List(
        [FromQuery] string? tab,
        [FromQuery] string? q,
        [FromQuery] int? department,
        [FromQuery] int? serviceType,
        [FromQuery] string? priority,
        [FromQuery] int? clinicId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var answer = await queries.ListAsync(
            new ApprovalsListInput
            {
                Tab = tab,
                Q = q,
                Department = department,
                ServiceType = serviceType,
                Priority = priority,
                ClinicId = clinicId,
                From = from,
                To = to,
                Page = page,
                PageSize = pageSize,
            },
            cancellationToken);
        if (answer.View is not { } view)
        {
            return answer.Errors is { } errors ? Validation(errors, null) : Unauthorized();
        }

        // Fail closed, as every request list: no names are sent without a record of whose.
        var crew = answer.CrewMemberIds ?? [];
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.RequestsListed,
                SubjectType: crew.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: crew.Count > 0 ? crew : null,
                Detail: answer.Detail),
            cancellationToken);
        return Ok(view);
    }

    /// <summary>The three figures (decision 10), kept for a minute per user; <c>fresh</c> counts them now. A figure without data is null.</summary>
    [HttpGet("approvals/clarifications/dashboard")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ClarificationsDashboardView>> Dashboard(CancellationToken cancellationToken, [FromQuery] bool fresh = false) =>
        await queries.DashboardAsync(fresh, cancellationToken) is { } view ? Ok(view) : Unauthorized();

    // ---- One request ----

    /// <summary>The request's rounds, what changed in each, and whether the user may ask another question. Not the texts: they are in the conversation.</summary>
    [HttpGet("medical-requests/{id:int}/clarifications")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<RequestClarificationsView>> OfRequest(int id, CancellationToken cancellationToken)
    {
        if (await queries.OfRequestAsync(id, cancellationToken) is not { } view)
        {
            return RequestNotFound();
        }

        await RecordViewAsync(id, view.CrewMemberId, "clarifications", cancellationToken);
        return Ok(view);
    }

    /// <summary>What the Send Clarification dialog offers: reasons, people, the due time and the user's own draft.</summary>
    [HttpGet("medical-requests/{id:int}/clarifications/options")]
    [RequirePermission(Permissions.MedicalRequestsApprove)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClarificationOptionsView>> Options(int id, CancellationToken cancellationToken)
    {
        var answer = await queries.OptionsAsync(id, cancellationToken);
        if (answer.Value is not { } view)
        {
            return answer.MissingPermission is { } missing ? await RefusedAsync(missing) : RequestNotFound();
        }

        await RecordViewAsync(id, view.CrewMemberId, "clarification dialog", cancellationToken);
        return Ok(view);
    }

    /// <summary>The suggested text for a reason: fixed wording with the request's own details, nothing clinical.</summary>
    [HttpGet("medical-requests/{id:int}/clarifications/template")]
    [RequirePermission(Permissions.MedicalRequestsApprove)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClarificationTemplateView>> Template(int id, [FromQuery] string? reason, CancellationToken cancellationToken)
    {
        var answer = await queries.TemplateAsync(id, reason, cancellationToken);
        return answer switch
        {
            { Value: { } view } => Ok(view),
            { Errors: { } errors } => Validation(errors, null),
            { MissingPermission: { } missing } => await RefusedAsync(missing),
            _ => RequestNotFound(),
        };
    }

    // ---- Asking ----

    /// <summary>Saves the user's one draft for the request; it may be incomplete. Only they see it.</summary>
    [HttpPut("medical-requests/{id:int}/clarifications/draft")]
    [RequirePermission(Permissions.MedicalRequestsApprove)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClarificationSavedView>> SaveDraft(int id, ClarificationDraftInput? request, CancellationToken cancellationToken) =>
        await AnswerAsync(
            id, "save a clarification draft", await commands.SaveDraftAsync(id, request ?? new ClarificationDraftInput(null, null, null, null, null), cancellationToken));

    /// <summary>Deletes the user's draft; 204 as well when there is none.</summary>
    [HttpDelete("medical-requests/{id:int}/clarifications/draft")]
    [RequirePermission(Permissions.MedicalRequestsApprove)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DiscardDraft(int id, CancellationToken cancellationToken)
    {
        var result = await commands.DiscardDraftAsync(id, cancellationToken);
        return result.Outcome == ClarificationOutcome.Done ? NoContent() : (await AnswerAsync(id, "discard a clarification draft", result)).Result!;
    }

    /// <summary>
    /// Asks. Needs the <c>Idempotency-Key</c> header and the request's version; the same key answers the same clarification
    /// again with <c>Idempotent-Replayed: true</c>. <c>crewUpdate</c> also needs <c>medical-requests.send-external-update</c>.
    /// </summary>
    [HttpPost("medical-requests/{id:int}/clarifications")]
    [RequirePermission(Permissions.MedicalRequestsApprove)]
    [ProducesResponseType(StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClarificationSavedView>> Send(
        int id,
        SendClarificationInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "request a clarification",
            await commands.SendAsync(id, request ?? new SendClarificationInput(null, null, null, null, null, null), idempotencyKey, cancellationToken),
            created: true);

    /// <summary>Answers, as the requester or someone it was sent to. The message is optional when the request was revised since.</summary>
    [HttpPost("medical-requests/{id:int}/clarifications/{clarificationId:int}/respond")]
    [RequirePermission(Permissions.MedicalRequestsRespondClarification)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClarificationSavedView>> Respond(
        int id,
        int clarificationId,
        RespondClarificationInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "answer a clarification",
            await commands.RespondAsync(id, clarificationId, request ?? new RespondClarificationInput(null, null, null), idempotencyKey, cancellationToken));

    /// <summary>Takes an unanswered question back; anyone who could decide the request may.</summary>
    [HttpPost("medical-requests/{id:int}/clarifications/{clarificationId:int}/withdraw")]
    [RequirePermission(Permissions.MedicalRequestsApprove)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ClarificationSavedView>> Withdraw(
        int id,
        int clarificationId,
        WithdrawClarificationInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey,
        CancellationToken cancellationToken) =>
        await AnswerAsync(
            id,
            "withdraw a clarification",
            await commands.WithdrawAsync(id, clarificationId, request ?? new WithdrawClarificationInput(null), idempotencyKey, cancellationToken));

    // ---- Answers ----

    private async Task<ActionResult<ClarificationSavedView>> AnswerAsync(int id, string command, ClarificationResult result, bool created = false)
    {
        switch (result.Outcome)
        {
            case ClarificationOutcome.Done:
            case ClarificationOutcome.Replayed:
                if (result.Outcome == ClarificationOutcome.Replayed)
                {
                    Response.Headers[SubmissionController.ReplayedHeader] = "true";
                }

                var view = new ClarificationSavedView(result.Id!.Value, result.LooksClinical);
                return created && result.Outcome == ClarificationOutcome.Done ? StatusCode(StatusCodes.Status201Created, view) : Ok(view);
            case ClarificationOutcome.Invalid:
                return Validation(result.Errors ?? new Dictionary<string, string[]>(), result.Code);
            case ClarificationOutcome.NotFound:
                return RequestNotFound();
            case ClarificationOutcome.Refused:
                return await RefusedAsync(result.MissingPermission!);
            case ClarificationOutcome.NotAllowed:
                await TryRecordAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: result.Refusal));
                return result.Code == ClarificationCodes.OwnRequest
                    ? Coded(StatusCodes.Status403Forbidden, "Your own request", "You submitted this request, so someone else must review it.", result)
                    : Coded(StatusCodes.Status403Forbidden, "Not sent to you", "Only the requester or someone this clarification was sent to can answer it.", result);
            case ClarificationOutcome.Conflict:
                if (ClosedRequestRefusals.EntryFor(id, command, result.Code) is { } closed)
                {
                    await TryRecordAsync(closed);
                }

                var (title, detail) = Conflicts.GetValueOrDefault(result.Code ?? string.Empty, ("Conflict", "This can't be done now. Reload and try again."));
                return Coded(StatusCodes.Status409Conflict, title, detail, result);
            default:
                throw new InvalidOperationException($"Unexpected outcome {result.Outcome}.");
        }
    }

    /// <summary>Counts as a view, unless the user viewed the request in the last 30 minutes. Fail closed.</summary>
    private async Task RecordViewAsync(int id, int crewMemberId, string part, CancellationToken cancellationToken)
    {
        if (!await viewHistory.ViewedRecentlyAsync(id, RequestDetailController.ViewAuditWindow, cancellationToken))
        {
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.MedicalRequestViewed,
                    SubjectType: SubjectTypes.CrewMember,
                    SubjectIds: [crewMemberId],
                    Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: {part}")),
                cancellationToken);
        }
    }

    /// <summary>The refusal is already the answer; failing to log it must not turn it into a 500.</summary>
    private async Task TryRecordAsync(AccessEntry entry)
    {
        try
        {
            await accessLog.RecordAsync(entry, CancellationToken.None);
        }
        catch (Exception e)
        {
            logger.LogError(e, "Could not record {Event} in the access log.", entry.Event);
        }
    }

    private async Task<ObjectResult> RefusedAsync(string missingPermission)
    {
        await TryRecordAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: $"{Request.Method} {Request.Path}: missing permission {missingPermission}"));
        return Problem(title: "Forbidden", detail: "You don't have permission to do this.", statusCode: StatusCodes.Status403Forbidden);
    }

    private ObjectResult RequestNotFound() =>
        Problem(title: "Not found", detail: "This request or clarification is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult Coded(int status, string title, string detail, ClarificationResult result)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        problem.Extensions["code"] = result.Code;
        if (result.Decision is { } decision)
        {
            // "Already decided by {name}".
            problem.Extensions["decidedBy"] = decision.DecidedByName;
            problem.Extensions["decidedAt"] = decision.At;
        }

        if (result.SuggestEscalation)
        {
            problem.Extensions["suggestEscalation"] = true;
        }

        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    private ObjectResult Validation(IReadOnlyDictionary<string, string[]> errors, string? code)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors)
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
}
