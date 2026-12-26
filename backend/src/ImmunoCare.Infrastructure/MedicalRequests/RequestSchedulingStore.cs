using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Confirm Schedule's database work (medical-request-detail.md, section 10). Limited to the current
/// client by the DbContext's filters and the lock's <c>ClientId</c>; visibility follows decision 8.
/// </summary>
internal sealed class RequestSchedulingStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRequestSchedulingStore
{
    public async Task<IRequestSchedulingSession?> BeginAsync(
        int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return null;
        }

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock the request row until the transaction ends: a double click or a second tab waits here, then sees the
            // first change. A lock doesn't change xmin.
            var locked = await db.Database
                .SqlQuery<int>($"""
                    SELECT "Id" AS "Value" FROM "MedicalRequests"
                    WHERE "Id" = {requestId} AND "ClientId" = {clientId} AND "Stage" <> 'Draft'
                      AND ("CreatedBy" = {viewerUserId} OR {viewerCanApprove}
                           OR EXISTS (SELECT 1 FROM "MedicalRequestAssignments" a
                                      WHERE a."ClientId" = {clientId} AND a."MedicalRequestId" = "MedicalRequests"."Id"
                                        AND a."AssigneeUserId" = {viewerUserId} AND a."EndedAt" IS NULL))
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
            var services = await db.MedicalRequestServices.AsNoTracking()
                .Where(s => s.MedicalRequestId == requestId)
                .Select(s => s.ServiceTypeId)
                .ToListAsync(cancellationToken);
            var joining = request.DeploymentId is { } deploymentId
                ? await db.CrewDeployments.AsNoTracking()
                    .Where(d => d.Id == deploymentId)
                    .Select(d => (DateOnly?)d.JoiningDate)
                    .SingleOrDefaultAsync(cancellationToken)
                : null;
            // Submitting a change locks the same row, so none can start waiting before this transaction ends.
            var reschedulePending = await db.ChangeRequests.AsNoTracking()
                .AnyAsync(
                    c => c.MedicalRequestId == requestId && c.Kind == ChangeRequestKind.Reschedule
                         && c.Status == ChangeRequestStatus.PendingApproval,
                    cancellationToken);
            return new RequestSchedulingSession(db, transaction, request, clientId, services, joining, reschedulePending);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}

/// <summary>One scheduling transaction; disposing it without committing rolls everything back.</summary>
internal sealed class RequestSchedulingSession(
    ImmunoCareDbContext db,
    IDbContextTransaction transaction,
    MedicalRequest request,
    int clientId,
    IReadOnlyList<int> serviceTypeIds,
    DateOnly? joiningDate,
    bool reschedulePending) : IRequestSchedulingSession
{
    private bool committed;

    public SchedulingState State { get; } = new(
        request.Id,
        request.Stage,
        request.Version,
        request.ClientId,
        request.CrewMemberId,
        request.ClinicId,
        request.AppointmentDate,
        request.AppointmentStartTime,
        request.AppointmentTimeZoneId,
        request.IsScheduleConfirmed,
        request.RescheduleCount,
        request.PackageId,
        serviceTypeIds,
        joiningDate,
        reschedulePending);

    public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        RequestKeyUses.FindAsync(db, request.Id, idempotencyKey, cancellationToken);

    public Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken) =>
        ClinicQueries.FactsAsync(db, clinicId, cancellationToken);

    public Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken) =>
        SlotBookingQueries.LockAsync(db, clientId, clinicId, date, startTime, cancellationToken);

    public Task<int> CountBookingsAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken) =>
        SlotBookingQueries.CountAsync(db, request.Id, clinicId, date, startTime, cancellationToken);

    public Task<bool> IsStageDocumentAsync(int documentId, CancellationToken cancellationToken) =>
        db.MedicalRequestAttachments.AsNoTracking()
            .AnyAsync(
                a => a.Id == documentId && a.MedicalRequestId == request.Id && a.DeletedAt == null
                     && a.Stage == DocumentStage.ClinicScheduling,
                cancellationToken);

    public async Task<IReadOnlyList<ProcedureTemplate>> PackageProceduresAsync(int packageId, CancellationToken cancellationToken) =>
        await db.MedicalPackageInclusions.AsNoTracking()
            .Where(i => i.PackageId == packageId)
            .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
            .Select(i => new ProcedureTemplate(i.Name, i.Kind, i.IsConditional, i.SortOrder))
            .ToListAsync(cancellationToken);

    public Task<uint> ConfirmAsync(ScheduleConfirmation confirmation, OutboxEvent outbox, CancellationToken cancellationToken) =>
        CommitAsync(() => request.ConfirmSchedule(confirmation), outbox, confirmation.ConfirmedAt, cancellationToken);

    private async Task<uint> CommitAsync(Action change, OutboxEvent outbox, DateTimeOffset at, CancellationToken cancellationToken)
    {
        // The row is locked, so the version can't have moved; the UPDATE still carries "WHERE xmin = version".
        db.Entry(request).Property(r => r.Version).OriginalValue = State.Version;
        change();
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = request.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = at,
        });

        // The change history (the request's update, the procedures, the history rows, the outbox) is in this save.
        await db.SaveChangesAsync(cancellationToken);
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
