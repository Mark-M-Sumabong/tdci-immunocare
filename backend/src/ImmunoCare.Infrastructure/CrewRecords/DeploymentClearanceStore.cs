using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>Deployment clearances' database work (crew-medical-records.md, E6): EF queries, so the client filter scopes every table.</summary>
internal sealed class DeploymentClearanceStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IDeploymentClearanceStore
{
    private const int MaxRecent = 10;

    public async Task<ClearanceFormFacts> FormAsync(int crewId, CancellationToken cancellationToken)
    {
        var clearances = db.DeploymentClearances.AsNoTracking().Where(c => c.CrewMemberId == crewId);
        return new ClearanceFormFacts(
            await MaxMonthsAsync(cancellationToken),
            await db.CrewMedicalProfiles.AsNoTracking()
                .Where(p => p.CrewMemberId == crewId && p.MedicalStatus == CrewMedicalStatus.FitWithRestrictions)
                .Select(p => db.MedicalRecordEntries.Where(e => e.Id == p.CurrentEntryId).Select(e => e.RestrictionSummary).FirstOrDefault())
                .SingleOrDefaultAsync(cancellationToken),
            await RecordChangeDeployments.OfferedAsync(db, crewId, cancellationToken),
            await clearances.SingleOrDefaultAsync(
                c => c.Status == DeploymentClearanceStatus.Draft || c.Status == DeploymentClearanceStatus.PendingApproval || c.Status == DeploymentClearanceStatus.Approved,
                cancellationToken),
            await clearances.Where(c => c.Status == DeploymentClearanceStatus.Issued || c.Status == DeploymentClearanceStatus.Revoked)
                .OrderByDescending(c => c.IssuedAt).ThenByDescending(c => c.Id).Take(MaxRecent).ToListAsync(cancellationToken));
    }

