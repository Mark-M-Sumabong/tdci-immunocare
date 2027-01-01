using ImmunoCare.Application.Communication;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.Tracking;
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
                orderby n.Id descending
                select new
                {
                    Notification = n,
                    Number = db.MedicalRequests.Where(r => r.Id == n.MedicalRequestId).Select(r => r.SubmissionNumber ?? r.RequestNumber).FirstOrDefault(),
                    CrewRecord = db.RecordUpdateRequests.Where(u => u.Id == n.RecordUpdateRequestId)
                        .Select(u => new
                        {
                            u.Id,
                            u.CrewMemberId,
                            u.AssigneeUserId,
                            Number = db.CrewMembers.Where(c => c.Id == u.CrewMemberId).Select(c => c.EmployeeNumber).First(),
                            u.Status,
                        })
                        .FirstOrDefault(),
                    Summary = db.MedicalSummaries.Where(s => s.Id == n.MedicalSummaryId)
                        .Select(s => new InboxMedicalSummary(s.Id, s.Number, db.CrewMembers.Where(c => c.Id == s.CrewMemberId).Select(c => c.EmployeeNumber).First()))
                        .FirstOrDefault(),
                    RecordChange = db.RecordUpdates.Where(u => u.Id == n.RecordUpdateId)
                        .Select(u => new
                        {
                            u.Id,
                            u.Number,
                            Crew = db.CrewMembers.Where(c => c.Id == u.CrewMemberId).Select(c => c.EmployeeNumber).First(),
                            u.Status,
                            u.CreatedBy,
                        })
                        .FirstOrDefault(),
                    Clearance = db.DeploymentClearances.Where(d => d.Id == n.DeploymentClearanceId)
                        .Select(d => new
                        {
                            d.Id,
                            d.Number,
                            Crew = db.CrewMembers.Where(c => c.Id == d.CrewMemberId).Select(c => c.EmployeeNumber).First(),
                            d.Status,
                            d.CreatedBy,
                        })
                        .FirstOrDefault(),
                    Review = db.ReviewTasks.Where(t => t.Id == n.ReviewTaskId).Select(t => new InboxReviewTask(t.Id, t.DueOn, t.Status)).FirstOrDefault(),
                    ChangeRequest = db.ChangeRequests.AsNoTracking().FirstOrDefault(c => c.Id == n.ChangeRequestId),
                    Approval = db.ApprovalInstances.AsNoTracking()
                        .FirstOrDefault(i => db.ChangeRequests.Any(c => c.Id == n.ChangeRequestId && c.ApprovalInstanceId == i.Id)
                            || (n.RecordUpdateId != null && i.RecordUpdateId == n.RecordUpdateId)
                            || (n.DeploymentClearanceId != null && i.DeploymentClearanceId == n.DeploymentClearanceId)),
                    ByName = db.Users.Where(u => u.Id == n.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(),
                })
            .Take(limit)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new InboxFact(
            r.Notification, r.Number, r.ChangeRequest, r.Approval, r.ByName,
            r.CrewRecord is { } crew ? new InboxCrewRecord(crew.CrewMemberId, crew.Number, crew.Status, crew.Id, crew.AssigneeUserId == viewer.UserId) : null, r.Summary,
            r.RecordChange is { } change ? new InboxRecordChange(change.Id, change.Number ?? "", change.Crew, change.Status) : null,
            r.Clearance is { } clearance ? new InboxClearance(clearance.Id, clearance.Number, clearance.Crew, clearance.Status) : null,
            r.RecordChange?.CreatedBy ?? r.Clearance?.CreatedBy, r.Review))];
    }

    public async Task<int> UnreadAsync(InboxViewer viewer, CancellationToken cancellationToken) =>
        await (await VisibleAsync(viewer, cancellationToken)).CountAsync(n => n.ReadAt == null, cancellationToken);

    public async Task MarkReadAsync(int userId, IReadOnlyCollection<int>? ids, int? upTo, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var mine = db.InAppNotifications.Where(n => n.UserId == userId && n.ReadAt == null);
        var chosen = ids?.Distinct().ToList();
        // An escalation's older updates aren't shown, so they go with the one that is.
        mine = chosen is not null
            ? mine.Where(n => chosen.Contains(n.Id)
                || (n.Kind == NotificationKind.EscalationUpdated && db.InAppNotifications.Any(
                    k => chosen.Contains(k.Id) && k.UserId == userId && k.Kind == n.Kind && k.ChangeRequestId == n.ChangeRequestId && k.Id > n.Id)))
            : mine.Where(n => n.Id <= upTo);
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
    /// The user's own notices, without those that lead nowhere: a request they can no longer open, crew records or
    /// messages they may not see. Of an escalation's updates only the latest: each reads as the escalation stands now, so older ones would
    /// only repeat it.
    /// </summary>
    private async Task<IQueryable<InAppNotification>> VisibleAsync(InboxViewer viewer, CancellationToken cancellationToken)
    {
        var (userId, clinical, crewRecords) = (viewer.UserId, viewer.CanViewClinical, viewer.CanViewCrewRecords);
        var (verifies, compliance) = (viewer.CanVerifyClearances, viewer.CanViewCompliance);
        var requests = await RequestScopeReads.ReadableAsync(db, viewer.Requests, cancellationToken);
        var notices = db.InAppNotifications.AsNoTracking()
            .Where(n => n.UserId == userId
                && (requests.Any(r => r.Id == n.MedicalRequestId) || (crewRecords && (n.RecordUpdateRequestId != null || n.RecordUpdateId != null || n.DeploymentClearanceId != null
                    || db.MedicalSummaries.Any(s => s.Id == n.MedicalSummaryId && db.CrewMembers.Any(c => c.Id == s.CrewMemberId && c.IsActive))))
                    || (compliance && (n.ReviewTaskId != null || n.ComplianceShareId != null))
                    || (verifies && (n.Kind == NotificationKind.ClearanceIssued || n.Kind == NotificationKind.ClearanceRevoked)))
                && (n.Kind != NotificationKind.EscalationUpdated || !db.InAppNotifications.Any(
                    later => later.UserId == userId && later.Kind == n.Kind && later.ChangeRequestId == n.ChangeRequestId && later.Id > n.Id)));
        return viewer.CanViewCommunication
            ? notices.Where(n => n.ThreadId == null
                || db.CommunicationThreads.Any(t => t.Id == n.ThreadId && (clinical || t.Sensitivity == ThreadSensitivity.Standard)))
            : notices.Where(n => n.Kind != NotificationKind.Mention && n.Kind != NotificationKind.ApproverNotified && n.Kind != NotificationKind.Broadcast);
    }
}
