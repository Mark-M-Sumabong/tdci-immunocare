using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Reports;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Net.Http.Headers;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Reports &amp; Analytics (docs/architecture/reports-analytics.md): totals per month, which never name a crew member or a request.
/// <c>from</c> and <c>to</c> are months as <c>YYYY-MM</c>, both included; without them, the last six full months. Every section
/// shown or exported is written to the access log before it is sent.
/// </summary>
[ApiController]
[Route("api/reports")]
[RequirePermission(Permissions.ReportsView)]
public sealed class ReportsController(IReportQueries reports, IAccessLog accessLog, ILogger<ReportsController> logger) : ControllerBase
{
    /// <summary>The sections the user may open and the filters' choices. Clinics need <c>medical-requests.view-sla-analytics</c>.</summary>
    [HttpGet("options")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReportOptionsView>> Options(CancellationToken cancellationToken) => Ok(await reports.OptionsAsync(cancellationToken));

    /// <summary>
    /// Requests submitted, completed, rejected and cancelled. <c>purpose</c> and <c>clinic</c> are ids; <c>clinic</c> needs
    /// <c>medical-requests.view-sla-analytics</c>.
    /// </summary>
    [HttpGet("volume")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReportVolumeView>> Volume(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? purpose, [FromQuery] int? clinic, CancellationToken cancellationToken) =>
        await AnswerAsync(ReportSections.Volume, await reports.VolumeAsync(new(from, to, purpose, clinic), cancellationToken), cancellationToken);

    /// <summary>The share of active crew ready at each month's end. It covers all crew, whatever the purpose or clinic.</summary>
    [HttpGet("readiness")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReportReadinessView>> Readiness([FromQuery] string? from, [FromQuery] string? to, CancellationToken cancellationToken) =>
        await AnswerAsync(ReportSections.Readiness, await reports.ReadinessAsync(from, to, cancellationToken), cancellationToken);

    /// <summary>Requests completed on time per month, and how long each step takes: medians in working days.</summary>
    [HttpGet("performance")]
    [RequirePermission(Permissions.MedicalRequestsViewSlaAnalytics)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReportPerformanceView>> Performance(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? purpose, [FromQuery] int? clinic, CancellationToken cancellationToken) =>
        await AnswerAsync(ReportSections.Performance, await reports.PerformanceAsync(new(from, to, purpose, clinic), cancellationToken), cancellationToken);

    /// <summary>Completed requests, on time, and median working days per clinic.</summary>
    [HttpGet("clinics")]
    [RequirePermission(Permissions.MedicalRequestsViewSlaAnalytics)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReportClinicsView>> Clinics(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? purpose, [FromQuery] int? clinic, CancellationToken cancellationToken) =>
        await AnswerAsync(ReportSections.Clinics, await reports.ClinicsAsync(new(from, to, purpose, clinic), cancellationToken), cancellationToken);

    /// <summary>Estimated cost of the requests completed, per currency. Without <c>medical-requests.view-sla-analytics</c> it has no clinics.</summary>
    [HttpGet("cost")]
    [RequirePermission(Permissions.MedicalRequestsViewCost)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ReportCostView>> Cost(
        [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? purpose, [FromQuery] int? clinic, CancellationToken cancellationToken) =>
        await AnswerAsync(ReportSections.Cost, await reports.CostAsync(new(from, to, purpose, clinic), cancellationToken), cancellationToken);

    /// <summary>
    /// One of a section's tables as a CSV file, with the section's permission and filters. <c>section</c> is
    /// <c>volume|performance|clinics|cost|readiness</c>. <c>table</c> is <c>months</c> or <c>purposes</c> for volume, <c>months</c>
    /// or <c>steps</c> for performance, and <c>months</c>, <c>purposes</c> or <c>clinics</c> for cost; without it, the first.
    /// </summary>
    [HttpGet("{section}.csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Export(
        string section,
        [FromQuery] string? table,
        [FromQuery] string? from,
        [FromQuery] string? to,
        [FromQuery] int? purpose,
        [FromQuery] int? clinic,
        CancellationToken cancellationToken)
    {
        if (await reports.FileAsync(section, table, new(from, to, purpose, clinic), cancellationToken) is not { } answer)
        {
            return Problem(title: "Not found", detail: "There is no such report.", statusCode: StatusCodes.Status404NotFound);
        }

        if (answer.View is not { } file)
        {
            return await RefusalAsync($"{section}.csv", answer, cancellationToken);
        }

        await accessLog.RecordAsync(new AccessEntry(AccessEvents.ReportExported, Detail: $"{section} {file.Table}, {answer.Used}"), cancellationToken);
        Response.Headers[HeaderNames.CacheControl] = "no-store";
        return File(file.Content, "text/csv; charset=utf-8", file.FileName);
    }

    private async Task<ActionResult<T>> AnswerAsync<T>(string section, ReportAnswer<T> answer, CancellationToken cancellationToken)
        where T : class
    {
        if (answer.View is not { } view)
        {
            return await RefusalAsync(section, answer, cancellationToken);
        }

        await accessLog.RecordAsync(new AccessEntry(AccessEvents.ReportViewed, Detail: $"{section}, {answer.Used}"), cancellationToken);
        return Ok(view);
    }

    private async Task<ActionResult> RefusalAsync<T>(string path, ReportAnswer<T> answer, CancellationToken cancellationToken)
        where T : class
    {
        if (answer.MissingPermission is { } missing)
        {
            return await RefusedAsync(path, missing, cancellationToken);
        }

        foreach (var (field, messages) in answer.Errors!)
        {
            foreach (var message in messages)
            {
                ModelState.AddModelError(field, message);
            }
        }

        return ValidationProblem(ModelState);
    }

    /// <summary>The refusal is already decided: failing to log it must not turn it into a 500.</summary>
    private async Task<ObjectResult> RefusedAsync(string path, string missingPermission, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: $"GET api/reports/{path}: needs {missingPermission}"), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "A refused report could not be written to the access log.");
        }

        return Problem(title: "Not allowed", detail: "Your role does not include this part of the reports.", statusCode: StatusCodes.Status403Forbidden);
    }
}
