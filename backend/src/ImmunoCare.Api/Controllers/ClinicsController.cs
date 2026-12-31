using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.Tracking;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Clinic Management (docs/architecture/clinic-management.md, section 6): the directory and one clinic. No health data. Prices
/// need <c>medical-requests.view-cost</c>, and without it no answer tells that a clinic lacks any. A crew member is named only
/// on a request the viewer may open. Opening a clinic, its appointments and an export are written to the access log before
/// they are sent; if that fails, nothing is sent. Another company's clinic answers 404, like one that doesn't exist.
/// </summary>
[ApiController]
[Route("api/clinics")]
[RequirePermission(Permissions.ClinicsView)]
public sealed class ClinicsController(IClinicDirectory clinics, IAccessLog accessLog) : ControllerBase
{
    /// <summary>
    /// One page of the company's clinics. Every parameter is optional. <c>service</c> is a service type's id,
    /// <c>accreditation</c> a code; <c>status=active|not-accredited|inactive</c>; <c>attention</c> is one of the filters'
    /// codes; <c>preset=active|booked|needs-attention|contract-expiring</c>, the rows of a tile;
    /// <c>sort=name|city|status|nextOpen|booked|attention</c>, with <c>-</c> first for descending.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ClinicListView>> List(
        [FromQuery] string? q,
        [FromQuery] string? city,
        [FromQuery] int? service,
        [FromQuery] string? accreditation,
        [FromQuery] string? status,
        [FromQuery] string? attention,
        [FromQuery] string? preset,
        [FromQuery] string? sort,
        [FromQuery] int? page,
        [FromQuery] int? pageSize,
        CancellationToken cancellationToken)
    {
        var answer = await clinics.ListAsync(
            Input(q, city, service, accreditation, status, attention, preset, sort) with { Page = page, PageSize = pageSize }, cancellationToken);
        return answer.View is { } view ? Ok(view) : Validation(answer.Errors!);
    }

    /// <summary>The tiles. Kept for a minute.</summary>
    [HttpGet("summary")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ClinicTilesView>> Summary(CancellationToken cancellationToken) => Ok(await clinics.SummaryAsync(cancellationToken));

    /// <summary>The filters' choices.</summary>
    [HttpGet("filters")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ClinicFilterOptionsView>> Filters(CancellationToken cancellationToken) => Ok(await clinics.FilterOptionsAsync(cancellationToken));

    /// <summary>The list as a CSV file, with the list's filters. 400 <c>export-too-large</c> with the <c>count</c> above 5,000 rows.</summary>
    [HttpGet("export.csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Export(
        [FromQuery] string? q,
        [FromQuery] string? city,
        [FromQuery] int? service,
        [FromQuery] string? accreditation,
        [FromQuery] string? status,
        [FromQuery] string? attention,
        [FromQuery] string? preset,
        [FromQuery] string? sort,
        CancellationToken cancellationToken)
    {
        var answer = await clinics.ExportAsync(Input(q, city, service, accreditation, status, attention, preset, sort), cancellationToken);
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

        await accessLog.RecordAsync(new AccessEntry(AccessEvents.ClinicsExported, Detail: file.Detail), cancellationToken);
        Response.Headers[HeaderNames.CacheControl] = "no-store";
        return File(file.Content, "text/csv; charset=utf-8", file.FileName);
    }

    /// <summary>One clinic: details, hours, the closures from today on, contacts and status changes.</summary>
    [HttpGet("{id:int}")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicDetailView>> Get(int id, CancellationToken cancellationToken)
    {
        if (await clinics.GetAsync(id, cancellationToken) is not { } view)
        {
            return ClinicNotFound();
        }

        await accessLog.RecordAsync(new AccessEntry(AccessEvents.ClinicViewed, Detail: Clinic(id)), cancellationToken);
        return Ok(view);
    }

    /// <summary>
    /// How full each day of a month is, with its slots. <c>month</c> is <c>yyyy-MM</c>, this month when left out. Its open slots
    /// are those Create Medical Request offers, once the clinic is <c>offered</c>.
    /// </summary>
    [HttpGet("{id:int}/calendar")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicCalendarView>> Calendar(int id, [FromQuery] string? month, CancellationToken cancellationToken) =>
        Answer(await clinics.CalendarAsync(id, month, cancellationToken));

    /// <summary>
    /// The appointments still to come of requests the viewer may open, those that don't fit the calendar first, and how many
    /// more there are. <c>affected=true</c> leaves out those that fit.
    /// </summary>
    [HttpGet("{id:int}/appointments")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicAppointmentsView>> Appointments(
        int id, [FromQuery] bool? affected, [FromQuery] int? page, [FromQuery] int? pageSize, CancellationToken cancellationToken)
    {
        var answer = await clinics.AppointmentsAsync(id, affected ?? false, page, pageSize, cancellationToken);
        await LogNamesAsync(id, $"page {answer.View?.Page}", answer.View?.Items, cancellationToken);
        return Answer(answer);
    }

    /// <summary>
    /// What a change of hours, services, closures or status would do, before making it. Saves nothing. Names only who the
    /// viewer may open. Needs <c>clinics.manage</c> too.
    /// </summary>
    [HttpPost("{id:int}/impact")]
    [RequirePermission(Permissions.ClinicsManage)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicImpactView>> Impact(int id, ClinicImpactInput? input, CancellationToken cancellationToken)
    {
        var answer = await clinics.ImpactAsync(id, input ?? new(), cancellationToken);
        await LogNamesAsync(id, "a change's impact", answer.View?.Items, cancellationToken);
        return Answer(answer);
    }

    private async Task LogNamesAsync(int id, string part, IReadOnlyList<ClinicAppointmentView>? named, CancellationToken cancellationToken)
    {
        if (named is { Count: > 0 })
        {
            await accessLog.RecordAsync(
                new AccessEntry(
                    AccessEvents.ClinicAppointmentsListed,
                    SubjectType: SubjectTypes.CrewMember,
                    SubjectIds: [.. named.Select(i => i.CrewId).Distinct().Order()],
                    Detail: string.Create(CultureInfo.InvariantCulture, $"{Clinic(id)}, {part}: {named.Count} appointments")),
                cancellationToken);
        }
    }

    /// <summary>The price list with every version. Needs <c>medical-requests.view-cost</c> too.</summary>
    [HttpGet("{id:int}/prices")]
    [RequirePermission(Permissions.MedicalRequestsViewCost)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicPricesView>> Prices(int id, CancellationToken cancellationToken) =>
        await clinics.PricesAsync(id, cancellationToken) is { } view ? Ok(view) : ClinicNotFound();

    /// <summary>The contracts, newest first.</summary>
    [HttpGet("{id:int}/contracts")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ClinicContractsView>> Contracts(int id, CancellationToken cancellationToken) =>
        await clinics.ContractsAsync(id, cancellationToken) is { } view ? Ok(view) : ClinicNotFound();

    private static ClinicListInput Input(
        string? q, string? city, int? service, string? accreditation, string? status, string? attention, string? preset, string? sort) => new()
        {
            Q = q,
            City = city,
            Service = service,
            Accreditation = accreditation,
            Status = status,
            Attention = attention,
            Preset = preset,
            Sort = sort,
        };

    private static string Clinic(int id) => string.Create(CultureInfo.InvariantCulture, $"clinic {id}");

    private ActionResult<T> Answer<T>(ClinicAnswer<T> answer)
        where T : class =>
        answer.View is { } view ? Ok(view) : answer.Errors is { } errors ? Validation(errors) : ClinicNotFound();

    private ObjectResult ClinicNotFound() =>
        Problem(title: "Not found", detail: "This clinic is not available.", statusCode: StatusCodes.Status404NotFound);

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