    public async Task<IReadOnlyList<ClearanceApproverView>> ApproversAsync(int exceptUserId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Id != exceptUserId && u.Title != null
                && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsApproveClearance))
                && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsViewClinical))
                && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsView)))
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new ClearanceApproverView(u.Id, u.DisplayName, u.Title!))
            .ToListAsync(cancellationToken);

    public Task<string?> UserNameAsync(int userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (string?)u.DisplayName).SingleOrDefaultAsync(cancellationToken);

    public Task<DeploymentClearance?> FindAsync(int id, CancellationToken cancellationToken) =>
        db.DeploymentClearances.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == id && db.CrewMembers.Any(m => m.Id == c.CrewMemberId && m.IsActive), cancellationToken);

    public async Task<ClearanceFacts> FactsAsync(DeploymentClearance clearance, CancellationToken cancellationToken)
    {
        var approval = await db.ApprovalInstances.AsNoTracking().SingleOrDefaultAsync(i => i.DeploymentClearanceId == clearance.Id, cancellationToken);
        var decision = approval is null
            ? null
            : await db.ApprovalStepDecisions.AsNoTracking().SingleOrDefaultAsync(d => d.InstanceId == approval.Id, cancellationToken);
        int?[] people = [clearance.CreatedBy, clearance.ApproverId, clearance.IssuedBy, clearance.ClosedBy];
        return new ClearanceFacts(
            await db.Clients.AsNoTracking().Where(c => c.Id == clearance.ClientId).Select(c => c.Name).SingleAsync(cancellationToken),
            await MaxMonthsAsync(cancellationToken),
            (await DraftCrews.FindAsync(db, clearance.CrewMemberId, cancellationToken))!,
            await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken),
            approval,
            decision,
            decision?.ReasonCode is not { } code
                ? null
                : await db.ChangeReasons.Where(r => r.Set == ChangeReasonSet.Rejection && r.Code == code).Select(r => r.Name).SingleOrDefaultAsync(cancellationToken) ?? code);
    }

    public Task<CrewGeneratedDocument?> DocumentAsync(int id, CancellationToken cancellationToken) =>
        db.CrewGeneratedDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.DeploymentClearanceId == id, cancellationToken);

    public async Task<IReadOnlyList<ClearanceApprovalFact>> ApprovalsAsync(int userId, bool decided, int limit, CancellationToken cancellationToken)
    {
        var rows = await (
                from c in db.DeploymentClearances.AsNoTracking()
                join m in db.CrewMembers.AsNoTracking() on c.CrewMemberId equals m.Id
                join i in db.ApprovalInstances.AsNoTracking() on c.Id equals i.DeploymentClearanceId
                let decidedAt = db.ApprovalStepDecisions.Where(d => d.InstanceId == i.Id && d.DecidedBy == userId).Select(d => (DateTimeOffset?)d.DecidedAt).FirstOrDefault()
                where m.IsActive && c.ApproverId == userId && (decided ? decidedAt != null : c.Status == DeploymentClearanceStatus.PendingApproval)
                orderby decidedAt descending, c.Id
                select new
                {
                    Clearance = c,
                    Approval = i,
                    DecidedAt = decidedAt,
                    m.EmployeeNumber,
                    CrewName = m.FamilyName + ", " + m.GivenName,
                    By = db.Users.Where(u => u.Id == c.CreatedBy).Select(u => u.DisplayName).FirstOrDefault(),
                })
            .Take(limit)
            .ToListAsync(cancellationToken);
        return
        [
            .. rows.Select(r => new ClearanceApprovalFact(
                new ClearanceApprovalItem(
                    r.Clearance.Id, r.Clearance.CrewMemberId, r.EmployeeNumber, r.CrewName, ClearanceNames.Of(r.Clearance.DeploymentType), r.Clearance.Vessel,
                    r.Clearance.JoinDate, r.Clearance.ValidUntil, r.By, r.Clearance.SubmittedAt!.Value, ClearanceNames.Of(r.Clearance.Status), null, false, r.DecidedAt),
                r.Approval)),
        ];
    }

    public async Task<IReadOnlyList<RecordUpdateReasonView>> RejectionReasonsAsync(CancellationToken cancellationToken) =>
        await db.ChangeReasons.AsNoTracking()
            .Where(r => r.Set == ChangeReasonSet.Rejection && r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new RecordUpdateReasonView(r.Code, r.Name))
            .ToListAsync(cancellationToken);

    public async Task<(DeploymentClearance Clearance, DraftCrew Crew)?> IssuedAsync(int? id, string? number, CancellationToken cancellationToken)
    {
        var clearance = await db.DeploymentClearances.AsNoTracking()
            .SingleOrDefaultAsync(
                c => (id != null ? c.Id == id : c.Number == number) && (c.Status == DeploymentClearanceStatus.Issued || c.Status == DeploymentClearanceStatus.Revoked),
                cancellationToken);
        return clearance is null ? null : (clearance, (await DraftCrews.FindAsync(db, clearance.CrewMemberId, cancellationToken))!);
    }

    public Task<SummaryVerificationFact?> SummaryAsync(string number, CancellationToken cancellationToken) => (
            from s in db.MedicalSummaries.AsNoTracking()
            join m in db.CrewMembers.AsNoTracking() on s.CrewMemberId equals m.Id
            where s.Number == number
            select new SummaryVerificationFact(s.Id, m.Id, s.Number, s.VerificationCode, s.GeneratedAt, m.EmployeeNumber, m.FamilyName + ", " + m.GivenName))
        .SingleOrDefaultAsync(cancellationToken);

    public async Task<IDeploymentClearanceSession> BeginAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Deployment clearance commands need a client.");
        return new DeploymentClearanceSession(db, await db.Database.BeginTransactionAsync(cancellationToken), clientId);
    }

    private Task<int> MaxMonthsAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId;
        return db.Clients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.ClearanceMaxMonths).SingleAsync(cancellationToken);
    }
}

internal sealed class DeploymentClearanceSession(ImmunoCareDbContext db, IDbContextTransaction transaction, int clientId) : IDeploymentClearanceSession
{
    private bool committed;

    public int ClientId => clientId;

