using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Cancel and Edit's database work (medical-request-actions.md). Limited to the current client by the DbContext's
/// filters and by the lock's <c>ClientId</c>. Visibility follows decision 8: someone who can approve opens any
/// submitted request, and everyone opens the requests they created.
/// </summary>
internal sealed class RequestActionStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRequestActionStore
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
            return new RequestActionSession(db, transaction, request);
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

    public async Task<IReadOnlyList<CancelReasonView>> CancelReasonsAsync(CancellationToken cancellationToken) =>
        await db.CancelReasons.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new CancelReasonView(r.Code, r.Name, r.Code == CancelReason.OtherCode))
            .ToListAsync(cancellationToken);

    public async Task<(ActionState State, EditableDetails Details)?> EditableDetailsAsync(
        int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        var request = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId && (r.CreatedBy == viewerUserId || (viewerCanApprove && r.Stage != MedicalRequestStage.Draft)))
            .Select(r => new
            {
                r.Id, r.Stage, r.Version, r.CreatedBy, r.ClientId, r.CrewMemberId,
                r.Priority, r.TargetCompletionDate, r.RequestingUnitId, r.DeploymentId, r.Remarks,
            })
            .SingleOrDefaultAsync(cancellationToken);
        return request is null
            ? null
            : (new ActionState(request.Id, request.Stage, request.Version, request.CreatedBy, request.ClientId, request.CrewMemberId),
                new EditableDetails(
                    request.Id, request.Version, request.CrewMemberId, request.Priority, request.TargetCompletionDate,
                    request.RequestingUnitId, request.DeploymentId, request.Remarks));
    }
}

/// <summary>One Cancel or Edit transaction; disposing it without committing rolls everything back.</summary>
internal sealed class RequestActionSession(
    ImmunoCareDbContext db,
    IDbContextTransaction transaction,
    MedicalRequest request) : IRequestActionSession
{
    private bool committed;

    public ActionState State { get; } = new(
        request.Id, request.Stage, request.Version, request.CreatedBy, request.ClientId, request.CrewMemberId);

    public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        RequestKeyUses.FindAsync(db, request.Id, idempotencyKey, cancellationToken);

    public Task<bool> CancelReasonActiveAsync(string code, CancellationToken cancellationToken) =>
        db.CancelReasons.AsNoTracking().AnyAsync(r => r.Code == code && r.IsActive, cancellationToken);

    public async Task<IReadOnlyList<string>> EditedFieldsAsync(Guid idempotencyKey, CancellationToken cancellationToken)
    {
        var fields = await db.MedicalRequestDetailEdits.AsNoTracking()
            .Where(e => e.MedicalRequestId == request.Id && e.IdempotencyKey == idempotencyKey)
            .Select(e => e.ChangedFields)
            .SingleOrDefaultAsync(cancellationToken);
        return fields?.Split(',') ?? [];
    }

    public async Task<(bool UnitAvailable, bool DeploymentMatches)> CheckEditReferencesAsync(
        int requestingUnitId, int? deploymentId, CancellationToken cancellationToken)
    {
        var unitAvailable = await db.RequestingUnits.AsNoTracking().AnyAsync(u => u.Id == requestingUnitId && u.IsActive, cancellationToken);

        // As Step 1: an unknown deployment, another crew member's, or a finished one are all refused alike.
        var deploymentMatches = deploymentId is not { } id
            || await db.CrewDeployments.AsNoTracking().AnyAsync(
                d => d.Id == id
                     && d.CrewMemberId == request.CrewMemberId
                     && (d.Status == DeploymentStatus.Planned || d.Status == DeploymentStatus.Onboard),
                cancellationToken);
        return (unitAvailable, deploymentMatches);
    }

    public async Task<uint> CommitCancelAsync(RequestCancellation cancellation, OutboxEvent outbox, CancellationToken cancellationToken)
    {
        request.Cancel(cancellation);
        await SaveAsync(outbox, cancellation.CancelledAt, cancellationToken, endsRequest: true);
        return request.Version;
    }

    public async Task<(uint Version, IReadOnlyList<string> ChangedFields)> CommitEditAsync(
        RequestDetailsEdit edit, DateOnly clientToday, Func<IReadOnlyList<string>, OutboxEvent> outbox, CancellationToken cancellationToken)
    {
        var changed = request.EditDetails(edit, clientToday);
        if (changed.Count == 0)
        {
            // Nothing to save: the transaction ends with the session, and the version stays.
            return (State.Version, changed);
        }

        await SaveAsync(outbox(changed), edit.EditedAt, cancellationToken);
        return (request.Version, changed);
    }

    /// <param name="endsRequest">Cancel: the request's SLA outcome is written in the same transaction (SLA tab, C1).</param>
    private async Task SaveAsync(OutboxEvent outbox, DateTimeOffset occurredAt, CancellationToken cancellationToken, bool endsRequest = false)
    {
        // The row is locked, so the version can't have moved; the UPDATE still carries "WHERE xmin = version".
        db.Entry(request).Property(r => r.Version).OriginalValue = State.Version;
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = request.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = occurredAt,
        });

        // The change history (the request's update, the history, edit and outbox inserts) is written in this same save.
        await db.SaveChangesAsync(cancellationToken);
        if (endsRequest)
        {
            await SlaOutcomes.WriteAsync(db, request, occurredAt, cancellationToken);
        }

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
