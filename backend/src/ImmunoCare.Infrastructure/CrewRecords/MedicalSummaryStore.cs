using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>Medical summaries' database work (crew-medical-records.md, E4): EF queries, so the client filter scopes every table.</summary>
internal sealed class MedicalSummaryStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IMedicalSummaryStore
{
    public async Task<SummarySources> SourcesAsync(int crewId, CancellationToken cancellationToken) => new(
        await db.CrewMedicalProfiles.AsNoTracking().Where(p => p.CrewMemberId == crewId).Select(p => p.CurrentEntryId).SingleOrDefaultAsync(cancellationToken),
        await db.MedicalRecordEntries.AsNoTracking().Where(e => e.CrewMemberId == crewId && e.Status == RecordEntryStatus.Active)
            .OrderBy(e => e.Id).Select(e => e.Id).ToListAsync(cancellationToken),
        await db.CrewCertificates.AsNoTracking().Where(c => c.CrewMemberId == crewId && c.State == CertificateState.Current)
            .OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(cancellationToken));

    public Task<MedicalSummary?> FindAsync(int id, CancellationToken cancellationToken) =>
        db.MedicalSummaries.AsNoTracking()
            .SingleOrDefaultAsync(s => s.Id == id && db.CrewMembers.Any(c => c.Id == s.CrewMemberId && c.IsActive), cancellationToken);

    public Task<string?> UserNameAsync(int userId, CancellationToken cancellationToken) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (string?)u.DisplayName).SingleOrDefaultAsync(cancellationToken);

    public Task<bool> IsSharedWithAsync(int id, int userId, CancellationToken cancellationToken) =>
        db.MedicalSummaryShares.AnyAsync(s => s.MedicalSummaryId == id && s.UserId == userId, cancellationToken);

    public async Task<IReadOnlyList<SummaryShareView>> SharesAsync(int id, CancellationToken cancellationToken) =>
        await db.MedicalSummaryShares.AsNoTracking()
            .Where(s => s.MedicalSummaryId == id)
            .OrderBy(s => s.SharedAt).ThenBy(s => s.Id)
            .Select(s => new SummaryShareView(
                db.Users.Where(u => u.Id == s.UserId).Select(u => u.DisplayName).First(),
                s.SharedAt,
                db.Users.Where(u => u.Id == s.SharedBy).Select(u => u.DisplayName).FirstOrDefault()))
            .ToListAsync(cancellationToken);

    public Task<CrewGeneratedDocument?> DocumentAsync(int id, SummaryLevel level, CancellationToken cancellationToken) =>
        db.CrewGeneratedDocuments.AsNoTracking().SingleOrDefaultAsync(d => d.MedicalSummaryId == id && d.Level == level, cancellationToken);

    public async Task<IReadOnlyList<SummaryRecipientView>> RecipientsAsync(int id, int exceptUserId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Id != exceptUserId && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsView)))
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new SummaryRecipientView(
                u.Id,
                u.DisplayName,
                u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsViewClinical)),
                db.MedicalSummaryShares.Any(s => s.MedicalSummaryId == id && s.UserId == u.Id)))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<SummaryTemplate>> TemplatesAsync(int userId, CancellationToken cancellationToken) =>
        await db.SummaryTemplates.AsNoTracking().Where(t => t.UserId == userId).ToListAsync(cancellationToken);

    public async Task<IMedicalSummarySession> BeginAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Medical summary commands need a client.");
        return new MedicalSummarySession(db, await db.Database.BeginTransactionAsync(cancellationToken), clientId);
    }
}

internal sealed class MedicalSummarySession(ImmunoCareDbContext db, IDbContextTransaction transaction, int clientId) : IMedicalSummarySession
{
    private bool committed;

    public int ClientId => clientId;

    public async Task<bool> LockCrewAsync(int crewId, CancellationToken cancellationToken)
    {
        if (!await db.CrewMembers.AnyAsync(c => c.Id == crewId && c.IsActive, cancellationToken))
        {
            return false;
        }

        // A profile made just now is worked out at once, like every other, and saved because the summary reads it.
        var profile = await CrewProfiles.LockAsync(db, clientId, crewId, cancellationToken);
        await CrewProfiles.RecalculateAsync(db, profile, await CrewRecordRules.ReadAsync(db, clientId, cancellationToken), cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<MedicalSummary?> ByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await LockAsync($"medical-summary-key:{clientId}:{key:N}", cancellationToken);
        return await db.MedicalSummaries.AsNoTracking().SingleOrDefaultAsync(s => s.IdempotencyKey == key, cancellationToken);
    }

    public Task<string> CompanyNameAsync(CancellationToken cancellationToken) =>
        db.Clients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.Name).SingleAsync(cancellationToken);

    public Task<string> NextNumberAsync(int year, CancellationToken cancellationToken) => RequestNumbers.NextSummaryAsync(db, clientId, year, cancellationToken);

    public async Task AddAsync(MedicalSummary summary, IReadOnlyList<CrewGeneratedDocument> documents, CancellationToken cancellationToken)
    {
        db.MedicalSummaries.Add(summary);
        await db.SaveChangesAsync(cancellationToken);
        foreach (var document in documents)
        {
            document.MedicalSummaryId = summary.Id;
        }

        db.CrewGeneratedDocuments.AddRange(documents);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<int> ShareAsync(int id, IReadOnlyList<int> userIds, int by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        // Two people sharing it at once: nobody gets two notices.
        await LockAsync($"medical-summary-share:{clientId}:{id}", cancellationToken);
        var have = await db.MedicalSummaryShares.Where(s => s.MedicalSummaryId == id).Select(s => s.UserId).ToListAsync(cancellationToken);
        var added = userIds.Except(have).ToList();
        foreach (var userId in added)
        {
            db.MedicalSummaryShares.Add(new MedicalSummaryShare { ClientId = clientId, MedicalSummaryId = id, UserId = userId, SharedBy = by, SharedAt = at });
            db.InAppNotifications.Add(new InAppNotification { ClientId = clientId, UserId = userId, Kind = NotificationKind.MedicalSummaryShared, MedicalSummaryId = id });
        }

        return added.Count;
    }

    public async Task<IReadOnlyList<SummaryTemplate>> LockTemplatesAsync(int userId, CancellationToken cancellationToken)
    {
        await LockAsync($"summary-templates:{clientId}:{userId}", cancellationToken);
        return await db.SummaryTemplates.Where(t => t.UserId == userId).ToListAsync(cancellationToken);
    }

    public void Add(SummaryTemplate template) => db.SummaryTemplates.Add(template);

    public void Remove(SummaryTemplate template) => db.SummaryTemplates.Remove(template);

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

    private Task LockAsync(string name, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", cancellationToken);
}
