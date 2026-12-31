using ImmunoCare.Api.Authorization;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using Microsoft.AspNetCore.Mvc;

namespace ImmunoCare.Api.Controllers;

/// <summary>
/// The header bell (medical-request-actions.md, Part 2, Module F1): the signed-in user's own notices across every request
/// and crew record they can still open. Codes and request numbers only, so reading it is not logged.
/// </summary>
[ApiController]
[Route("api/me/notifications/inbox")]
[RequireAnyPermission(Permissions.MedicalRequestsView, Permissions.CrewRecordsView, Permissions.CrewRecordsVerifyClearance)]
public sealed class NotificationInboxController(INotificationInbox inbox) : ControllerBase
{
    /// <summary>The unread count and 20 notices, newest first. <c>before</c> is the last answer's <c>nextBefore</c>.</summary>
    [HttpGet]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InboxView>> Read([FromQuery] int? before, CancellationToken cancellationToken) =>
        await inbox.ReadAsync(before, cancellationToken) is { } view ? Ok(view) : NotFound();

    /// <summary>Marks your own notices read: <c>ids</c> (at most 100), or every one up to <c>upTo</c>. Answers the new unread count.</summary>
    [HttpPost("read")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<InboxUnreadView>> MarkRead(InboxReadInput? input, CancellationToken cancellationToken)
    {
        if (!NotificationInboxService.IsValid(input))
        {
            ModelState.AddModelError("ids", $"Send either ids (1 to {NotificationInboxService.MaxIds}) or upTo.");
            return ValidationProblem(ModelState);
        }

        return await inbox.MarkReadAsync(input!, cancellationToken) is { } view ? Ok(view) : NotFound();
    }
}
