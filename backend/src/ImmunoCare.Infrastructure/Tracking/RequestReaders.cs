using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Tracking;

/// <summary>
/// Who can open one request, for telling people about it: mentions, outgoing updates and the outbox dispatcher. From the
/// users' roles now, not from a signed-in session. The query filter keeps it to the scope's client.
/// </summary>
internal static class RequestReaders
{
    /// <summary>What each of these users may do; none for a request the client doesn't have.</summary>
    public static async Task<IReadOnlyList<MentionCandidate>> CandidatesAsync(
        ImmunoCareDbContext db, int requestId, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var ids = userIds.Distinct().ToList();
        var request = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new
            {
                r.CreatedBy,
                r.SubmittedBy,
                r.Stage,
                r.RequestingUnitId,
                AssigneeUserId = db.MedicalRequestAssignments
                    .Where(a => a.MedicalRequestId == r.Id && a.EndedAt == null)
                    .Select(a => (int?)a.AssigneeUserId)
                    .FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return [];
        }

        var users = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.IsActive })
            .ToListAsync(cancellationToken);
        var granted = await PermissionsOfAsync(db, ids, cancellationToken);
        var roles = (await db.UserRoles.AsNoTracking()
                .Where(ur => ids.Contains(ur.UserId))
                .Select(ur => new { ur.UserId, ur.Role!.Code })
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.UserId, r => r.Code);
        // The same rule as opening it: approvers and escalation recipients (request actions, X-7), the responsible person,
        // the unit's team and view-all (Team Requests, T-1) too.
        var named = await ChangeRequestVisibility.NamedOnAsync(db, requestId, cancellationToken);
        // Whoever a clarification was sent to reads it, without its clinical information (request actions, X-20).
        var asked = (await db.RequestClarifications.AsNoTracking()
                .Where(c => c.MedicalRequestId == requestId && c.Status != ClarificationStatus.Draft)
                .SelectMany(c => c.Recipients.Select(r => r.UserId))
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var team = (await db.RequestingUnitMembers.AsNoTracking()
                .Where(m => m.RequestingUnitId == request.RequestingUnitId && ids.Contains(m.UserId))
                .Select(m => m.UserId)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        return users
            .Select(u =>
            {
                var has = granted[u.Id].ToHashSet();
                var facts = new RequestAccessFacts(
                    request.Stage, request.CreatedBy, request.SubmittedBy, request.RequestingUnitId, request.AssigneeUserId,
                    named.UserIds.Contains(u.Id) || roles[u.Id].Any(named.RoleCodes.Contains))
                {
                    ClarificationSentToViewer = asked.Contains(u.Id),
                };
                var viewer = new RequestScopeViewer(
                    u.Id,
                    has.Contains(Permissions.MedicalRequestsApprove),
                    has.Contains(Permissions.MedicalRequestsViewTeam),
                    has.Contains(Permissions.MedicalRequestsViewAll),
                    team.Contains(u.Id) ? [request.RequestingUnitId] : []);
                var opens = has.Contains(Permissions.MedicalRequestsView) && RequestAccessRules.For(facts, viewer) != RequestAccess.None;
                return new MentionCandidate(
                    u.Id, u.IsActive, opens, has.Contains(Permissions.MedicalRequestsViewCommunication),
                    has.Contains(Permissions.MedicalRequestsViewClinicalDocuments) && !RequestAccessRules.OnlyThroughClarification(facts, viewer));
            })
            .ToList();
    }

    /// <summary>The active users who can approve requests; none for a draft.</summary>
    public static async Task<IReadOnlyList<int>> ApproverUserIdsAsync(ImmunoCareDbContext db, int requestId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(u => u.IsActive
                        && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsApprove))
                        && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsView))
                        && db.MedicalRequests.Any(r => r.Id == requestId && r.Stage != MedicalRequestStage.Draft))
            .OrderBy(u => u.Id)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

    private static async Task<ILookup<int, string>> PermissionsOfAsync(
        ImmunoCareDbContext db, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        var rows = await db.UserRoles.AsNoTracking()
            .Where(ur => userIds.Contains(ur.UserId))
            .SelectMany(ur => ur.Role!.Permissions.Select(p => new { ur.UserId, p.Permission }))
            .Distinct()
            .ToListAsync(cancellationToken);
        return rows.ToLookup(r => r.UserId, r => r.Permission);
    }
}
