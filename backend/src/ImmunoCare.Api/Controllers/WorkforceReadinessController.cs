using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Workforce Readiness (docs/architecture/workforce-readiness.md, section 6): who can join, who can't, and why. Read only.
/// Its users may not open medical records, so no answer has the medical status, an outcome or a restriction. A page of the
/// list, a panel, a started request and an export are written to the access log before they are sent; if that fails, nothing
/// is sent. Another company's crew member answers 404, like one that doesn't exist.
/// </summary>
[ApiController]
[Route("api/workforce-readiness")]
[RequirePermission(Permissions.WorkforceView)]
public sealed class WorkforceReadinessController(IWorkforceQueries workforce, IAccessLog accessLog) : ControllerBase
{
    /// <summary>
    /// One page of active crew with their readiness. Every parameter is optional. <c>vessel</c> finds those on board of it or
    /// joining it next, <c>joiningVessel</c> only the latter. <c>readiness=ready-for-onboarding|ready-with-restrictions|expired|
    /// not-ready</c>; <c>onJoining=ready-to-join|ready-with-restrictions|expires-before-joining|not-ready|overdue</c>;
    /// <c>blocker=not-cleared|no-record|certificate-expired|certificate-missing|expires-before-joining</c>, the main one;
    /// <c>progress=none|late|in-time</c>; <c>preset=ready-now|joining-soon|ready-to-join|needs-attention|expiring-soon</c>;
    /// <c>sort=attention|joining|name|crewId|position|vessel|readiness|onJoining|blocker</c>, with <c>-</c> first for descending.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<WorkforceListView>> List(
        [FromQuery] string? q,
        [FromQuery] int? vessel,
        [FromQuery] int? joiningVessel,
        [FromQuery] string? position,
        [FromQuery] string? readiness,
        [FromQuery] string? onJoining,
        [FromQuery] string? blocker,
        [FromQuery] string? progress,
        [FromQuery] DateOnly? joiningFrom,
        [FromQuery] DateOnly? joiningTo,
        [FromQuery] string? preset,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var answer = await workforce.ListAsync(
            Input(q, vessel, joiningVessel, position, readiness, onJoining, blocker, progress, joiningFrom, joiningTo, preset, sort) with
            {
                Page = page,
                PageSize = pageSize,
            },
            cancellationToken);
        if (answer.View is not { } view)
        {
            return Validation(answer.Errors!);
        }

