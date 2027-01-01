using System.Globalization;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Record Requests page (docs/architecture/record-requests.md): update requests and record updates in one list. Record
/// updates are left out for users without <c>crew-records.view-clinical</c>. A page is written to the access log before it is
/// sent; counts and filter choices name no crew member and aren't logged. Closing and reassigning an update request are on
/// <see cref="CrewMedicalRecordsController"/>.
/// </summary>
[ApiController]
[Route("api/crew-medical-records/record-requests")]
[RequirePermission(Permissions.CrewRecordsView)]
public sealed class RecordRequestsController(IRecordRequestQueries requests, IAccessLog accessLog, ILogger<RecordRequestsController> logger) : ControllerBase
{
    /// <summary>
    /// One page. <c>view=mine|open|closed</c>, <c>mine</c> by default; <c>kind=request|update</c>; <c>reason</c> is a code;
    /// <c>assignee</c> a user's id, which leaves record updates out; <c>vessel</c> an id or <c>none</c>; <c>overdue=true</c>;
    /// <c>q</c> is a crew ID or name. 20 a page, at most 100. <c>kind=update</c> needs <c>crew-records.view-clinical</c>.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RecordRequestListView>> List([FromQuery] RecordRequestInput input, CancellationToken cancellationToken)
    {
        var answer = await requests.ListAsync(input, cancellationToken);
        if (answer.MissingPermission is { } missing)
        {
            return await RefusedAsync(missing, cancellationToken);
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

        var shown = view.Items.Select(i => i.CrewId).Distinct().Order().ToList();
        await accessLog.RecordAsync(
            new AccessEntry(
                AccessEvents.CrewRecordsListed,
                SubjectType: shown.Count > 0 ? SubjectTypes.CrewMember : null,
                SubjectIds: shown.Count > 0 ? shown : null,
                Detail: string.Create(CultureInfo.InvariantCulture, $"record requests, {answer.Used}, page {view.Page}: {view.Items.Count} rows")),
            cancellationToken);
        return Ok(view);
    }

    /// <summary>The three counts, how many record updates wait for the user's approval, and the filters' choices.</summary>
    [HttpGet("filters")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<RecordRequestOptionsView>> Filters(CancellationToken cancellationToken) => Ok(await requests.OptionsAsync(cancellationToken));

    /// <summary>The refusal is already decided: failing to log it must not turn it into a 500.</summary>
    private async Task<ObjectResult> RefusedAsync(string missingPermission, CancellationToken cancellationToken)
    {
        try
        {
            await accessLog.RecordAsync(
                new AccessEntry(AccessEvents.CrewRecordRefused, Detail: $"GET api/crew-medical-records/record-requests: needs {missingPermission}"), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger.LogError(e, "A refused list of record requests could not be written to the access log.");
        }

        return Problem(title: "Not allowed", detail: "Your role does not include record updates.", statusCode: StatusCodes.Status403Forbidden);
    }
}
