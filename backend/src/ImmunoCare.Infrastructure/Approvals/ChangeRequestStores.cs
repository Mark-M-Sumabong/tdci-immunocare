using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.Approvals;

/// <summary>
/// Who may act on a request (decision 8 of the detail doc, widened by X-7 and T-2): its creator; once submitted, anyone
/// who can approve; its responsible person; anyone named on a step of one of its approvals, by role or by name; and anyone
/// an escalation of it was raised to, or copied to. Shared by every request-actions store. Those who may only read it, through
/// their team or as view-all, are added by <see cref="Tracking.RequestScopeReads"/>.
/// </summary>
internal static class ChangeRequestVisibility
{
    public static async Task<IQueryable<MedicalRequest>> VisibleAsync(
        ImmunoCareDbContext db, int userId, bool canApprove, CancellationToken cancellationToken)
    {
        var roleCodes = await RoleCodesAsync(db, userId, cancellationToken);
        var codes = roleCodes.ToArray();
        var named = NamedRequestIds(db, userId, codes);
        return db.MedicalRequests.AsNoTracking().Where(r =>
            r.CreatedBy == userId
            || (r.Stage != MedicalRequestStage.Draft
                && (canApprove
                    || db.MedicalRequestAssignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == userId && a.EndedAt == null)
                    || named.Contains(r.Id))));
    }

    /// <summary>The requests an approval or an escalation names the user on (X-7), by name or by one of their roles.</summary>
    public static IQueryable<int> NamedRequestIds(ImmunoCareDbContext db, int userId, string[] roleCodes) =>
        db.ApprovalInstances
            .Where(i => i.ApproverUserIds.Contains(userId) || i.ApproverRoleCodes.Any(c => roleCodes.Contains(c)))
            .Where(i => i.MedicalRequestId != null)
            .Select(i => i.MedicalRequestId!.Value)
            .Concat(db.EscalationEvents
                .Where(e => e.RecipientUserId == userId
                    || (e.RecipientRoleCode != null && roleCodes.Contains(e.RecipientRoleCode))
                    || (e.CcRoleCodes != null && e.CcRoleCodes.Any(c => roleCodes.Contains(c))))
                .Select(e => e.MedicalRequestId));

    /// <summary>
    /// The users and roles <see cref="VisibleAsync"/> lets open one submitted request by name (X-7), to check many people
    /// at once.
    /// </summary>
    public static async Task<(IReadOnlySet<int> UserIds, IReadOnlySet<string> RoleCodes)> NamedOnAsync(
        ImmunoCareDbContext db, int requestId, CancellationToken cancellationToken)
    {
        var approvals = await db.ApprovalInstances.AsNoTracking()
            .Where(i => i.MedicalRequestId == requestId)
            .Select(i => new { i.ApproverUserIds, i.ApproverRoleCodes })
            .ToListAsync(cancellationToken);
        var escalations = await db.EscalationEvents.AsNoTracking()
            .Where(e => e.MedicalRequestId == requestId)
            .Select(e => new { e.RecipientUserId, e.RecipientRoleCode, e.CcRoleCodes })
            .ToListAsync(cancellationToken);
        return (
            approvals.SelectMany(a => a.ApproverUserIds).Concat(escalations.Select(e => e.RecipientUserId).OfType<int>()).ToHashSet(),
            approvals.SelectMany(a => a.ApproverRoleCodes)
                .Concat(escalations.Select(e => e.RecipientRoleCode).OfType<string>())
                .Concat(escalations.SelectMany(e => e.CcRoleCodes ?? []))
                .ToHashSet(StringComparer.Ordinal));
    }

    public static async Task<IReadOnlyList<EscalationLevel>> EscalationLevelsAsync(ImmunoCareDbContext db, CancellationToken cancellationToken) =>
        await db.EscalationLevels.AsNoTracking().Where(l => l.IsActive).OrderBy(l => l.Level).ToListAsync(cancellationToken);

    public static async Task<IReadOnlyList<EscalationEvent>> EscalationEventsAsync(ImmunoCareDbContext db, int changeRequestId, CancellationToken cancellationToken) =>
        await db.EscalationEvents.AsNoTracking()
            .Where(e => e.ChangeRequestId == changeRequestId)
            .OrderBy(e => e.ActedAt).ThenBy(e => e.Id)
            .ToListAsync(cancellationToken);

    public static async Task<IReadOnlySet<string>> RoleCodesAsync(ImmunoCareDbContext db, int userId, CancellationToken cancellationToken) =>
        (await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId)
            .Select(ur => ur.Role!.Code)
            .ToListAsync(cancellationToken))
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>The active users of the client who fit a step (decision 1): its role's holders, or the named user.</summary>
    public static async Task<IReadOnlyList<int>> ApproverUserIdsAsync(ImmunoCareDbContext db, ApprovalStepSpec step, CancellationToken cancellationToken) =>
        step.ApproverKind switch
        {
            ApproverKind.Role when step.RoleCode is { } code => await (
                    from ur in db.UserRoles.AsNoTracking()
                    where ur.Role!.Code == code
                    join u in db.Users on ur.UserId equals u.Id
                    where u.IsActive
                    select ur.UserId)
                .Distinct()
                .OrderBy(id => id)
                .ToListAsync(cancellationToken),
            ApproverKind.User when step.UserId is { } id => await db.Users.AsNoTracking()
                .Where(u => u.Id == id && u.IsActive)
                .Select(u => u.Id)
                .ToListAsync(cancellationToken),
            _ => [],
        };
}

