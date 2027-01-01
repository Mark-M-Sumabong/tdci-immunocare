using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>
/// The Compliance Report's own reads, its reviews and shares (crew-medical-records.md, H1 and H3). EF queries, so the client
/// filter scopes every table to the session's company.
/// </summary>
internal sealed class ComplianceStore(ImmunoCareDbContext db) : IComplianceStore
{
    /// <summary>How many closed reviews are listed after the open ones.</summary>
    private const int ClosedShown = 20;

    private static readonly MedicalRequestStage[] Open = [.. WorkforceRequest.OpenStages];

    public async Task<ComplianceExtras> ExtrasAsync(int clientId, CancellationToken cancellationToken) => new(
        await db.MedicalRecordEntries.AsNoTracking()
            .Where(e => e.Kind == RecordEntryKind.MedicalRecord && e.Status == RecordEntryStatus.Active && e.ClinicId != null)
            .ToDictionaryAsync(e => e.Id, e => e.ClinicId!.Value, cancellationToken),
        (await db.MedicalRequests.AsNoTracking().Where(r => Open.Contains(r.Stage)).Select(r => r.CrewMemberId).Distinct().ToListAsync(cancellationToken)).ToHashSet(),
        await db.Clients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.RecordComplianceTargetPercent).SingleAsync(cancellationToken));

    public async Task<IReadOnlyList<NamedReference>> ClinicsAsync(CancellationToken cancellationToken) =>
        await db.Clinics.AsNoTracking()
            .Where(c => db.MedicalRecordEntries.Any(e => e.ClinicId == c.Id && e.Kind == RecordEntryKind.MedicalRecord && e.Status == RecordEntryStatus.Active))
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new NamedReference(c.Id, c.Name))
            .ToListAsync(cancellationToken);

    public async Task<(string Company, string User)> NamesAsync(int clientId, int userId, CancellationToken cancellationToken) => (
        await db.Clients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.Name).SingleAsync(cancellationToken),
        await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.DisplayName).SingleAsync(cancellationToken));

    public async Task<IReadOnlyList<NamedReference>> ReadersAsync(CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(u => u.IsActive
                && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsView))
                && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsViewCompliance)))
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new NamedReference(u.Id, u.DisplayName))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ReviewTaskRow>> ReviewsAsync(ReviewTaskType type, CancellationToken cancellationToken)
    {
        var tasks = db.ReviewTasks.AsNoTracking().Where(t => t.Type == type);
        List<ReviewTask> rows =
        [
            .. await tasks.Where(t => t.Status == ReviewTaskStatus.Open).OrderBy(t => t.DueOn).ThenBy(t => t.Id).ToListAsync(cancellationToken),
            .. await tasks.Where(t => t.Status != ReviewTaskStatus.Open).OrderByDescending(t => t.ClosedAt).ThenByDescending(t => t.Id).Take(ClosedShown).ToListAsync(cancellationToken),
        ];
        var ids = rows.SelectMany(t => t.ReviewerIds.Append(t.ScheduledBy)).Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);
        return
        [
            .. rows.Select(t => new ReviewTaskRow(
                t, [.. t.ReviewerIds.Where(names.ContainsKey).Select(id => names[id]).Order(StringComparer.OrdinalIgnoreCase)], names.GetValueOrDefault(t.ScheduledBy))),
        ];
    }

    public async Task<(ReviewTask Task, bool Existing)> AddReviewAsync(ReviewTask review, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        // The same key twice at once: the second waits, then finds the first's row.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"review-task-key:{review.ClientId}:{review.IdempotencyKey:N}"}, 0))", cancellationToken);
        if (await db.ReviewTasks.AsNoTracking().SingleOrDefaultAsync(t => t.IdempotencyKey == review.IdempotencyKey, cancellationToken) is { } earlier)
        {
            return (earlier, true);
        }

        db.ReviewTasks.Add(review);
        await db.SaveChangesAsync(cancellationToken);
        db.InAppNotifications.AddRange(review.ReviewerIds.Where(id => id != review.ScheduledBy).Select(id => new InAppNotification
        {
            ClientId = review.ClientId,
            UserId = id,
            Kind = NotificationKind.ComplianceReviewScheduled,
            ReviewTaskId = review.Id,
        }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (review, false);
    }

    public Task<ReviewTask?> FindReviewAsync(int id, CancellationToken cancellationToken) => db.ReviewTasks.SingleOrDefaultAsync(t => t.Id == id, cancellationToken);

    public async Task<bool> SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            db.ChangeTracker.Clear();
            return false;
        }
    }

    public async Task<int> AddShareAsync(ComplianceShare share, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        db.ComplianceShares.Add(share);
        await db.SaveChangesAsync(cancellationToken);
        db.InAppNotifications.AddRange(share.UserIds.Select(id => new InAppNotification
        {
            ClientId = share.ClientId,
            UserId = id,
            Kind = NotificationKind.ComplianceReportShared,
            ComplianceShareId = share.Id,
        }));
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return share.Id;
    }

    public Task<ComplianceShare?> FindShareAsync(int id, CancellationToken cancellationToken) =>
        db.ComplianceShares.AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, cancellationToken);
}