        await LogAsync(
            AccessEvents.WorkforceListed,
            [.. view.Items.Select(i => i.CrewId).Order()],
            string.Create(CultureInfo.InvariantCulture, $"workforce readiness, page {view.Page}: {view.Items.Count} crew"),
            cancellationToken);
        return Ok(view);
    }

    /// <summary>The tiles, charts and vessels, counting active crew. Names nobody. Kept for a minute.</summary>
    [HttpGet("summary")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<WorkforceSummaryView>> Summary(CancellationToken cancellationToken) =>
        Ok(await workforce.SummaryAsync(cancellationToken));

    /// <summary>The Vessel and Position filters' choices.</summary>
    [HttpGet("filters")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<WorkforceFilterOptionsView>> Filters(CancellationToken cancellationToken) =>
        Ok(await workforce.FilterOptionsAsync(cancellationToken));

    /// <summary>One crew member: readiness, everything in the way, the certificates they need, and the open requests the viewer may open.</summary>
    [HttpGet("{crewId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkforceCrewView>> Crew(int crewId, CancellationToken cancellationToken)
    {
        if (await workforce.CrewAsync(crewId, cancellationToken) is not { } view)
        {
            return CrewNotFound();
        }

        await LogAsync(AccessEvents.WorkforceCrewViewed, [crewId], "readiness", cancellationToken);
        return Ok(view);
    }

    /// <summary>
    /// The crew member and purpose the request wizard starts with. Nothing about their record, so it doesn't need
    /// <c>crew-records.view</c>; it does need <c>medical-requests.create</c>.
    /// </summary>
    [HttpGet("{crewId:int}/request-start")]
    [RequirePermission(Permissions.MedicalRequestsCreate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkforceRequestStartView>> RequestStart(int crewId, CancellationToken cancellationToken)
    {
        if (await workforce.RequestStartAsync(crewId, cancellationToken) is not { } view)
        {
            return CrewNotFound();
        }

        await LogAsync(AccessEvents.WorkforceRequestStarted, [crewId], "request start", cancellationToken);
        return Ok(view);
    }

    /// <summary>
    /// The list as a CSV file, with the list's filters. Needs <c>workforce.export</c>. 400 <c>export-too-large</c> with the
    /// <c>count</c> above 5,000 rows.
    /// </summary>
    [HttpGet("export.csv")]
    [RequirePermission(Permissions.WorkforceExport)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Export(
        [FromQuery] string? q,
        [FromQuery] int? vessel,
        [FromQuery] int? joiningVessel,
        [FromQuery] string? position,
        [FromQuery] string? readiness,
        [FromQuery] string? onJoining,
        [FromQuery] string? blocker,
        [FromQuery] string? progress,
        [FromQuery] DateOnly? joiningFrom,
        [FromQuery] DateOnly? joiningTo,
        [FromQuery] string? preset,
        [FromQuery] string? sort,
        CancellationToken cancellationToken)
    {
        var answer = await workforce.ExportAsync(
            Input(q, vessel, joiningVessel, position, readiness, onJoining, blocker, progress, joiningFrom, joiningTo, preset, sort), cancellationToken);
        if (answer.TooLarge is { } count)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, StatusCodes.Status400BadRequest, "Too many crew members to export",
                detail: string.Create(CultureInfo.InvariantCulture, $"This list has {count} crew members. An export can hold {TrackingExport.MaxRows}. Narrow the filters and try again."));
            problem.Extensions["code"] = TrackingExport.TooLargeCode;
            problem.Extensions["count"] = count;
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
        }

        if (answer.File is not { } file)
        {
            return Validation(answer.Errors!);
        }

        await LogAsync(AccessEvents.WorkforceExported, file.CrewIds, file.Detail, cancellationToken);
        Response.Headers[HeaderNames.CacheControl] = "no-store";
        return File(file.Content, "text/csv; charset=utf-8", file.FileName);
    }

    private static WorkforceListInput Input(
        string? q, int? vessel, int? joiningVessel, string? position, string? readiness, string? onJoining, string? blocker, string? progress,
        DateOnly? joiningFrom, DateOnly? joiningTo, string? preset, string? sort) => new()
        {
            Q = q,
            Vessel = vessel,
            JoiningVessel = joiningVessel,
            Position = position,
            Readiness = readiness,
            OnJoining = onJoining,
            Blocker = blocker,
            Progress = progress,
            JoiningFrom = joiningFrom,
            JoiningTo = joiningTo,
            Preset = preset,
            Sort = sort,
        };

    private Task LogAsync(string accessEvent, IReadOnlyList<int> crewIds, string detail, CancellationToken cancellationToken) => accessLog.RecordAsync(
        new AccessEntry(
            accessEvent,
            SubjectType: crewIds.Count > 0 ? SubjectTypes.CrewMember : null,
            SubjectIds: crewIds.Count > 0 ? crewIds : null,
            Detail: detail),
        cancellationToken);

    private ObjectResult CrewNotFound() =>
        Problem(title: "Not found", detail: "This crew member is not available.", statusCode: StatusCodes.Status404NotFound);

    private ActionResult Validation(IReadOnlyDictionary<string, string[]> errors)
    {
        var modelState = new ModelStateDictionary();
        foreach (var (field, messages) in errors)
        {
            foreach (var message in messages)
            {
                modelState.AddModelError(field, message);
            }
        }

        return ValidationProblem(modelState);
    }
}
