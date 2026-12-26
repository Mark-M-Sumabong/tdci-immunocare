using ImmunoCare.Application.Tracking;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Tracking;

/// <summary>The tracking flow's own reads (medical-request-tracking.md, section 4.2). The query filter keeps them to the session's company.</summary>
internal sealed class RequestTrackingViewStore(ImmunoCareDbContext db) : IRequestTrackingViewStore
{
    public Task<TrackingAssigneeView?> AssigneeAsync(int requestId, CancellationToken cancellationToken) =>
        db.MedicalRequestAssignments.AsNoTracking()
            .Where(a => a.MedicalRequestId == requestId && a.EndedAt == null)
            .Select(a => new TrackingAssigneeView(
                a.AssigneeUserId, db.Users.Where(u => u.Id == a.AssigneeUserId).Select(u => u.DisplayName).FirstOrDefault(), a.AssignedAt))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<AssignmentHistoryRowView>> AssignmentsAsync(int requestId, CancellationToken cancellationToken) =>
        await db.MedicalRequestAssignments.AsNoTracking()
            .Where(a => a.MedicalRequestId == requestId)
            .OrderByDescending(a => a.AssignedAt).ThenByDescending(a => a.Id)
            .Select(a => new AssignmentHistoryRowView(
                db.Users.Where(u => u.Id == a.AssigneeUserId).Select(u => u.DisplayName).FirstOrDefault(),
                a.AssignedAt,
                db.Users.Where(u => u.Id == a.AssignedBy).Select(u => u.DisplayName).FirstOrDefault(),
                a.EndedAt,
                db.Users.Where(u => u.Id == a.EndedBy).Select(u => u.DisplayName).FirstOrDefault(),
                a.Note))
            .ToListAsync(cancellationToken);

    public Task<DateTimeOffset?> LastReminderAtAsync(int requestId, CancellationToken cancellationToken) =>
        db.MedicalRequestCrewReminders.AsNoTracking()
            .Where(r => r.MedicalRequestId == requestId)
            .MaxAsync(r => (DateTimeOffset?)r.SentAt, cancellationToken);

    public async Task<IReadOnlyList<TrackingLinkView>> LinksAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var links = await db.MedicalRequestLinks.AsNoTracking()
            .Where(l => (l.FromRequestId == requestId || l.ToRequestId == requestId) && l.RemovedAt == null)
            .OrderBy(l => l.Id)
            .ToListAsync(cancellationToken);
        if (links.Count == 0)
        {
            return [];
        }

        // A link never shows a request the viewer can't open.
        var others = links.Select(l => l.OtherThan(requestId)).Distinct().ToList();
        var accessible = await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken);
        var visible = await (
                from r in accessible
                where others.Contains(r.Id)
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                select new { r.Id, Number = r.SubmissionNumber ?? r.RequestNumber, r.Stage, ServiceType = p.Name })
            .ToDictionaryAsync(r => r.Id, cancellationToken);
        return
        [
            .. links
                .Where(l => visible.ContainsKey(l.OtherThan(requestId)))
                .Select(l =>
                {
                    var other = visible[l.OtherThan(requestId)];
                    return new TrackingLinkView(l.Id, RequestLinkRelations.Of(l, requestId), other.Id, other.Number, other.Stage, other.ServiceType);
                }),
        ];
    }
}
