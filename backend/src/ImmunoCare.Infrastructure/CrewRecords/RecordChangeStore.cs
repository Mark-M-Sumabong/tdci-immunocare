using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>The database work of record updates and next reviews (crew-medical-records.md, E2 and E8).</summary>
internal sealed class RecordChangeStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRecordChangeStore
{
    private const int MaxRecent = 10;

    public async Task<IRecordChangeSession> BeginAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Record updates need a client.");
        return new RecordChangeSession(db, await db.Database.BeginTransactionAsync(cancellationToken), clientId);
    }

    public async Task<RecordChangeOptionsFacts?> OptionsAsync(int crewId, int userId, bool all, CancellationToken cancellationToken)
    {
        if (await DraftCrews.FindAsync(db, crewId, cancellationToken) is not { IsActive: true } crew)
        {
            return null;
        }

        var updates = db.RecordUpdates.AsNoTracking().Where(u => u.CrewMemberId == crewId);
        var pending = await updates.Where(u => u.Status == RecordChangeStatus.PendingApproval).Select(u => new { u.CertificateId, u.EntryId }).ToListAsync(cancellationToken);
        var recent = await updates.Where(u => u.Status != RecordChangeStatus.Draft && (all || u.CreatedBy == userId))
            .OrderByDescending(u => u.SubmittedAt).ThenByDescending(u => u.Id).Take(MaxRecent)
            .Select(u => new { u.Id, u.Number, u.Type, u.Status, u.SubmittedAt, By = db.Users.Where(n => n.Id == u.CreatedBy).Select(n => n.DisplayName).FirstOrDefault() })
            .ToListAsync(cancellationToken);
        return new RecordChangeOptionsFacts(
            crew,
            await updates.Where(u => u.Status == RecordChangeStatus.Draft && u.CreatedBy == userId).Select(u => (int?)u.Id).SingleOrDefaultAsync(cancellationToken),
            await db.CrewCertificates.AsNoTracking().Include(c => c.Entry)
                .Where(c => c.CrewMemberId == crewId && c.State == CertificateState.Current).ToListAsync(cancellationToken),
            await db.MedicalRecordEntries.AsNoTracking()
                .Where(e => e.CrewMemberId == crewId && e.Kind == RecordEntryKind.MedicalRecord && e.Status == RecordEntryStatus.Active).ToListAsync(cancellationToken),
            pending.Select(p => p.CertificateId).OfType<int>().ToHashSet(),
            pending.Select(p => p.EntryId).OfType<int>().ToHashSet(),
            await db.CrewCertificateTypes.AsNoTracking().ToListAsync(cancellationToken),
            await db.RecordUpdateReasons.AsNoTracking().Where(r => r.IsActive).OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
                .Select(r => new RecordUpdateReasonView(r.Code, r.Name)).ToListAsync(cancellationToken),
            await RecordChangeDeployments.OfferedAsync(db, crewId, cancellationToken),
            await db.RecordUpdateRequests.AsNoTracking().Where(r => r.CrewMemberId == crewId && r.Status == RecordUpdateStatus.Open)
                .Select(r => new DraftUpdateRequestView(r.Id, r.ReasonCode, r.DueDate)).SingleOrDefaultAsync(cancellationToken),
            [.. recent.Select(u => new RecordChangeListItem(u.Id, u.Number!, RecordChangeNames.Of(u.Type), RecordChangeNames.Of(u.Status), u.SubmittedAt!.Value, u.By))]);
    }

    public async Task<IReadOnlyList<RecordChangeApprovalFact>> ApprovalsAsync(Approver approver, bool decided, int limit, CancellationToken cancellationToken)
    {
        // The database narrows to approvals naming this person; the service decides exactly.
        var codes = approver.RoleCodes.ToArray();
        var userId = approver.UserId;
        var approvals = db.ApprovalInstances.AsNoTracking().Where(i => i.RecordUpdateId != null);
        var ids = decided
            ? await db.ApprovalStepDecisions.AsNoTracking()
                .Where(d => d.DecidedBy == userId && d.Decision != ApprovalDecisionKind.Commented && approvals.Any(i => i.Id == d.InstanceId))
                .GroupBy(d => d.InstanceId)
                .Select(g => new { Id = g.Key, At = g.Max(d => d.DecidedAt) })
                .OrderByDescending(d => d.At).ThenByDescending(d => d.Id).Take(limit)
                .ToDictionaryAsync(d => d.Id, d => (DateTimeOffset?)d.At, cancellationToken)
            : await approvals
                .Where(i => i.Status == ApprovalInstanceStatus.Pending && (i.ApproverUserIds.Contains(userId) || i.ApproverRoleCodes.Any(c => codes.Contains(c))))
                .Select(i => i.Id).ToDictionaryAsync(id => id, _ => (DateTimeOffset?)null, cancellationToken);
        if (ids.Count == 0)
        {
            return [];
        }

        var wanted = ids.Keys.ToArray();
        var rows = await (
                from i in approvals
                where wanted.Contains(i.Id)
                join u in db.RecordUpdates.AsNoTracking() on i.RecordUpdateId equals u.Id
                join c in db.CrewMembers.AsNoTracking() on u.CrewMemberId equals c.Id
                select new
                {
                    Approval = i,
                    Update = u,
                    c.EmployeeNumber,
                    CrewName = c.FamilyName + ", " + c.GivenName,
                    // The certificate it changes, or for a new one the type that was entered.
                    Subject = u.EntryId != null
                        ? null
                        : db.CrewCertificates
                            .Where(k => k.Id == u.CertificateId || (u.CertificateId == null && k.Entry.RecordUpdateId == u.Id))
                            .Select(k => db.CrewCertificateTypes.Where(t => t.Id == k.CertificateTypeId).Select(t => t.Name).FirstOrDefault())
                            .FirstOrDefault(),
                    Reason = db.RecordUpdateReasons.Where(r => r.Code == u.ReasonCode).Select(r => r.Name).FirstOrDefault(),
                    By = db.Users.Where(n => n.Id == u.CreatedBy).Select(n => n.DisplayName).FirstOrDefault(),
                })
            .ToListAsync(cancellationToken);
        return
        [
            .. rows.Select(r => new RecordChangeApprovalFact(
                    new RecordChangeApprovalItem(
                        r.Update.Id, r.Update.Number!, r.Update.CrewMemberId, r.EmployeeNumber, r.CrewName, RecordChangeNames.Of(r.Update.Type), r.Subject,
                        r.Reason ?? r.Update.ReasonCode, RecordChangeNames.Of(r.Update.Priority), r.Update.NeededBy, r.By, r.Update.SubmittedAt!.Value,
                        RecordChangeNames.Of(r.Update.Status), null, false, ids[r.Approval.Id]),
                    r.Approval,
                    r.Update.CreatedBy))
                .OrderByDescending(f => f.Item.DecidedAt).ThenByDescending(f => f.Approval.Id),
        ];
    }

    public async Task<IReadOnlyList<RecordUpdateReasonView>> RejectionReasonsAsync(CancellationToken cancellationToken) =>
        await db.ChangeReasons.AsNoTracking()
            .Where(r => r.Set == ChangeReasonSet.Rejection && r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new RecordUpdateReasonView(r.Code, r.Name))
            .ToListAsync(cancellationToken);

    public Task<IReadOnlySet<string>> RoleCodesAsync(int userId, CancellationToken cancellationToken) =>
        ChangeRequestVisibility.RoleCodesAsync(db, userId, cancellationToken);
}

