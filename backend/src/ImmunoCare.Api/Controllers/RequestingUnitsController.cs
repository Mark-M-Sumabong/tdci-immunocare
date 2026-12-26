using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Contracts;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Tracking;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The Teams field on the Users page (medical-request-tracking.md, T-4): the requesting units of the administrator's own
/// company, and which ones a user is in. Changes are kept by the change history, as for roles.
/// </summary>
[ApiController]
[Route("api")]
[RequirePermission(Permissions.UsersManage)]
public sealed class RequestingUnitsController(IRequestingUnitTeams teams) : ControllerBase
{
    [HttpGet("requesting-units")]
    public async Task<ActionResult<IReadOnlyList<RequestingUnitView>>> List(CancellationToken cancellationToken) =>
        Ok(await teams.UnitsAsync(cancellationToken));

    [HttpGet("users/{userId:int}/requesting-units")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<UserRequestingUnitsView>> OfUser(int userId, CancellationToken cancellationToken) =>
        await teams.OfUserAsync(userId, cancellationToken) is { } units ? Ok(units) : UserNotFound();

    /// <summary>Replaces the user's units. What they see changes at once.</summary>
    [HttpPut("users/{userId:int}/requesting-units")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Set(int userId, SetUserRequestingUnitsRequest request, CancellationToken cancellationToken) =>
        await teams.SetAsync(userId, request.RequestingUnitIds, cancellationToken) switch
        {
            TeamChangeOutcome.Done => NoContent(),
            TeamChangeOutcome.UserNotFound => UserNotFound(),
            _ => Problem(title: "Team not found", detail: "One or more teams do not exist.", statusCode: StatusCodes.Status400BadRequest),
        };

    private ObjectResult UserNotFound() => Problem(title: "User not found", statusCode: StatusCodes.Status404NotFound);
}
