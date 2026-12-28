using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Cancel's database work (medical-request-actions.md). Limited to the current client by the DbContext's
/// filters and by the lock's <c>ClientId</c>. Visibility follows decision 8: someone who can approve opens any
/// submitted request, and everyone opens the requests they created.
/// </summary>
internal sealed class RequestActionStore(ImmunoCareDbContext db, ICurrentClient currentClient, IRequestJournal journal) : IRequestActionStore
{
    public async Task<IRequestActionSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return null;
        }

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock the request row until the transaction ends: a double click, a second tab or an approver deciding
            // at the same moment waits here, then sees the first change. A lock doesn't change xmin.
            var locked = await db.Database
                .SqlQuery<int>($"""
                    SELECT "Id" AS "Value" FROM "MedicalRequests"
                    WHERE "Id" = {requestId} AND "ClientId" = {clientId}
                      AND ("CreatedBy" = {viewerUserId} OR ({viewerCanApprove} AND "Stage" <> 'Draft'))
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
            if (locked.Count == 0)
            {
                await transaction.DisposeAsync();
                return null;
            }

            // Read under the lock, tracked: the session changes this very instance.
            var request = await db.MedicalRequests.SingleAsync(r => r.Id == requestId, cancellationToken);
            return new RequestActionSession(db, transaction, request, journal);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public Task<bool> CanOpenAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
        db.MedicalRequests.AsNoTracking()
            .AnyAsync(r => r.Id == requestId && (r.CreatedBy == viewerUserId || (viewerCanApprove && r.Stage != MedicalRequestStage.Draft)), cancellationToken);

    public Task<IReadOnlyList<CancelReasonView>> CancelReasonsAsync(CancellationToken cancellationToken) => ReasonsAsync(db, cancellationToken);

    /// <summary>The client's active cancel reasons, in order; shared with the request actions' reason lists.</summary>
    internal static async Task<IReadOnlyList<CancelReasonView>> ReasonsAsync(ImmunoCareDbContext db, CancellationToken cancellationToken) =>
        await db.CancelReasons.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new CancelReasonView(r.Code, r.Name, CancelReason.NeedsNote(r.Code)))
            .ToListAsync(cancellationToken);
}

/// <summary>What cancelling writes, for the immediate cancellation and an approved one (Part 2, decision 15).</summary>
internal static class RequestCancellations
{
    /// <summary>
    /// Inside the caller's transaction: the request with its status history, which frees its slot; its open escalation
    /// and its clarification closed; the outbox message; and its SLA outcome (SLA tab, C1). Costs are left as they are: an estimate has no
    /// status, and there is no cancellation policy to charge.
    /// </summary>
    public static async Task ApplyAsync(
        ImmunoCareDbContext db, IRequestJournal journal, MedicalRequest request, RequestCancellation cancellation, OutboxEvent outbox,
        CancellationToken cancellationToken)
    {
        request.Cancel(cancellation);
        await OpenEscalations.CloseAsync(db, request.Id, cancellation.CancelledBy, cancellation.CancelledAt, cancellationToken);
        await RequestClarifications.CloseAsync(
            db, journal, request.Id, cancellation.CancelledBy, cancellation.CancelledAt, ClarificationEnd.RequestCancelled, cancellationToken);
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = request.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = cancellation.CancelledAt,
        });

        // The change history (the request's update, the history and outbox inserts) is written in this same save.
        await db.SaveChangesAsync(cancellationToken);
        await SlaOutcomes.WriteAsync(db, request, cancellation.CancelledAt, cancellationToken);
    }
}

/// <summary>One Cancel transaction; disposing it without committing rolls everything back.</summary>
internal sealed class RequestActionSession(
    ImmunoCareDbContext db,
    IDbContextTransaction transaction,
    MedicalRequest request,
    IRequestJournal journal) : IRequestActionSession
{
    private bool committed;

    public ActionState State { get; } = new(
        request.Id, request.Stage, request.Version, request.CreatedBy, request.ClientId, request.CrewMemberId);

    public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        RequestKeyUses.FindAsync(db, request.Id, idempotencyKey, cancellationToken);

    public Task<bool> CancelReasonActiveAsync(string code, CancellationToken cancellationToken) =>
        db.CancelReasons.AsNoTracking().AnyAsync(r => r.Code == code && r.IsActive, cancellationToken);

    public async Task<uint> CommitCancelAsync(RequestCancellation cancellation, OutboxEvent outbox, CancellationToken cancellationToken)
    {
        // The row is locked, so the version can't have moved; the UPDATE still carries "WHERE xmin = version".
        db.Entry(request).Property(r => r.Version).OriginalValue = State.Version;
        await RequestCancellations.ApplyAsync(db, journal, request, cancellation, outbox, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        committed = true;
        return request.Version;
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
