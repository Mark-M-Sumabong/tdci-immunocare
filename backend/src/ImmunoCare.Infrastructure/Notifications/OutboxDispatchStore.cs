using ImmunoCare.Application.Notifications;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Context;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.Notifications;

/// <summary>
/// The outbox dispatcher's database work (outbox-dispatcher.md). Only the reads of <c>OutboxMessages</c> cross clients;
/// once a message is claimed, the scope is in its client, and the query filters and the save guard apply as in a request.
/// </summary>
internal sealed class OutboxDispatchStore(ImmunoCareDbContext db, RequestContext context) : IOutboxDispatchStore
{
    public async Task<IOutboxDispatchSession?> ClaimAsync(IReadOnlyList<string> types, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var wanted = types.ToArray();
            // Not composed further, so FOR UPDATE stays on the outer query. Its partial index has the waiting rows only.
            var claimed = await db.OutboxMessages
                .FromSql($"""
                    SELECT * FROM "OutboxMessages"
                    WHERE "ProcessedAt" IS NULL AND "Type" = ANY({wanted}) AND ("NextAttemptAt" IS NULL OR "NextAttemptAt" <= {now})
                    ORDER BY "OccurredAt", "Id"
                    LIMIT 1
                    FOR UPDATE SKIP LOCKED
                    """)
                .AsTracking()
                .ToListAsync(cancellationToken);
            if (claimed is not [var message])
            {
                await transaction.DisposeAsync();
                return null;
            }

            context.SetClient(message.ClientId);
            return new Session(db, transaction, message);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task RecordFailureAsync(
        int messageId, int attempts, string error, DateTimeOffset? retryAt, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var found = await db.OutboxMessages
            .FromSql($"""
                SELECT * FROM "OutboxMessages"
                WHERE "Id" = {messageId} AND "ProcessedAt" IS NULL AND "Attempts" = {attempts}
                FOR UPDATE SKIP LOCKED
                """)
            .AsTracking()
            .ToListAsync(cancellationToken);
        if (found is not [var message])
        {
            return;
        }

        message.RecordFailure(error, retryAt, now);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<OutboxBacklog> BacklogAsync(IReadOnlyList<string> types, CancellationToken cancellationToken)
    {
        var wanted = types.ToArray();
        var waiting = db.OutboxMessages.AsNoTracking().Where(m => m.ProcessedAt == null && wanted.Contains(m.Type));
        return await waiting
                .GroupBy(_ => 1)
                .Select(g => new OutboxBacklog(g.LongCount(), g.Min(m => (DateTimeOffset?)m.OccurredAt)))
                .SingleOrDefaultAsync(cancellationToken)
            ?? new OutboxBacklog(0, null);
    }

    private sealed class Session(ImmunoCareDbContext db, IDbContextTransaction transaction, OutboxMessage message) : IOutboxDispatchSession
    {
        private bool committed;

        public OutboxMessage Message => message;

        public Task<OutboxRequest?> RequestAsync(int requestId, CancellationToken cancellationToken) =>
            db.MedicalRequests.AsNoTracking()
                .Where(r => r.Id == requestId)
                .Select(r => new OutboxRequest(
                    r.Stage,
                    r.SubmittedBy ?? r.CreatedBy,
                    db.MedicalRequestAssignments
                        .Where(a => a.MedicalRequestId == r.Id && a.EndedAt == null)
                        .Select(a => (int?)a.AssigneeUserId)
                        .FirstOrDefault()))
                .SingleOrDefaultAsync(cancellationToken);

        public Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken) =>
            RequestReaders.ApproverUserIdsAsync(db, requestId, cancellationToken);

        public Task<int?> ChangeRequesterAsync(int changeRequestId, CancellationToken cancellationToken) =>
            db.ChangeRequests.AsNoTracking().Where(c => c.Id == changeRequestId).Select(c => c.Requester).SingleOrDefaultAsync(cancellationToken);

        public async Task<IReadOnlySet<int>> WhoCanOpenAsync(int requestId, IReadOnlyList<int> userIds, CancellationToken cancellationToken) =>
            (await RequestReaders.CandidatesAsync(db, requestId, userIds, cancellationToken))
                .Where(c => c.Active && c.CanOpenRequest)
                .Select(c => c.UserId)
                .ToHashSet();

        public void Add(InAppNotification notification) => db.InAppNotifications.Add(notification);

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
    }
}
