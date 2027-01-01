using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>Request Record Update's database work (crew-medical-records.md, decision 11): one transaction per command.</summary>
internal sealed class RecordUpdateStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRecordUpdateStore
{
    public async Task<IRecordUpdateSession> BeginAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Record update commands need a client.");
        return new RecordUpdateSession(db, await db.Database.BeginTransactionAsync(cancellationToken), clientId);
    }
}

internal sealed class RecordUpdateSession(ImmunoCareDbContext db, IDbContextTransaction transaction, int clientId) : IRecordUpdateSession
{
    private bool committed;

    public async Task<int?> LockCrewAsync(int crewMemberId, CancellationToken cancellationToken)
    {
        if (!await db.CrewMembers.AnyAsync(c => c.Id == crewMemberId && c.IsActive, cancellationToken))
        {
            return null;
        }

        // A profile made just now is worked out at once, like every other.
        var profile = await CrewProfiles.LockAsync(db, clientId, crewMemberId, cancellationToken);
        await CrewProfiles.RecalculateAsync(db, profile, await CrewRecordRules.ReadAsync(db, clientId, cancellationToken), cancellationToken);
        return clientId;
    }

    public async Task<RecordUpdateRequest?> ByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        // The same key for two crew members at once: the second waits, then finds the first's row.
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"record-update-key:{clientId}:{key:N}"}, 0))", cancellationToken);
        return await db.RecordUpdateRequests.AsNoTracking().SingleOrDefaultAsync(r => r.IdempotencyKey == key, cancellationToken);
    }

    public Task<RecordUpdateRequest?> OpenAsync(int crewMemberId, CancellationToken cancellationToken) =>
        db.RecordUpdateRequests.SingleOrDefaultAsync(r => r.CrewMemberId == crewMemberId && r.Status == RecordUpdateStatus.Open, cancellationToken);

    public async Task<RecordUpdateRequest?> FindAsync(int id, CancellationToken cancellationToken)
    {
        await db.Database
            .SqlQuery<int>($"""SELECT "Id" AS "Value" FROM "RecordUpdateRequests" WHERE "Id" = {id} AND "ClientId" = {clientId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return await db.RecordUpdateRequests.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public Task<bool> IsActiveReasonAsync(string code, CancellationToken cancellationToken) =>
        db.RecordUpdateReasons.AnyAsync(r => r.Code == code && r.IsActive, cancellationToken);

    public Task<bool> AssignableAsync(int userId, CancellationToken cancellationToken) =>
        RecordUpdateAssignees.In(db).AnyAsync(u => u.Id == userId, cancellationToken);

    public async Task AddAsync(RecordUpdateRequest request, CancellationToken cancellationToken)
    {
        db.RecordUpdateRequests.Add(request);
        await db.SaveChangesAsync(cancellationToken);
    }

    public Task NotifyAsync(RecordUpdateRequest request, OutboxEvent outbox, int by, DateTimeOffset at, CancellationToken cancellationToken)
    {
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = clientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = at,
        });

        // Whoever asks themselves, or takes it over, needs no notice.
        if (request.AssigneeUserId != by)
        {
            db.InAppNotifications.Add(new InAppNotification
            {
                ClientId = clientId,
                UserId = request.AssigneeUserId,
                Kind = NotificationKind.RecordUpdateRequested,
                RecordUpdateRequestId = request.Id,
            });
        }

        return Task.CompletedTask;
    }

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
