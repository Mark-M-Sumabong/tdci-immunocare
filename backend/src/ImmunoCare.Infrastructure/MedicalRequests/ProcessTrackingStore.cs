using ImmunoCare.Domain.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// What submission adds for process tracking (medical-request-process-tracking.md, D1, change C1): the request's
/// snapshot of its purpose's active definition, or the client's default. Runs inside the submission's transaction,
/// before its save. Without any definition (not expected: the start-up sync adds them) the standard steps are kept.
/// </summary>
internal static class ProcessSnapshots
{
    public static async Task AddAsync(ImmunoCareDbContext db, MedicalRequest request, CancellationToken cancellationToken)
    {
        if (await db.MedicalRequestProcessSnapshots.AnyAsync(s => s.MedicalRequestId == request.Id, cancellationToken))
        {
            return;
        }

        var definition = await db.ProcessDefinitions.AsNoTracking()
            .Where(d => d.IsActive && (d.PurposeId == request.PurposeId || d.PurposeId == null))
            .OrderBy(d => d.PurposeId == null)
            .Select(d => new
            {
                d.Id,
                d.Version,
                Steps = d.Steps.OrderBy(s => s.SortOrder)
                    .Select(s => new ProcessStep(s.Key, s.Name, s.ResponsibleRole, s.TargetWorkingDays, s.Description, s.StartsWhen))
                    .ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);

        db.MedicalRequestProcessSnapshots.Add(new MedicalRequestProcessSnapshot
        {
            ClientId = request.ClientId,
            MedicalRequestId = request.Id,
            ProcessDefinitionId = definition?.Id,
            DefinitionVersion = definition?.Version ?? 0,
            Steps = ProcessSnapshotJson.Write(definition?.Steps ?? StandardProcessDefinition.Steps),
        });
    }
}

/// <summary>The Process Tracking tab's reads (section 15). Scoped to the current client by the query filter.</summary>
internal sealed class ProcessTrackingStore(ImmunoCareDbContext db) : IProcessTrackingStore
{
    public async Task<ProcessTrackingData?> ReadAsync(int requestId, CancellationToken cancellationToken)
    {
        var row = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new
            {
                r.CreatedAt,
                Steps = db.MedicalRequestProcessSnapshots.Where(s => s.MedicalRequestId == r.Id).Select(s => s.Steps).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        // Request actions X-8: the submitted change requests, with who submitted them. Drafts are their author's only, and
        // an edit applied at once (no approval) was never a step in the process: it's in the versions and the audit trail.
        var changeRequests = await (
                from c in db.ChangeRequests.AsNoTracking()
                where c.MedicalRequestId == requestId && c.Status != ChangeRequestStatus.Draft && c.SubmittedAt != null
                      && (c.ApprovalInstanceId != null || c.Kind == ChangeRequestKind.Escalation)
                select new Application.Approvals.ChangeRequestFact(
                    c.Id,
                    c.Kind,
                    c.Status,
                    c.ParentStepKey,
                    c.SubmittedAt!.Value,
                    c.FinishedAt,
                    db.Users.Where(u => u.Id == c.SubmittedBy).Select(u => u.DisplayName).FirstOrDefault(),
                    c.EscalationLevel))
            .ToListAsync(cancellationToken);
        return new ProcessTrackingData(row.CreatedAt, row.Steps, changeRequests)
        {
            Activities = await ActivitiesAsync(requestId, cancellationToken),
            Clarifications = await Approvals.RequestClarifications.TimesAsync(db, requestId, cancellationToken),
        };
    }

    /// <summary>Team Requests: who was made responsible, or no longer is, and the reminders to the crew member.</summary>
    private async Task<IReadOnlyList<TrackingActivityFact>> ActivitiesAsync(int requestId, CancellationToken cancellationToken)
    {
        var assignments = await db.MedicalRequestAssignments.AsNoTracking()
            .Where(a => a.MedicalRequestId == requestId)
            .Select(a => new
            {
                a.Id,
                a.AssignedAt,
                a.EndedAt,
                By = db.Users.Where(u => u.Id == a.AssignedBy).Select(u => u.DisplayName).FirstOrDefault(),
                EndedBy = db.Users.Where(u => u.Id == a.EndedBy).Select(u => u.DisplayName).FirstOrDefault(),
                Assignee = db.Users.Where(u => u.Id == a.AssigneeUserId).Select(u => u.DisplayName).FirstOrDefault(),
                // Someone else took over with the same action: the new assignment's row says so.
                Replaced = a.EndedIdempotencyKey != null && db.MedicalRequestAssignments.Any(n => n.MedicalRequestId == requestId && n.IdempotencyKey == a.EndedIdempotencyKey),
            })
            .ToListAsync(cancellationToken);
        var reminders = await db.MedicalRequestCrewReminders.AsNoTracking()
            .Where(r => r.MedicalRequestId == requestId)
            .Select(r => new TrackingActivityFact(
                TrackingActivityKind.ReminderQueued, r.Id, r.SentAt, db.Users.Where(u => u.Id == r.SentBy).Select(u => u.DisplayName).FirstOrDefault(), null))
            .ToListAsync(cancellationToken);
        return
        [
            .. assignments.Select(a => new TrackingActivityFact(TrackingActivityKind.Assigned, a.Id, a.AssignedAt, a.By, a.Assignee)),
            .. assignments.Where(a => a.EndedAt != null && !a.Replaced)
                .Select(a => new TrackingActivityFact(TrackingActivityKind.Unassigned, a.Id, a.EndedAt!.Value, a.EndedBy, a.Assignee)),
            .. reminders,
        ];
    }

    /// <summary>One query for every user (no N+1): each user's role names in the current client, sorted.</summary>
    public async Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRoleNamesAsync(
        IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        var rows = await db.UserRoles.AsNoTracking()
            .Where(ur => ids.Contains(ur.UserId))
            .Select(ur => new { ur.UserId, ur.Role!.Name })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.UserId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<string>)g.Select(r => r.Name).Distinct().Order(StringComparer.Ordinal).ToList());
    }
}
