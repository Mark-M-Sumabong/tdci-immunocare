using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The request lists: My Requests (docs/architecture/medical-request-list.md) and the approvals queue
/// (docs/architecture/medical-request-approvals.md). The lists carry names but no health data (L4); every page shown is
/// written to the access log first, with the crew members on it and never the search text (L8, A7).
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class RequestListController(
    IRequestLists lists,
    IAccessLog accessLog,
    ICurrentPermissions permissions,
    ILogger<RequestListController> logger) : ControllerBase
{
    /// <summary>
    /// One page of a list. Every parameter is optional.
    /// <c>?scope=mine&amp;status=all|drafts|active|completed|closed&amp;sort=updated|requested|target</c>: the caller's requests.
    /// <c>?scope=approvals&amp;priority=all|critical|urgent|standard&amp;sort=priority|waiting|target</c>: requests waiting
    /// for approval that someone else submitted; needs <c>medical-requests.approve</c>, otherwise 403 (A1).
    /// Both take <c>search=&amp;page=1&amp;pageSize=20</c>. <c>team</c> answers 400 until it is built (L9).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RequestListView>> List(
        [FromQuery] string? scope,
        [FromQuery] string? status,
        [FromQuery] string? priority,
        [FromQuery] string? search,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (RequestListQuery.Create(scope, status, search, sort, page, pageSize, errors, priority) is not { } query)
        {
            var modelState = new ModelStateDictionary();
            foreach (var (field, messages) in errors.ToDictionary())
            {
                foreach (var message in messages)
                {
                    modelState.AddModelError(field, message);
                }
            }

            return ValidationProblem(modelState);
        }

        if (query.Scope == RequestListScope.Approvals && !permissions.Has(Permissions.MedicalRequestsApprove))
        {
            await RecordDenialAsync(cancellationToken);
            return Problem(title: "Forbidden", detail: "You can't approve or reject requests.", statusCode: StatusCodes.Status403Forbidden);
        }

        if (await lists.ListAsync(query, cancellationToken) is not { } list)
        {
            return Unauthorized();
        }

        // Fail closed: nothing is returned without a record of whose names were shown.
        var shown = list.Items.Select(i => i.Crew.Id).Distinct().Order().ToList();
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.RequestsListed,
                SubjectType: shown.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: shown.Count > 0 ? shown : null,
                Detail: Detail(query, list.Items.Count)),
            cancellationToken);
        return Ok(list);
    }

    /// <summary>
    /// "mine, all, page 1: 3 requests" or "approvals, critical, page 1: 3 requests" (the tab is the priority there);
    /// "…, searched" when a search was applied, without its text.
    /// </summary>
    public static string Detail(RequestListQuery query, int count) => string.Create(
        CultureInfo.InvariantCulture,
        $"{Name(query.Scope)}, {(query.Scope == RequestListScope.Approvals ? Name(query.Priority) : Name(query.Status))}, page {query.Page}{(query.Search is null ? "" : ", searched")}: {count} {(count == 1 ? "request" : "requests")}");

    /// <summary>The refused queue is logged as <c>access.denied</c>; the answer is already decided, so a failed write is only logged here.</summary>
    private async Task RecordDenialAsync(CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: "approvals list refused, no approve permission"), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "Could not record a refused approvals list in the access log.");
        }
    }

    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
}
