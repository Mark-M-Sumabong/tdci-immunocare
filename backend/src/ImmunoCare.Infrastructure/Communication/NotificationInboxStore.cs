using ImmunoCare.Application.Communication;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Communication;

/// <summary>The header bell's notices: EF queries, so the client filter scopes every table.</summary>
internal sealed class NotificationInboxStore(ImmunoCareDbContext db) : INotificationInboxStore
{
    public async Task<IReadOnlyList<InboxFact>> ReadAsync(InboxViewer viewer, int? before, int limit, CancellationToken cancellationToken)
    {
        var notices = await VisibleAsync(viewer, cancellationToken);
        if (before is { } id)
        {
            notices = notices.Where(n => n.Id < id);
        }

        var rows = await (
                from n in notices
                join r in db.MedicalRequests.AsNoTracking() on n.MedicalRequestId equals r.Id
                orderby n.Id descending
                select new
                {
                    Notification = n,
                    Number = r.SubmissionNumber ?? r.RequestNumber,
                    ChangeRequest = db.ChangeRequests.AsNoTracking().FirstOrDefault(c => c.Id == n.ChangeRequestId),
                    Approval = db.ApprovalInstances.AsNoTracking()
                        .FirstOrDefault(i => db.ChangeRequests.Any(c => c.Id == n.ChangeRequestId && c.ApprovalInstanceId == i.Id)),
                    ByName = db.Users.Where(u => u.Id == n.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(),
                })
            .Take(limit)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new InboxFact(r.Notification, r.Number, r.ChangeRequest, r.Approval, r.ByName))];
    }

    public async Task<int> UnreadAsync(InboxViewer viewer, CancellationToken cancellationToken) =>
        await (await VisibleAsync(viewer, cancellationToken)).CountAsync(n => n.ReadAt == null, cancellationToken);

    public async Task MarkReadAsync(int userId, IReadOnlyCollection<int>? ids, int? upTo, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var mine = db.InAppNotifications.Where(n => n.UserId == userId && n.ReadAt == null);
        var chosen = ids?.Distinct().ToList();
        mine = chosen is not null ? mine.Where(n => chosen.Contains(n.Id)) : mine.Where(n => n.Id <= upTo);
        await mine.ExecuteUpdateAsync(
            set => set
                .SetProperty(n => n.ReadAt, now)
                .SetProperty(n => n.ModifiedAt, now)
                .SetProperty(n => n.ModifiedBy, userId),
            cancellationToken);
    }

    public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.RoleCodesAsync(db, userId, cancellationToken);

    /// <summary>
    /// The user's own notices, without those that lead nowhere: a request they can no longer open, or messages they may
    /// not see.
    /// </summary>
    private async Task<IQueryable<InAppNotification>> VisibleAsync(InboxViewer viewer, CancellationToken cancellationToken)
    {
        var (userId, clinical) = (viewer.UserId, viewer.CanViewClinical);
        var requests = await ChangeRequestVisibility.VisibleAsync(db, userId, viewer.CanApprove, cancellationToken);
        var notices = db.InAppNotifications.AsNoTracking()
            .Where(n => n.UserId == userId && requests.Any(r => r.Id == n.MedicalRequestId));
        return viewer.CanViewCommunication
            ? notices.Where(n => n.ThreadId == null
                || db.CommunicationThreads.Any(t => t.Id == n.ThreadId && (clinical || t.Sensitivity == ThreadSensitivity.Standard)))
            : notices.Where(n => n.Kind != NotificationKind.Mention && n.Kind != NotificationKind.ApproverNotified && n.Kind != NotificationKind.Broadcast);
    }
}