/// <summary>The crew member's assignments an update can be needed for.</summary>
internal static class RecordChangeDeployments
{
    public static IQueryable<CrewDeployment> In(ImmunoCareDbContext db, int crewId) => db.CrewDeployments.AsNoTracking()
        .Where(d => d.CrewMemberId == crewId && (d.Status == DeploymentStatus.Onboard || d.Status == DeploymentStatus.Planned));

    public static async Task<IReadOnlyList<RecordChangeDeploymentView>> OfferedAsync(ImmunoCareDbContext db, int crewId, CancellationToken cancellationToken) =>
        await ViewsAsync(In(db, crewId).OrderBy(d => d.JoiningDate).ThenBy(d => d.Id), cancellationToken);

    /// <summary>One an update names, whatever became of it.</summary>
    public static async Task<RecordChangeDeploymentView?> NamedAsync(ImmunoCareDbContext db, int? id, CancellationToken cancellationToken) =>
        id is null ? null : (await ViewsAsync(db.CrewDeployments.AsNoTracking().Where(d => d.Id == id), cancellationToken)).SingleOrDefault();

    private static async Task<IReadOnlyList<RecordChangeDeploymentView>> ViewsAsync(IQueryable<CrewDeployment> deployments, CancellationToken cancellationToken) =>
    [
        .. (await deployments.Select(d => new { d.Id, d.Vessel.Name, d.Status, d.JoiningDate }).ToListAsync(cancellationToken))
            .Select(d => new RecordChangeDeploymentView(d.Id, d.Name, CrewAssignments.Of(d.Status), d.JoiningDate)),
    ];
}