/// <summary>The change request commands' database work: one transaction for the current client.</summary>
internal sealed class ChangeRequestStore(ImmunoCareDbContext db, ICurrentClient currentClient, ICurrentPermissions permissions) : IChangeRequestStore
{
    public async Task<IChangeRequestSession> BeginAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Change requests need a client.");
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new ChangeRequestSession(db, transaction, clientId, permissions.Has(Permissions.MedicalRequestsApprove));
    }
}

/// <summary>
/// One command's transaction; disposing it without committing rolls everything back. Every change request command
/// locks its request's row (<c>FOR UPDATE</c>) before it reads what it changes, so commands on one request run one at a
/// time in a single lock order, and each sees the one before it. The partial unique indexes are the backstop.
/// </summary>
internal sealed class ChangeRequestSession(ImmunoCareDbContext db, IDbContextTransaction transaction, int clientId, bool canApprove) : IChangeRequestSession
{
    private bool committed;

    public async Task<ChangeRequestTarget?> RequestAsync(int requestId, int userId, CancellationToken cancellationToken)
    {
        if (!await LockRequestAsync(requestId, cancellationToken))
        {
            return null;
        }

        var visible = await ChangeRequestVisibility.VisibleAsync(db, userId, canApprove, cancellationToken);
        return await visible.Where(r => r.Id == requestId)
            .Select(r => new ChangeRequestTarget(r.Id, r.ClientId, r.Stage, r.Version, r.CreatedBy))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<ChangeRequest?> ChangeRequestAsync(int changeRequestId, CancellationToken cancellationToken)
    {
        var requestId = await db.ChangeRequests.AsNoTracking()
            .Where(c => c.Id == changeRequestId).Select(c => (int?)c.MedicalRequestId).SingleOrDefaultAsync(cancellationToken);
        if (requestId is not { } id || !await LockRequestAsync(id, cancellationToken))
        {
            return null;
        }

        return await db.ChangeRequests.SingleOrDefaultAsync(c => c.Id == changeRequestId, cancellationToken);
    }

    public async Task<ChangeRequest?> ChangeRequestByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        return await db.ChangeRequests.AsNoTracking()
            .SingleOrDefaultAsync(c => c.IdempotencyKey == key || c.SubmitIdempotencyKey == key, cancellationToken);
    }

