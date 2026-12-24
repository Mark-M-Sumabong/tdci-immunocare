using ImmunoCare.Application.Approvals;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Approvals;

/// <summary>
/// A request that closes takes its open escalation with it (medical-request-actions.md, Part 2, decision 11). Called by
/// every command that cancels, rejects or finalizes, inside its transaction and before its save: both or neither.
/// </summary>
internal static class OpenEscalations
{
    public static async Task CloseAsync(ImmunoCareDbContext db, int requestId, int by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var open = await db.ChangeRequests.SingleOrDefaultAsync(
            c => c.MedicalRequestId == requestId && c.Kind == ChangeRequestKind.Escalation
                 && (c.Status == ChangeRequestStatus.Open || c.Status == ChangeRequestStatus.InReview),
            cancellationToken);
        if (open is null)
        {
            return;
        }

        var assignment = EscalationAssignment.Current(await ChangeRequestVisibility.EscalationEventsAsync(db, open.Id, cancellationToken));
        open.Close(by, at);
        db.EscalationEvents.Add(EscalationEvent.Of(open, EscalationEventKind.Closed, by, at));

        var told = new HashSet<int>();
        if (open.Requester is { } requester)
        {
            told.Add(requester);
        }

        foreach (var step in assignment?.Cc.Prepend(assignment.Recipient) ?? [])
        {
            told.UnionWith(await ChangeRequestVisibility.ApproverUserIdsAsync(db, step, cancellationToken));
        }

        told.Remove(by);
        db.InAppNotifications.AddRange(told.Select(userId => new InAppNotification
        {
            ClientId = open.ClientId,
            UserId = userId,
            Kind = NotificationKind.EscalationUpdated,
            MedicalRequestId = requestId,
            ChangeRequestId = open.Id,
        }));
    }
}
