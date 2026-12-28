using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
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
/// The approval decision's database work (medical-request-detail.md, section 9.3). Limited to the current client by
/// the DbContext's filters and by the lock's <c>ClientId</c>. Visibility follows decision 8 for an approver: any
/// submitted request, and their own drafts (which are then refused as not pending approval).
/// </summary>
internal sealed class RequestDecisionStore(ImmunoCareDbContext db, ICurrentClient currentClient, IRequestJournal journal) : IRequestDecisionStore
{
    public async Task<IRequestDecisionSession?> BeginAsync(int requestId, int viewerUserId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return null;
        }

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock the request row until the transaction ends: a double click, a second tab or a second approver
            // waits here, then sees the first decision. A lock doesn't change xmin.
            var locked = await db.Database
                .SqlQuery<int>($"""
                    SELECT "Id" AS "Value" FROM "MedicalRequests"
                    WHERE "Id" = {requestId} AND "ClientId" = {clientId}
                      AND ("Stage" <> 'Draft' OR "CreatedBy" = {viewerUserId})
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
            if (locked.Count == 0)
            {
                await transaction.DisposeAsync();
                return null;
            }

            // Read under the lock, tracked: the session decides this very instance.
            var request = await db.MedicalRequests.SingleAsync(r => r.Id == requestId, cancellationToken);
            return new RequestDecisionSession(db, transaction, request, journal);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}

/// <summary>One decision transaction; disposing it without <see cref="CommitAsync"/> rolls everything back.</summary>
internal sealed class RequestDecisionSession(
    ImmunoCareDbContext db,
    IDbContextTransaction transaction,
    MedicalRequest request,
    IRequestJournal journal) : IRequestDecisionSession
{
    private bool committed;

    public DecisionState State { get; } = new(
        request.Id, request.Stage, request.Version, request.Submitter, request.ClientId, request.CrewMemberId);

    public async Task<MedicalRequestStage?> StatusDecidedByAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        await db.MedicalRequestStatusHistory.AsNoTracking()
            .Where(h => h.MedicalRequestId == request.Id && h.IdempotencyKey == idempotencyKey)
            .Select(h => (MedicalRequestStage?)h.ToStatus)
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<RequestDecisionFact?> EarlierDecisionAsync(CancellationToken cancellationToken) =>
        await db.MedicalRequestStatusHistory.AsNoTracking()
            .Where(h => h.MedicalRequestId == request.Id && h.FromStatus == MedicalRequestStage.PendingApproval
                && (h.ToStatus == MedicalRequestStage.Approved || h.ToStatus == MedicalRequestStage.Rejected))
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
            .Select(h => new RequestDecisionFact(
                h.ToStatus == MedicalRequestStage.Approved, h.ChangedAt, h.ChangedBy,
                db.Users.Where(u => u.Id == h.ChangedBy).Select(u => u.DisplayName).FirstOrDefault()))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<UnverifiedRequirement>> UnverifiedDocumentsAsync(CancellationToken cancellationToken)
    {
        // Read under the request's row lock, which every review and upload also takes: nothing changes before the commit.
        var requirements = await DocumentReviewReads.RequirementsAsync(db, request.Id, cancellationToken);
        return requirements.Count == 0
            ? []
            : DocumentReviewRules.Unverified(requirements, await DocumentReviewReads.DocumentsAsync(db, request.Id, cancellationToken));
    }

    /// <summary>Read under the request's row lock, which every clarification command also takes.</summary>
    public Task<bool> ClarificationOpenAsync(CancellationToken cancellationToken) =>
        db.RequestClarifications.AsNoTracking().AnyAsync(c => c.MedicalRequestId == request.Id && c.Status == ClarificationStatus.Open, cancellationToken);

    public async Task<uint> CommitAsync(DecisionDetails details, OutboxEvent outbox, CancellationToken cancellationToken)
    {
        // The row is locked, so the version can't have moved; the UPDATE still carries "WHERE xmin = version".
        db.Entry(request).Property(r => r.Version).OriginalValue = State.Version;
        if (details.Decision == RequestDecision.Approve)
        {
            request.Approve(details.DecidedBy, details.DecidedAt, details.Text, details.IdempotencyKey);
        }
        else
        {
            request.Reject(details.DecidedBy, details.DecidedAt, details.Text ?? string.Empty, details.IdempotencyKey);
            await OpenEscalations.CloseAsync(db, request.Id, details.DecidedBy, details.DecidedAt, cancellationToken);
        }

        await RequestClarifications.CloseAsync(db, journal, request.Id, details.DecidedBy, details.DecidedAt, ClarificationEnd.Decided, cancellationToken);
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = request.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = details.DecidedAt,
        });

        // The change history (the request's update, the history and outbox inserts) is written in this same save.
        await db.SaveChangesAsync(cancellationToken);

        // A rejection ends the request: its SLA outcome (SLA tab, C1). An approval re-prices the cost estimate and
        // freezes it (Cost & Coverage tab, C2). If either can't be written, nothing is committed.
        if (details.Decision == RequestDecision.Reject)
        {
            await SlaOutcomes.WriteAsync(db, request, details.DecidedAt, cancellationToken);
        }
        else
        {
            await CostEstimates.WriteOnApproveAsync(db, request, details.DecidedAt, details.DecidedBy, cancellationToken);
        }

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