    public async Task<IReadOnlyList<(ChangeRequestKind Kind, ChangeRequestStatus Status)>> UnfinishedAsync(int requestId, int exceptId, CancellationToken cancellationToken)
    {
        var rows = await db.ChangeRequests.AsNoTracking()
            .Where(c => c.MedicalRequestId == requestId && c.Id != exceptId
                        && c.Status != ChangeRequestStatus.Applied && c.Status != ChangeRequestStatus.Rejected
                        && c.Status != ChangeRequestStatus.Withdrawn && c.Status != ChangeRequestStatus.Resolved
                        && c.Status != ChangeRequestStatus.Closed)
            .Select(c => new { c.Kind, c.Status })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => (r.Kind, r.Status))];
    }

    public Task<bool> HasDraftAsync(int requestId, ChangeRequestKind kind, int userId, int exceptId, CancellationToken cancellationToken) =>
        db.ChangeRequests.AsNoTracking().AnyAsync(
            c => c.MedicalRequestId == requestId && c.Kind == kind && c.CreatedBy == userId && c.Id != exceptId && c.Status == ChangeRequestStatus.Draft,
            cancellationToken);

    public async Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(ApprovalActionType action, CancellationToken cancellationToken) =>
        await db.ApprovalPolicies.AsNoTracking()
            .Include(p => p.Steps)
            .Where(p => p.ActionType == action)
            .OrderBy(p => p.Order).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

    public async Task<ApprovalInstance?> InstanceAsync(int instanceId, CancellationToken cancellationToken)
    {
        var requestId = await db.ApprovalInstances.AsNoTracking()
            .Where(i => i.Id == instanceId).Select(i => i.MedicalRequestId).SingleOrDefaultAsync(cancellationToken);
        if (requestId is not { } id || !await LockRequestAsync(id, cancellationToken))
        {
            return null;
        }

        return await db.ApprovalInstances.SingleOrDefaultAsync(i => i.Id == instanceId, cancellationToken);
    }

    public async Task<ApprovalStepDecision?> DecisionByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        return await db.ApprovalStepDecisions.AsNoTracking().SingleOrDefaultAsync(d => d.IdempotencyKey == key, cancellationToken);
    }

    public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.RoleCodesAsync(db, userId, cancellationToken);

    public Task<IReadOnlyList<int>> ApproverUserIdsAsync(ApprovalStepSpec step, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.ApproverUserIdsAsync(db, step, cancellationToken);

    public Task<IReadOnlyList<EscalationLevel>> EscalationLevelsAsync(CancellationToken cancellationToken) =>
        ChangeRequestVisibility.EscalationLevelsAsync(db, cancellationToken);

    public Task<IReadOnlyList<EscalationEvent>> EscalationEventsAsync(int changeRequestId, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.EscalationEventsAsync(db, changeRequestId, cancellationToken);

    public async Task<EscalationEvent?> EscalationEventByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        return await db.EscalationEvents.AsNoTracking().SingleOrDefaultAsync(e => e.IdempotencyKey == key, cancellationToken);
    }

    public void Add(object entity) => db.Add(entity);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        committed = true;
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        if (!committed)
        {
            db.ChangeTracker.Clear();
        }
    }

    private async Task<bool> LockRequestAsync(int requestId, CancellationToken cancellationToken)
    {
        var rows = await db.Database
            .SqlQueryRaw<int>(
                """SELECT "Id" AS "Value" FROM "MedicalRequests" WHERE "Id" = @p0 AND "ClientId" = @p1 FOR UPDATE""",
                new Npgsql.NpgsqlParameter("p0", requestId),
                new Npgsql.NpgsqlParameter("p1", clientId))
            .ToListAsync(cancellationToken);
        return rows.Count > 0;
    }

    /// <summary>A retry racing the first attempt waits here, then finds its row instead of failing on the unique index.</summary>
    private async Task KeyLockAsync(Guid key, CancellationToken cancellationToken)
    {
        var name = $"change-request-key:{clientId}:{key:N}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", cancellationToken);
    }
}

