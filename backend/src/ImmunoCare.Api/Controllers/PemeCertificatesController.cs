using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// PEME &amp; Certificates (docs/architecture/peme-certificates.md, section 6): which certificates to renew next, and what each
/// PEME waits for. Read only. Certificates that aren't required are left out without <c>crew-records.view</c>, before anything
/// is searched or counted, and an outcome without <c>medical-requests.view-clearance</c> or clinical access. A page of a list,
/// a panel, a started request and an export are written to the access log before they are sent; if that fails, nothing is sent.
/// Another company's crew member answers 404, like one that doesn't exist.
/// </summary>
[ApiController]
[Route("api/peme-certificates")]
[RequirePermission(Permissions.PemeView)]
public sealed class PemeCertificatesController(IPemeCertificateQueries queries, IAccessLog accessLog) : ControllerBase
{
    /// <summary>
    /// One page of active crew's certificates, and the required ones they don't have. Every parameter is optional.
    /// <c>type</c> is a certificate type's code; <c>status=valid|expiring|expired|missing</c>;
    /// <c>renewal=not-started|late|in-progress</c>; <c>required=true</c> leaves out those that aren't;
    /// <c>preset=to-renew|expired|expiring|next|renewing|missing</c>, required ones only;
    /// <c>sort=expiry|name|crewId|position|vessel|certificate|status|renewal|joining</c>, with <c>-</c> first for descending.
    /// </summary>
    [HttpGet("certificates")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CertificateListView>> Certificates(
        [FromQuery] string? q,
        [FromQuery] string? type,
        [FromQuery] string? status,
        [FromQuery] string? renewal,
        [FromQuery] bool? required,
        [FromQuery] DateOnly? expiresFrom,
        [FromQuery] DateOnly? expiresTo,
        [FromQuery] int? vessel,
        [FromQuery] string? position,
        [FromQuery] string? preset,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var answer = await queries.CertificatesAsync(
            CertificateInput(q, type, status, renewal, required, expiresFrom, expiresTo, vessel, position, preset, sort) with { Page = page, PageSize = pageSize },
            cancellationToken);
        if (answer.View is not { } view)
        {
            return Validation(answer.Errors!);
        }

        await LogAsync(
            AccessEvents.CertificatesListed,
            [.. view.Items.Select(i => i.Crew.CrewId).Distinct().Order()],
            string.Create(CultureInfo.InvariantCulture, $"certificates, page {view.Page}: {view.Items.Count} certificates"),
            cancellationToken);
        return Ok(view);
    }

    /// <summary>The tiles and charts, counting required certificates of active crew. Names nobody. Kept for a minute.</summary>
    [HttpGet("certificates/summary")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CertificateSummaryView>> Summary(CancellationToken cancellationToken) =>
        Ok(await queries.SummaryAsync(cancellationToken));

    /// <summary>One crew member's certificates, as far as the viewer may see them, and their renewals.</summary>
    [HttpGet("certificates/crew/{crewId:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<CertificatePanelView>> Crew(int crewId, CancellationToken cancellationToken)
    {
        if (await queries.CrewAsync(crewId, cancellationToken) is not { } view)
        {
            return CrewNotFound();
        }

        await LogAsync(AccessEvents.CrewCertificatesViewed, [crewId], "certificates", cancellationToken);
        return Ok(view);
    }

    /// <summary>
    /// The crew member and the purpose that gives this certificate, for the request wizard. Nothing about their record.
    /// <c>purposeId</c> is null when no request gives it. Needs <c>medical-requests.create</c> too.
    /// </summary>
    [HttpGet("certificates/crew/{crewId:int}/request-start")]
    [RequirePermission(Permissions.MedicalRequestsCreate)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<WorkforceRequestStartView>> RequestStart(int crewId, [FromQuery] string? type, CancellationToken cancellationToken)
    {
        var answer = await queries.RequestStartAsync(crewId, type, cancellationToken);
        if (answer.Errors is { } errors)
        {
            return Validation(errors);
        }

        if (answer.View is not { } view)
        {
            return CrewNotFound();
        }

        await LogAsync(AccessEvents.CertificateRequestStarted, [crewId], "request start", cancellationToken);
        return Ok(view);
    }

    /// <summary>
    /// The certificate list as a CSV file, with the list's filters. Needs <c>peme.export</c>. 400 <c>export-too-large</c> with
    /// the <c>count</c> above 5,000 rows.
    /// </summary>
    [HttpGet("certificates/export.csv")]
    [RequirePermission(Permissions.PemeExport)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ExportCertificates(
        [FromQuery] string? q,
        [FromQuery] string? type,
        [FromQuery] string? status,
        [FromQuery] string? renewal,
        [FromQuery] bool? required,
        [FromQuery] DateOnly? expiresFrom,
        [FromQuery] DateOnly? expiresTo,
        [FromQuery] int? vessel,
        [FromQuery] string? position,
        [FromQuery] string? preset,
        [FromQuery] string? sort,
        CancellationToken cancellationToken) => await FileAsync(
            await queries.ExportCertificatesAsync(
                CertificateInput(q, type, status, renewal, required, expiresFrom, expiresTo, vessel, position, preset, sort), cancellationToken),
            AccessEvents.CertificatesExported, cancellationToken);

    /// <summary>
    /// One page of the PEMEs the viewer may open, with the counts for the tiles. Needs <c>medical-requests.view</c> too. Every
    /// parameter is optional. <c>waiting</c> takes one or more of the answer's <c>waitingFor</c>, with commas;
    /// <c>completed=true</c> shows completed ones instead of open ones;
    /// <c>sort=attention|requestNumber|name|crewId|clinic|appointment|waiting|since|target|joining</c>, with <c>-</c> first for descending.
    /// </summary>
    [HttpGet("requests")]
    [RequirePermission(Permissions.MedicalRequestsView)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PemeListView>> Requests(
        [FromQuery] string? q,
        [FromQuery] string? waiting,
        [FromQuery] int? clinic,
        [FromQuery] DateOnly? appointmentFrom,
        [FromQuery] DateOnly? appointmentTo,
        [FromQuery] bool? late,
        [FromQuery] bool? completed,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var answer = await queries.PemesAsync(
            PemeInput(q, waiting, clinic, appointmentFrom, appointmentTo, late, completed, sort) with { Page = page, PageSize = pageSize }, cancellationToken);
        if (answer.View is not { } view)
        {
            return Validation(answer.Errors!);
        }

        await LogAsync(
            AccessEvents.PemesListed,
            [.. view.Items.Select(i => i.CrewId).Distinct().Order()],
            string.Create(CultureInfo.InvariantCulture, $"PEME, page {view.Page}: {view.Items.Count} requests"),
            cancellationToken);
        return Ok(view);
    }

    /// <summary>The PEME list as a CSV file, like the certificates' one. Needs <c>peme.export</c> and <c>medical-requests.view</c>.</summary>
    [HttpGet("requests/export.csv")]
    [RequirePermission(Permissions.PemeExport)]
    [RequirePermission(Permissions.MedicalRequestsView)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ExportRequests(
        [FromQuery] string? q,
        [FromQuery] string? waiting,
        [FromQuery] int? clinic,
        [FromQuery] DateOnly? appointmentFrom,
        [FromQuery] DateOnly? appointmentTo,
        [FromQuery] bool? late,
        [FromQuery] bool? completed,
        [FromQuery] string? sort,
        CancellationToken cancellationToken) => await FileAsync(
            await queries.ExportPemesAsync(PemeInput(q, waiting, clinic, appointmentFrom, appointmentTo, late, completed, sort), cancellationToken),
            AccessEvents.PemesExported, cancellationToken);

    /// <summary>The filters' choices.</summary>
    [HttpGet("filters")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PemeCertificateOptionsView>> Filters(CancellationToken cancellationToken) =>
        Ok(await queries.OptionsAsync(cancellationToken));

    /// <summary>What the company's certificates are checked against. Needs <c>peme.manage</c>.</summary>
    [HttpGet("rules")]
    [RequirePermission(Permissions.PemeManage)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<CertificateRulesView>> Rules(CancellationToken cancellationToken) =>
        Ok(await queries.RulesAsync(cancellationToken));

    private static CertificateListInput CertificateInput(
        string? q, string? type, string? status, string? renewal, bool? required, DateOnly? expiresFrom, DateOnly? expiresTo, int? vessel, string? position,
        string? preset, string? sort) => new()
        {
            Q = q,
            Type = type,
            Status = status,
            Renewal = renewal,
            Required = required,
            ExpiresFrom = expiresFrom,
            ExpiresTo = expiresTo,
            Vessel = vessel,
            Position = position,
            Preset = preset,
            Sort = sort,
        };

    private static PemeListInput PemeInput(
        string? q, string? waiting, int? clinic, DateOnly? appointmentFrom, DateOnly? appointmentTo, bool? late, bool? completed, string? sort) => new()
        {
            Q = q,
            Waiting = waiting,
            Clinic = clinic,
            AppointmentFrom = appointmentFrom,
            AppointmentTo = appointmentTo,
            Late = late,
            Completed = completed,
            Sort = sort,
        };

    private async Task<IActionResult> FileAsync(CrewRecordFileAnswer answer, string accessEvent, CancellationToken cancellationToken)
    {
        if (answer.TooLarge is { } count)
        {
            var problem = ProblemDetailsFactory.CreateProblemDetails(
                HttpContext, StatusCodes.Status400BadRequest, "Too many rows to export",
                detail: string.Create(CultureInfo.InvariantCulture, $"This list has {count} rows. An export can hold {TrackingExport.MaxRows}. Narrow the filters and try again."));
            problem.Extensions["code"] = TrackingExport.TooLargeCode;
            problem.Extensions["count"] = count;
            return new ObjectResult(problem) { StatusCode = StatusCodes.Status400BadRequest, ContentTypes = { "application/problem+json" } };
        }

        if (answer.File is not { } file)
        {
            return Validation(answer.Errors!);
        }

        await LogAsync(accessEvent, file.CrewIds, file.Detail, cancellationToken);
        Response.Headers[HeaderNames.CacheControl] = "no-store";
        return File(file.Content, "text/csv; charset=utf-8", file.FileName);
    }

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
