using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Approvals queue (medical-request-actions.md, Part 3, section 20). The services decide every rule; this controller
/// answers and logs:
/// <list type="bullet">
/// <item>A page is written to the access log before it is sent, with the crew members on it and never the search text.
/// Tiles and filter choices name nobody and aren't logged.</item>
/// <item>A request outside the user's scope answers 404, like one that doesn't exist.</item>
/// <item>Each bulk item is audited by its own decision; the action adds one entry with its counts.</item>
/// </list>
/// </summary>
[ApiController]
[Route("api")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class ApprovalsQueueController(
    IApprovalWorklistQueries worklist,
    IApprovalsDashboard dashboard,
    IApprovalSummaries summaries,
    IBulkDecisions bulk,
    IRequestViewHistory viewHistory,
    IAccessLog accessLog,
    ILogger<ApprovalsQueueController> logger) : ControllerBase
{
    /// <summary>
    /// One page of the queue; every parameter is optional. <c>tab=pending|approved|rejected|escalated|all</c>;
    /// <c>priority=critical|urgent|standard|urgent-or-critical</c>; <c>sort=priority|due|submitted|decided</c>, where the tab
    /// allows it. <c>from</c> and <c>to</c> are days of the decision in Approved and Rejected, else of the submission.
    /// </summary>
    [HttpGet("approvals/queue")]
    [RequirePermission(Permissions.MedicalRequestsViewApprovalsQueue)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApprovalsListView>> Queue(
        [FromQuery] string? tab,
        [FromQuery] string? q,
        [FromQuery] int? department,
        [FromQuery] int? serviceType,
        [FromQuery] string? priority,
        [FromQuery] int? clinicId,
        [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var answer = await worklist.ListAsync(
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
                Sort = sort,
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

    /// <summary>The filters' choices, from the requests the user can open.</summary>
    [HttpGet("approvals/queue/filters")]
    [RequirePermission(Permissions.MedicalRequestsViewApprovalsQueue)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApprovalsFilterOptionsView>> Filters(CancellationToken cancellationToken) =>
        await worklist.FilterOptionsAsync(cancellationToken) is { } view ? Ok(view) : Unauthorized();

    /// <summary>The tiles (decision 10), kept for a minute per user; <c>fresh</c> counts them now. A figure without data is null.</summary>
    [HttpGet("approvals/dashboard")]
    [RequirePermission(Permissions.MedicalRequestsViewApprovalsQueue)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApprovalsDashboardView>> Dashboard(CancellationToken cancellationToken, [FromQuery] bool fresh = false) =>
        await dashboard.GetAsync(fresh, cancellationToken) is { } view ? Ok(view) : Unauthorized();

    /// <summary>
    /// Approves or rejects up to 25 new requests, each as its own decision. Needs the <c>Idempotency-Key</c> header; the
    /// same key finds the decisions already made. Always 200 when the action itself is valid: every item has its result.
    /// </summary>
    [HttpPost("approvals/bulk")]
    [RequirePermission(Permissions.MedicalRequestsApprove)]
    [RequirePermission(Permissions.MedicalRequestsBulkApprove)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<BulkDecisionView>> Bulk(
        BulkDecisionInput? request,
        [FromHeader(Name = SubmissionController.IdempotencyKeyHeader)] string? idempotencyKey)
    {
        var input = request ?? new BulkDecisionInput(null, null, null);

        // Once started it runs to its end (25 items at most), so the caller going away can't leave it half told.
        var answer = await bulk.DecideAsync(input, idempotencyKey, CancellationToken.None);
        if (answer.View is not { } view)
        {
            return Validation(answer.Errors ?? new Dictionary<string, string[]>(), answer.Code);
        }

        // The decisions are made and audited, so failing to log can't hide their results.
        foreach (var item in view.Results)
        {
            if (item.Error is { } error)
            {
                logger.LogError(error, "A bulk decision failed for one request.");
            }

            if (ClosedRequestRefusals.EntryFor(item.RequestId, $"bulk {input.Action}", item.Closed ? ClosedRequests.Code : null) is { } closed)
            {
                await TryRecordAsync(closed);
            }
            else if (item.Refusal is { } refusal)
            {
                await TryRecordAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: refusal));
            }
        }

        await TryRecordAsync(new AccessEntry(AccessEvents.ApprovalsBulkDecided, Detail: answer.Detail));
        return Ok(view);
    }

    /// <summary>
    /// The Approval Summary: the checklist, and the decision it suggests. Only for someone who could decide the request now:
    /// 403 <c>own-request</c> for its submitter, 409 <c>not-pending-approval</c> once decided.
    /// </summary>
    [HttpGet("medical-requests/{id:int}/approval/summary")]
    [RequirePermission(Permissions.MedicalRequestsApprove)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApprovalSummaryView>> Summary(int id, CancellationToken cancellationToken)
    {
        var answer = await summaries.GetAsync(id, cancellationToken);
        switch (answer.Outcome)
        {
            case ApprovalSummaryOutcome.Found:
                await RecordViewAsync(id, answer.CrewMemberId!.Value, "approval summary", cancellationToken);
                return Ok(answer.View);
            case ApprovalSummaryOutcome.NotFound:
                return RequestNotFound();
            case ApprovalSummaryOutcome.NotForViewer when answer.Code == DecisionCodes.NotPendingApproval:
                return Coded(StatusCodes.Status409Conflict, "Not pending approval", "This request is no longer pending approval. Reload it to see its status.", answer.Code);
            case ApprovalSummaryOutcome.NotForViewer:
                await TryRecordAsync(new AccessEntry(
                    AccessEvents.AccessDenied, Detail: string.Create(CultureInfo.InvariantCulture, $"request {id}: approval summary refused, {answer.Code}")));
                return Coded(StatusCodes.Status403Forbidden, "Your own request", "You submitted this request, so someone else must approve or reject it.", answer.Code);
            default:
                throw new InvalidOperationException($"Unexpected outcome {answer.Outcome}.");
        }
    }

    /// <summary>The preview's Approval Info: status, time left, who can approve, the decision, and what the user may do.</summary>
    [HttpGet("medical-requests/{id:int}/approval")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApprovalInfoView>> Info(int id, CancellationToken cancellationToken)
    {
        if (await summaries.InfoAsync(id, cancellationToken) is not { } answer)
        {
            return RequestNotFound();
        }

        await RecordViewAsync(id, answer.CrewMemberId, "approval info", cancellationToken);
        return Ok(answer.View);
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

    /// <summary>For what is already decided or refused: failing to log it must not turn the answer into a 500.</summary>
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

    private ObjectResult RequestNotFound() =>
        Problem(title: "Request not found", detail: "This request is not available.", statusCode: StatusCodes.Status404NotFound);

    private ObjectResult Coded(int status, string title, string detail, string? code)
    {
        var problem = ProblemDetailsFactory.CreateProblemDetails(HttpContext, status, title, detail: detail);
        problem.Extensions["code"] = code;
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