internal sealed class RecordChangeSession(ImmunoCareDbContext context, IDbContextTransaction transaction, int client)
    : RecordDraftSession(context, transaction, client), IRecordChangeSession
{
    public async Task<int?> OpenChangeAsync(int crewId, int userId, CancellationToken cancellationToken)
    {
        await Db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"record-change:{ClientId}:{userId}:{crewId}"}, 0))", cancellationToken);
        return await Db.RecordUpdates.AsNoTracking()
            .Where(u => u.CrewMemberId == crewId && u.CreatedBy == userId && u.Status == RecordChangeStatus.Draft)
            .Select(u => (int?)u.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<RecordUpdate?> LockChangeAsync(int id, bool withCrew, CancellationToken cancellationToken)
    {
        if (withCrew)
        {
            if (await Db.RecordUpdates.AsNoTracking().Where(u => u.Id == id).Select(u => (int?)u.CrewMemberId).SingleOrDefaultAsync(cancellationToken) is not { } crewId)
            {
                return null;
            }

            await LockProfileAsync(crewId, cancellationToken);
        }

        await Db.Database
            .SqlQuery<int>($"""SELECT "Id" AS "Value" FROM "RecordUpdates" WHERE "Id" = {id} AND "ClientId" = {ClientId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return await Db.RecordUpdates.SingleOrDefaultAsync(u => u.Id == id, cancellationToken);
    }

    public async Task<RecordChangeState> ReadChangeAsync(RecordUpdate update, CancellationToken cancellationToken)
    {
        var entryId = await Db.MedicalRecordEntries.Where(e => e.RecordUpdateId == update.Id).Select(e => e.Id).SingleAsync(cancellationToken);
        var record = await ReadAsync(entryId, cancellationToken);
        var approval = await Db.ApprovalInstances.SingleOrDefaultAsync(i => i.RecordUpdateId == update.Id, cancellationToken);
        var decisions = approval is null
            ? []
            : await Db.ApprovalStepDecisions.AsNoTracking().Where(d => d.InstanceId == approval.Id).ToListAsync(cancellationToken);
        var rejection = decisions.Find(d => d.Decision == ApprovalDecisionKind.Rejected)?.ReasonCode;
        int?[] people = [update.CreatedBy, update.ClosedBy, .. decisions.Select(d => (int?)d.DecidedBy)];
        return new RecordChangeState
        {
            Update = update,
            Record = record,
            Subject = update.CertificateId is { } certificateId
                ? await Db.CrewCertificates.Include(c => c.Entry).SingleAsync(c => c.Id == certificateId, cancellationToken)
                : null,
            BaseClinicName = record.Base?.ClinicId is { } clinicId
                ? await Db.Clinics.Where(c => c.Id == clinicId).Select(c => c.Name).SingleOrDefaultAsync(cancellationToken)
                : null,
            ReasonName = await Db.RecordUpdateReasons.Where(r => r.Code == update.ReasonCode).Select(r => r.Name).SingleOrDefaultAsync(cancellationToken) ?? update.ReasonCode,
            Deployment = await RecordChangeDeployments.NamedAsync(Db, update.DeploymentId, cancellationToken),
            Approval = approval,
            Decisions = decisions,
            Names = await Db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken),
            RejectionReasonName = rejection is null
                ? null
                : await Db.ChangeReasons.Where(r => r.Set == ChangeReasonSet.Rejection && r.Code == rejection).Select(r => r.Name).SingleOrDefaultAsync(cancellationToken) ?? rejection,
        };
    }

    public Task<CrewCertificate?> CertificateAsync(int crewId, int certificateId, CancellationToken cancellationToken) =>
        Db.CrewCertificates.AsNoTracking().Include(c => c.Entry)
            .SingleOrDefaultAsync(c => c.Id == certificateId && c.CrewMemberId == crewId && c.State == CertificateState.Current, cancellationToken);

    public Task<bool> IsPendingAsync(int? certificateId, int? entryId, CancellationToken cancellationToken) =>
        Db.RecordUpdates.AnyAsync(
            u => u.Status == RecordChangeStatus.PendingApproval
                && ((certificateId != null && u.CertificateId == certificateId) || (entryId != null && u.EntryId == entryId)),
            cancellationToken);

    public Task<bool> IsActiveReasonAsync(string code, CancellationToken cancellationToken) =>
        Db.RecordUpdateReasons.AnyAsync(r => r.Code == code && r.IsActive, cancellationToken);

    public Task<bool> IsRejectionReasonAsync(string code, CancellationToken cancellationToken) =>
        Db.ChangeReasons.AnyAsync(r => r.Set == ChangeReasonSet.Rejection && r.Code == code && r.IsActive, cancellationToken);

    public Task<bool> HasDeploymentAsync(int crewId, int deploymentId, CancellationToken cancellationToken) =>
        RecordChangeDeployments.In(Db, crewId).AnyAsync(d => d.Id == deploymentId, cancellationToken);

    public async Task<RecordUpdate?> SubmittedByAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync("submit", key, cancellationToken);
        return await Db.RecordUpdates.AsNoTracking().SingleOrDefaultAsync(u => u.SubmitKey == key, cancellationToken);
    }

    public async Task<ApprovalStepDecision?> DecidedByAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync("decide", key, cancellationToken);
        return await Db.ApprovalStepDecisions.AsNoTracking().SingleOrDefaultAsync(d => d.IdempotencyKey == key, cancellationToken);
    }

    public async Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(CancellationToken cancellationToken) =>
        await Db.ApprovalPolicies.AsNoTracking().Include(p => p.Steps).Where(p => p.ActionType == ApprovalActionType.RecordUpdate).ToListAsync(cancellationToken);

    public async Task NotifyApproversAsync(RecordUpdate update, ApprovalInstance approval, CancellationToken cancellationToken)
    {
        if (approval.Current is not { } step)
        {
            return;
        }

        var (author, named, role) = (update.CreatedBy, step.UserId, step.RoleCode);
        var users = await Db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Id != author && (named != null ? u.Id == named : u.Roles.Any(ur => ur.Role!.Code == role))
                && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsView))
                && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsViewClinical)))
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
        users.ForEach(u => Notify(NotificationKind.RecordChangeSubmitted, u, update.Id));
    }

    public void NotifyAuthor(RecordUpdate update)
    {
        if (update.CreatedBy is { } author)
        {
            Notify(NotificationKind.RecordChangeDecided, author, update.Id);
        }
    }

    private void Notify(NotificationKind kind, int userId, int updateId) =>
        Db.InAppNotifications.Add(new InAppNotification { ClientId = ClientId, UserId = userId, Kind = kind, RecordUpdateId = updateId });

    public Task<string> NextChangeNumberAsync(int year, CancellationToken cancellationToken) => RequestNumbers.NextRecordChangeAsync(Db, ClientId, year, cancellationToken);

    public async Task<bool> LockCrewAsync(int crewId, CancellationToken cancellationToken)
    {
        if (!await Db.CrewMembers.AnyAsync(c => c.Id == crewId && c.IsActive, cancellationToken))
        {
            return false;
        }

        await LockProfileAsync(crewId, cancellationToken);
        return true;
    }

    public Task<CrewMedicalReview?> TrackedReviewAsync(int crewId, CancellationToken cancellationToken) =>
        Db.CrewMedicalReviews.SingleOrDefaultAsync(r => r.CrewMemberId == crewId, cancellationToken);

    public async Task<bool> CommitChangeAsync(RecordUpdate? update, bool recalculate, CancellationToken cancellationToken)
    {
        if (!await SaveAndCommitAsync(update, recalculate, cancellationToken))
        {
            return false;
        }

        // What is answered afterwards is read again.
        Db.ChangeTracker.Clear();
        return true;
    }

    private Task KeyLockAsync(string command, Guid key, CancellationToken cancellationToken) => Db.Database.ExecuteSqlAsync(
        $"SELECT pg_advisory_xact_lock(hashtextextended({$"record-change-{command}:{ClientId}:{key:N}"}, 0))", cancellationToken);
}