/// <summary>The change request reads: EF queries, so the client filter scopes every table.</summary>
internal sealed class ChangeRequestReadStore(ImmunoCareDbContext db, ICurrentPermissions permissions) : IChangeRequestReadStore
{
    public async Task<ChangeRequestTarget?> RequestAsync(int requestId, int userId, CancellationToken cancellationToken)
    {
        var visible = await ChangeRequestVisibility.VisibleAsync(db, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        return await visible.Where(r => r.Id == requestId)
            .Select(r => new ChangeRequestTarget(r.Id, r.ClientId, r.Stage, r.Version, r.CreatedBy))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ChangeRequest>> ForRequestAsync(int requestId, CancellationToken cancellationToken) =>
        await db.ChangeRequests.AsNoTracking().Where(c => c.MedicalRequestId == requestId).ToListAsync(cancellationToken);

    public Task<ChangeRequest?> ChangeRequestAsync(int changeRequestId, CancellationToken cancellationToken) =>
        db.ChangeRequests.AsNoTracking().SingleOrDefaultAsync(c => c.Id == changeRequestId, cancellationToken);

    public async Task<IReadOnlyList<ApprovalInstance>> InstancesAsync(IReadOnlyCollection<int> instanceIds, CancellationToken cancellationToken)
    {
        if (instanceIds.Count == 0)
        {
            return [];
        }

        var ids = instanceIds.Distinct().ToList();
        return await db.ApprovalInstances.AsNoTracking().Where(i => ids.Contains(i.Id)).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ApprovalStepDecision>> DecisionsAsync(int instanceId, CancellationToken cancellationToken) =>
        await db.ApprovalStepDecisions.AsNoTracking()
            .Where(d => d.InstanceId == instanceId)
            .OrderBy(d => d.DecidedAt).ThenBy(d => d.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ChangeRequestFileView>> AttachmentsAsync(int changeRequestId, CancellationToken cancellationToken) =>
        await (from link in db.ChangeRequestAttachments.AsNoTracking()
               where link.ChangeRequestId == changeRequestId
               join a in db.MedicalRequestAttachments on link.AttachmentId equals a.Id
               where a.DeletedAt == null
               orderby a.CreatedAt, a.Id
               select new ChangeRequestFileView(a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.CreatedAt))
            .ToListAsync(cancellationToken);

    public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.RoleCodesAsync(db, userId, cancellationToken);

    public async Task<IReadOnlyDictionary<string, string>> RoleNamesAsync(CancellationToken cancellationToken) =>
        await db.Roles.AsNoTracking().ToDictionaryAsync(r => r.Code, r => r.Name, StringComparer.Ordinal, cancellationToken);

    public async Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        return ids.Count == 0
            ? new Dictionary<int, string>()
            : await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);
    }

    public Task<IReadOnlyList<int>> ApproverUserIdsAsync(ApprovalStepSpec step, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.ApproverUserIdsAsync(db, step, cancellationToken);

    public Task<IReadOnlyList<EscalationLevel>> EscalationLevelsAsync(CancellationToken cancellationToken) =>
        ChangeRequestVisibility.EscalationLevelsAsync(db, cancellationToken);

    public Task<IReadOnlyList<EscalationEvent>> EscalationEventsAsync(int changeRequestId, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.EscalationEventsAsync(db, changeRequestId, cancellationToken);

    public async Task<IReadOnlyDictionary<int, DateTimeOffset>> EscalationNoticesAsync(int changeRequestId, CancellationToken cancellationToken) =>
        await db.InAppNotifications.AsNoTracking()
            .Where(n => n.ChangeRequestId == changeRequestId && n.Kind == Domain.Communication.NotificationKind.EscalationRaised)
            .GroupBy(n => n.UserId)
            .Select(g => new { UserId = g.Key, At = g.Max(n => n.CreatedAt) })
            .ToDictionaryAsync(n => n.UserId, n => n.At, cancellationToken);

    public async Task<IReadOnlyList<ChangeReason>> ReasonsAsync(ChangeReasonSet set, CancellationToken cancellationToken) =>
        await db.ChangeReasons.AsNoTracking()
            .Where(r => r.Set == set && r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Code)
            .ToListAsync(cancellationToken);

    public Task<IReadOnlyList<RescheduleReasonView>> RescheduleReasonsAsync(CancellationToken cancellationToken) =>
        ScheduleOptionsStore.ReasonsAsync(db, cancellationToken);

    public Task<IReadOnlyList<CancelReasonView>> CancelReasonsAsync(CancellationToken cancellationToken) =>
        RequestActionStore.ReasonsAsync(db, cancellationToken);
}

/// <summary>The approvals queue's reads (decision 4).</summary>
internal sealed class ApprovalQueueStore(ImmunoCareDbContext db, Application.MedicalRequests.IWorkingCalendars calendars) : IApprovalQueueStore
{
    public async Task<IReadOnlyList<ApprovalQueueFact>> PendingAsync(Approver approver, CancellationToken cancellationToken)
    {
        // The database narrows to approvals naming this person; ApprovalQueue.Pending decides exactly.
        var codes = approver.RoleCodes.ToArray();
        var userId = approver.UserId;
        var rows = await (
                from i in db.ApprovalInstances.AsNoTracking()
                where i.Status == ApprovalInstanceStatus.Pending
                      && (i.ApproverUserIds.Contains(userId) || i.ApproverRoleCodes.Any(c => codes.Contains(c)))
                join c in db.ChangeRequests.AsNoTracking() on i.ChangeRequestId equals c.Id
                where c.Status == ChangeRequestStatus.PendingApproval
                join r in db.MedicalRequests.AsNoTracking() on i.MedicalRequestId equals r.Id
                select new
                {
                    Instance = i,
                    ChangeRequest = c,
                    Number = r.SubmissionNumber ?? r.RequestNumber,
                    r.CrewMemberId,
                    Crew = r.CrewMember.FamilyName + ", " + r.CrewMember.GivenName,
                    SubmittedByName = db.Users.Where(u => u.Id == c.SubmittedBy).Select(u => u.DisplayName).FirstOrDefault(),
                })
            .ToListAsync(cancellationToken);
        var reasons = await ReasonNamesAsync(rows.Count > 0, cancellationToken);
        return [.. rows.Select(r => new ApprovalQueueFact(
            r.Instance, r.ChangeRequest, new ApprovalQueueSubject(r.Number, r.CrewMemberId, r.Crew, r.SubmittedByName, ReasonName(reasons, r.ChangeRequest))))];
    }

    public async Task<IReadOnlyList<EscalationQueueFact>> EscalationsAsync(Approver approver, CancellationToken cancellationToken)
    {
        // Any level that named this person; ApprovalQueue.Pending keeps the escalations they have now.
        var codes = approver.RoleCodes.ToArray();
        var userId = approver.UserId;
        var rows = await (
                from c in db.ChangeRequests.AsNoTracking()
                where c.Kind == ChangeRequestKind.Escalation
                      && (c.Status == ChangeRequestStatus.Open || c.Status == ChangeRequestStatus.InReview)
                      && db.EscalationEvents.Any(e => e.ChangeRequestId == c.Id
                          && (e.RecipientUserId == userId || (e.RecipientRoleCode != null && codes.Contains(e.RecipientRoleCode))))
                join r in db.MedicalRequests.AsNoTracking() on c.MedicalRequestId equals r.Id
                select new
                {
                    ChangeRequest = c,
                    Number = r.SubmissionNumber ?? r.RequestNumber,
                    r.CrewMemberId,
                    Crew = r.CrewMember.FamilyName + ", " + r.CrewMember.GivenName,
                    SubmittedByName = db.Users.Where(u => u.Id == c.SubmittedBy).Select(u => u.DisplayName).FirstOrDefault(),
                })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var ids = rows.Select(r => r.ChangeRequest.Id).ToList();
        var assigned = (await db.EscalationEvents.AsNoTracking()
                .Where(e => ids.Contains(e.ChangeRequestId) && (e.Kind == EscalationEventKind.Opened || e.Kind == EscalationEventKind.EscalatedFurther))
                .ToListAsync(cancellationToken))
            .ToLookup(e => e.ChangeRequestId);
        var reasons = await ReasonNamesAsync(true, cancellationToken);
        return [.. rows.Select(r => new EscalationQueueFact(
            r.ChangeRequest,
            EscalationAssignment.Current(assigned[r.ChangeRequest.Id])!,
            new ApprovalQueueSubject(r.Number, r.CrewMemberId, r.Crew, r.SubmittedByName, ReasonName(reasons, r.ChangeRequest))))];
    }

    public async Task<IReadOnlyList<ApprovalDecidedItem>> DecidedByAsync(int userId, int limit, CancellationToken cancellationToken) =>
        await (from d in db.ApprovalStepDecisions.AsNoTracking()
               where d.DecidedBy == userId && d.Decision != ApprovalDecisionKind.Commented
               join i in db.ApprovalInstances on d.InstanceId equals i.Id
               join c in db.ChangeRequests on i.ChangeRequestId equals c.Id
               join r in db.MedicalRequests on i.MedicalRequestId equals r.Id
               orderby d.DecidedAt descending, d.Id descending
               select new ApprovalDecidedItem(i.Id, d.Level, d.Decision, c.Id, c.Kind, r.Id, r.SubmissionNumber ?? r.RequestNumber, r.CrewMemberId,
                   r.CrewMember.FamilyName + ", " + r.CrewMember.GivenName, d.DecidedAt))
            .Take(limit)
            .ToListAsync(cancellationToken);

    public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.RoleCodesAsync(db, userId, cancellationToken);

    public Task<Application.MedicalRequests.WorkingCalendar> CalendarAsync(CancellationToken cancellationToken) => calendars.GetAsync(cancellationToken);

    /// <summary>Every reason's name by kind and code, deactivated ones too. A few short lists, read only when there is something to name.</summary>
    private async Task<IReadOnlyDictionary<(ChangeRequestKind, string), string>> ReasonNamesAsync(bool needed, CancellationToken cancellationToken)
    {
        var names = new Dictionary<(ChangeRequestKind, string), string>();
        if (!needed)
        {
            return names;
        }

        foreach (var r in await db.ChangeReasons.AsNoTracking().Select(r => new { r.Set, r.Code, r.Name }).ToListAsync(cancellationToken))
        {
            if (Enum.TryParse<ChangeRequestKind>(r.Set.ToString(), out var kind))
            {
                names[(kind, r.Code)] = r.Name;
            }
        }

        foreach (var r in await db.RescheduleReasons.AsNoTracking().Select(r => new { r.Code, r.Name }).ToListAsync(cancellationToken))
        {
            names[(ChangeRequestKind.Reschedule, r.Code)] = r.Name;
        }

        foreach (var r in await db.CancelReasons.AsNoTracking().Select(r => new { r.Code, r.Name }).ToListAsync(cancellationToken))
        {
            names[(ChangeRequestKind.Cancellation, r.Code)] = r.Name;
        }

        return names;
    }

    private static string? ReasonName(IReadOnlyDictionary<(ChangeRequestKind, string), string> names, ChangeRequest change) =>
        change.ReasonCode is { } code ? names.GetValueOrDefault((change.Kind, code), code) : null;
}