    public async Task<bool> LockCrewAsync(int crewId, CancellationToken cancellationToken)
    {
        if (!await db.CrewMembers.AnyAsync(c => c.Id == crewId && c.IsActive, cancellationToken))
        {
            return false;
        }

        // Worked out again and saved, because the readiness is read from it.
        var profile = await CrewProfiles.LockAsync(db, clientId, crewId, cancellationToken);
        await CrewProfiles.RecalculateAsync(db, profile, await CrewRecordRules.ReadAsync(db, clientId, cancellationToken), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<DeploymentClearance?> LockAsync(int id, CancellationToken cancellationToken)
    {
        if (await db.DeploymentClearances.AsNoTracking().Where(c => c.Id == id).Select(c => (int?)c.CrewMemberId).SingleOrDefaultAsync(cancellationToken) is not { } crewId
            || !await LockCrewAsync(crewId, cancellationToken))
        {
            return null;
        }

        await db.Database
            .SqlQuery<int>($"""SELECT "Id" AS "Value" FROM "DeploymentClearances" WHERE "Id" = {id} AND "ClientId" = {clientId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return await db.DeploymentClearances.SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    public Task<DeploymentClearance?> OpenAsync(int crewId, CancellationToken cancellationToken) =>
        db.DeploymentClearances.AsNoTracking().SingleOrDefaultAsync(
            c => c.CrewMemberId == crewId
                && (c.Status == DeploymentClearanceStatus.Draft || c.Status == DeploymentClearanceStatus.PendingApproval || c.Status == DeploymentClearanceStatus.Approved),
            cancellationToken);

    public Task<ClearanceDeployment?> DeploymentAsync(int crewId, int deploymentId, CancellationToken cancellationToken) =>
        RecordChangeDeployments.In(db, crewId).Where(d => d.Id == deploymentId)
            .Select(d => new ClearanceDeployment(d.Id, d.Vessel.Name, d.Position, d.JoiningDate))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<ApprovalInstance?> ApprovalAsync(int clearanceId, CancellationToken cancellationToken) =>
        db.ApprovalInstances.SingleOrDefaultAsync(i => i.DeploymentClearanceId == clearanceId, cancellationToken);

    public async Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(CancellationToken cancellationToken) =>
        await db.ApprovalPolicies.AsNoTracking().Include(p => p.Steps).Where(p => p.ActionType == ApprovalActionType.DeploymentClearance).ToListAsync(cancellationToken);

    public Task<bool> IsRejectionReasonAsync(string code, CancellationToken cancellationToken) =>
        db.ChangeReasons.AnyAsync(r => r.Set == ChangeReasonSet.Rejection && r.Code == code && r.IsActive, cancellationToken);

    public Task<string> NextNumberAsync(int year, CancellationToken cancellationToken) => RequestNumbers.NextClearanceAsync(db, clientId, year, cancellationToken);

    public void Add(DeploymentClearance clearance) => db.DeploymentClearances.Add(clearance);

    public void Add(ApprovalInstance approval) => db.ApprovalInstances.Add(approval);

    public void Add(ApprovalStepDecision decision) => db.ApprovalStepDecisions.Add(decision);

    public void Add(CrewGeneratedDocument document) => db.CrewGeneratedDocuments.Add(document);

    public void Notify(NotificationKind kind, int clearanceId, IEnumerable<int> userIds) =>
        db.InAppNotifications.AddRange(userIds.Select(u => new InAppNotification { ClientId = clientId, UserId = u, Kind = kind, DeploymentClearanceId = clearanceId }));

    public void Add(OutboxEvent outbox, DateTimeOffset at) => db.OutboxMessages.Add(new OutboxMessage
    {
        ClientId = clientId,
        Type = outbox.Type,
        PayloadVersion = outbox.PayloadVersion,
        Payload = outbox.Payload,
        OccurredAt = at,
    });

    public async Task<IReadOnlyList<int>> VerifiersAsync(CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsVerifyClearance)))
            .OrderBy(u => u.Id).Select(u => u.Id)
            .ToListAsync(cancellationToken);

    public async Task<bool> CommitAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        committed = true;

        // What is answered afterwards is read again.
        db.ChangeTracker.Clear();
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        if (!committed)
        {
            db.ChangeTracker.Clear();
        }
    }
}
