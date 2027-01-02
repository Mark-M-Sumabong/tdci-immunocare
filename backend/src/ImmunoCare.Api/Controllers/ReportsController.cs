using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Reports;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Reports &amp; Analytics (docs/architecture/reports-analytics.md): totals per month, which never name a crew member or a request.
/// <c>from</c> and <c>to</c> are months as <c>YYYY-MM</c>, both included; without them, the last six full months. Every section
/// shown is written to the access log before it is sent.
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

    private async Task<ActionResult<T>> AnswerAsync<T>(string section, ReportAnswer<T> answer, CancellationToken cancellationToken)
        where T : class
    {
        if (answer.MissingPermission is { } missing)
        {
            return await RefusedAsync(section, missing, cancellationToken);
        }

        if (answer.View is not { } view)
        {
            foreach (var (field, messages) in answer.Errors!)
            {
                foreach (var message in messages)
                {
                    ModelState.AddModelError(field, message);
                }
            }

            return ValidationProblem(ModelState);
        }

        await accessLog.RecordAsync(new AccessEntry(AccessEvents.ReportViewed, Detail: $"{section}, {answer.Used}"), cancellationToken);
        return Ok(view);
    }

    /// <summary>The refusal is already decided: failing to log it must not turn it into a 500.</summary>
    private async Task<ObjectResult> RefusedAsync(string section, string missingPermission, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(new AccessEntry(AccessEvents.AccessDenied, Detail: $"GET api/reports/{section}: needs {missingPermission}"), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "A refused report could not be written to the access log.");
        }

        return Problem(title: "Not allowed", detail: "Your role does not include comparing clinics.", statusCode: StatusCodes.Status403Forbidden);
    }
}
