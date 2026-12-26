using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Communication;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Tracking;

/// <summary>The database work of Assign, Send Reminder to Crew and Link (medical-request-tracking.md, section 4.3).</summary>
internal sealed class TrackingStore(ImmunoCareDbContext db, ICurrentClient currentClient) : ITrackingStore
{
    public async Task<ITrackingSession> BeginAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Tracking commands need a client.");
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new TrackingSession(db, new CommunicationSession(db, transaction, clientId), clientId);
    }
}

/// <summary>
/// One command's transaction. Every command locks its requests first, by ascending id, then its key, so commands wait in one
/// order and each sees the one before it. The unique indexes are the backstop.
/// </summary>
internal sealed class TrackingSession(ImmunoCareDbContext db, CommunicationSession communication, int clientId) : ITrackingSession
{
    public ICommunicationSession Communication => communication;

    public async Task<IReadOnlyDictionary<int, TrackedRequest>> LockAsync(
        IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        // One statement per row: the ascending order is certain, whatever plan a single statement would get.
        foreach (var id in requestIds.Distinct().Order())
        {
            await db.Database
                .SqlQuery<int>($"""
                    SELECT "Id" AS "Value" FROM "MedicalRequests"
                    WHERE "Id" = {id} AND "ClientId" = {clientId} AND "Stage" <> 'Draft'
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
        }

        // The scope is read under the locks: a request that just left it is refused.
        var ids = requestIds.ToList();
        var inScope = await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken);
        return await inScope
            .Where(r => ids.Contains(r.Id))
            .Select(r => new TrackedRequest(
                r.Id, r.ClientId, r.Stage, r.CrewMemberId, r.AppointmentDate, r.AppointmentStartTime, r.Clinic == null ? null : r.Clinic.Name))
            .ToDictionaryAsync(r => r.Id, cancellationToken);
    }

    public Task<MedicalRequestAssignment?> OpenAssignmentAsync(int requestId, CancellationToken cancellationToken) =>
        db.MedicalRequestAssignments.SingleOrDefaultAsync(a => a.MedicalRequestId == requestId && a.EndedAt == null, cancellationToken);

    public async Task<MedicalRequestAssignment?> AssignmentByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        // A reassignment ends one row and makes another with the same key: the one it made says what it did.
        return await db.MedicalRequestAssignments.AsNoTracking()
            .Where(a => a.IdempotencyKey == key || a.EndedIdempotencyKey == key)
            .OrderByDescending(a => a.IdempotencyKey == key)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<bool> AssignableAsync(int userId, CancellationToken cancellationToken) =>
        AssignableUsers.In(db).AnyAsync(u => u.Id == userId, cancellationToken);

    public Task<MedicalRequestCrewReminder?> LastReminderAsync(int requestId, CancellationToken cancellationToken) =>
        db.MedicalRequestCrewReminders.AsNoTracking()
            .Where(r => r.MedicalRequestId == requestId)
            .OrderByDescending(r => r.SentAt).ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<MedicalRequestCrewReminder?> ReminderByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        return await db.MedicalRequestCrewReminders.AsNoTracking().SingleOrDefaultAsync(r => r.IdempotencyKey == key, cancellationToken);
    }

    public async Task<(IReadOnlyList<RequirementData> Requirements, IReadOnlyList<ReviewDocumentData> Documents)> DocumentsAsync(
        int requestId, CancellationToken cancellationToken) =>
        ([.. (await DocumentReviewReads.RequirementsAsync(db, [requestId], cancellationToken))[requestId]],
            [.. (await DocumentReviewReads.DocumentStatesAsync(db, [requestId], cancellationToken))[requestId]]);

    public Task<MedicalRequestLink?> ActiveLinkAsync(int requestId, int otherRequestId, CancellationToken cancellationToken) =>
        db.MedicalRequestLinks.AsNoTracking().FirstOrDefaultAsync(
            l => l.RemovedAt == null
                && ((l.FromRequestId == requestId && l.ToRequestId == otherRequestId) || (l.FromRequestId == otherRequestId && l.ToRequestId == requestId)),
            cancellationToken);

    public async Task<MedicalRequestLink?> LinkAsync(int linkId, CancellationToken cancellationToken)
    {
        var link = await db.MedicalRequestLinks.SingleOrDefaultAsync(l => l.Id == linkId, cancellationToken);
        if (link is not null)
        {
            // A tracked row keeps the values of its first read; this must be the row as it is now.
            await db.Entry(link).ReloadAsync(cancellationToken);
        }

        return link;
    }

    public async Task<MedicalRequestLink?> LinkByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        return await db.MedicalRequestLinks.AsNoTracking().SingleOrDefaultAsync(l => l.IdempotencyKey == key, cancellationToken);
    }

    public ValueTask DisposeAsync() => communication.DisposeAsync();

    /// <summary>A retry racing the first attempt waits here, then finds its row instead of failing on the unique index.</summary>
    private async Task KeyLockAsync(Guid key, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({$"tracking-key:{clientId}:{key:N}"}, 0))", cancellationToken);
}
