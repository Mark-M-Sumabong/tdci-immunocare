using ImmunoCare.Api.Authentication;
using ImmunoCare.Api.Authorization;
using ImmunoCare.Api.Contracts;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// Settings &amp; Administration: the users of the administrator's own client, their roles, activation
/// and unlocking. New users are still created with the --create-user command (see the Module 11a doc).
/// </summary>
[ApiController]
[Route("api/users")]
[RequirePermission(Permissions.UsersManage)]
public sealed class UsersController(IUserAdministration administration, IAccessLog accessLog) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<UserSummary>>> List(CancellationToken cancellationToken)
    {
        var users = await administration.ListUsersAsync(cancellationToken);
        // Names and email addresses are personal data: record who saw the list.
        await accessLog.RecordAsync(
            new AccessEntry(AccessEvents.UsersViewed, SubjectType: SubjectTypes.User, SubjectIds: users.Select(u => u.Id).ToList()),
            cancellationToken);
        return Ok(users);
    }

    /// <summary>Replaces the user's roles. The user's access changes at their next token refresh (15 minutes at most).</summary>
    [HttpPut("{userId:int}/roles")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetRoles(int userId, SetUserRolesRequest request, CancellationToken cancellationToken) =>
        Answer(await administration.SetRolesAsync(userId, request.RoleIds, cancellationToken));

    /// <summary>
    /// Deactivates or reactivates a user. Deactivation also revokes the user's refresh tokens, so every
    /// open session ends when its current access token expires (15 minutes at most).
    /// </summary>
    [HttpPut("{userId:int}/active")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> SetActive(
        int userId,
        SetUserActiveRequest request,
        [FromServices] ISessionRevocation sessions,
        CancellationToken cancellationToken)
    {
        var isActive = request.IsActive!.Value;
        var outcome = await administration.SetActiveAsync(userId, isActive, cancellationToken);
        if (outcome == UserChangeOutcome.Done && !isActive)
        {
            await sessions.RevokeAllAsync(userId, cancellationToken);
        }

        return Answer(outcome);
    }

    /// <summary>
    /// Sets the job title that is printed under the user's approvals, e.g. on a deployment clearance. Only somebody who
    /// manages users can, so nobody gives themselves one with their own profile.
    /// </summary>
    [HttpPut("{userId:int}/title")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetTitle(int userId, SetUserTitleRequest request, CancellationToken cancellationToken) =>
        Answer(await administration.SetTitleAsync(userId, request.Title, cancellationToken));

    /// <summary>Ends a lockout (after 5 wrong passwords) before its 15 minutes are over.</summary>
    [HttpPost("{userId:int}/unlock")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Unlock(int userId, CancellationToken cancellationToken) =>
        Answer(await administration.UnlockAsync(userId, cancellationToken));

    private IActionResult Answer(UserChangeOutcome outcome) => outcome switch
    {
        UserChangeOutcome.Done => NoContent(),
        UserChangeOutcome.UserNotFound => Problem(title: "User not found", statusCode: StatusCodes.Status404NotFound),
        UserChangeOutcome.RoleNotFound => Problem(
            title: "Role not found",
            detail: "One or more roles do not exist.",
            statusCode: StatusCodes.Status400BadRequest),
        UserChangeOutcome.LastAdministrator => Problem(
            title: "Last administrator",
            detail: "This change would leave no active user who can manage users. Give another user that access first.",
            statusCode: StatusCodes.Status409Conflict),
        UserChangeOutcome.OwnAccount => Problem(
            title: "Own account",
            detail: "You cannot deactivate your own account. Ask another administrator.",
            statusCode: StatusCodes.Status409Conflict),
        _ => throw new ArgumentOutOfRangeException(nameof(outcome), outcome, null),
    };
}
