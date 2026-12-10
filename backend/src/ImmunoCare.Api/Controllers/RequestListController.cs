using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The My Requests list (docs/architecture/medical-request-list.md). The list carries names but no health data (L4);
/// every page shown is written to the access log first, with the crew members on it and never the search text (L8).
/// </summary>
[ApiController]
[Route("api/medical-requests")]
[RequirePermission(Permissions.MedicalRequestsView)]
public sealed class RequestListController(IRequestLists lists, IAccessLog accessLog) : ControllerBase
{
    /// <summary>
    /// One page of the caller's requests: <c>?scope=mine&amp;status=all|drafts|active|completed|closed&amp;search=&amp;
    /// sort=updated|requested|target&amp;page=1&amp;pageSize=20</c>. Every parameter is optional. <c>team</c> and
    /// <c>approvals</c> answer 400 until they are built (L9).
    /// </summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<RequestListView>> List(
        [FromQuery] string? scope,
        [FromQuery] string? status,
        [FromQuery] string? search,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (RequestListQuery.Create(scope, status, search, sort, page, pageSize, errors) is not { } query)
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

    /// <summary>"mine, all, page 1: 3 requests"; "…, searched" when a search was applied, without its text.</summary>
    public static string Detail(RequestListQuery query, int count) => string.Create(
        CultureInfo.InvariantCulture,
        $"{Name(query.Scope)}, {Name(query.Status)}, page {query.Page}{(query.Search is null ? "" : ", searched")}: {count} {(count == 1 ? "request" : "requests")}");

    private static string Name<T>(T value) where T : struct, Enum => value.ToString().ToLowerInvariant();
}
