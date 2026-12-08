using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Confirm Schedule and Reschedule's database work (medical-request-detail.md, section 10). Limited to the current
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
                      AND ("CreatedBy" = {viewerUserId} OR {viewerCanApprove})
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
            return new RequestSchedulingSession(db, transaction, request, clientId, services, joining);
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
    DateOnly? joiningDate) : IRequestSchedulingSession
{
    private const string ScheduleChangeKeyIndex = "IX_MedicalRequestScheduleChanges_IdempotencyKey";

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
        joiningDate);

    public async Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken)
    {
        var transition = await db.MedicalRequestStatusHistory.AsNoTracking()
            .Where(h => h.MedicalRequestId == request.Id && h.IdempotencyKey == idempotencyKey)
            .Select(h => (MedicalRequestStage?)h.ToStatus)
            .SingleOrDefaultAsync(cancellationToken);
        if (transition is { } to)
        {
            return to == MedicalRequestStage.Scheduled ? KeyUse.ConfirmSchedule : KeyUse.Other;
        }

        var rescheduled = await db.MedicalRequestScheduleChanges.AsNoTracking()
            .AnyAsync(c => c.MedicalRequestId == request.Id && c.IdempotencyKey == idempotencyKey, cancellationToken);
        return rescheduled ? KeyUse.Reschedule : null;
    }

    public Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken) =>
        ClinicQueries.FactsAsync(db, clinicId, cancellationToken);

    /// <summary>The same advisory lock as submission (section 14.5), so the two never overbook a slot together.</summary>
    public Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken)
    {
        var slot = string.Create(
            CultureInfo.InvariantCulture, $"slot:{clientId}:{clinicId}:{date:yyyy-MM-dd}:{startTime:HH\\:mm}");
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({slot}, 0))", cancellationToken);
    }

    /// <summary>Every request of the client holding the slot (<see cref="MedicalRequest.HoldsSlot"/>), not this one.</summary>
    public Task<int> CountBookingsAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken) =>
        db.MedicalRequests.AsNoTracking()
            .CountAsync(
                r => r.Id != request.Id
                     && r.ClinicId == clinicId && r.AppointmentDate == date && r.AppointmentStartTime == startTime
                     && r.Stage != MedicalRequestStage.Draft
                     && r.Stage != MedicalRequestStage.Rejected
                     && r.Stage != MedicalRequestStage.Cancelled,
                cancellationToken);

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

    public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        db.RescheduleReasons.AsNoTracking().AnyAsync(r => r.Code == reasonCode && r.IsActive, cancellationToken);

    public Task<uint> ConfirmAsync(ScheduleConfirmation confirmation, OutboxEvent outbox, CancellationToken cancellationToken) =>
        CommitAsync(() => request.ConfirmSchedule(confirmation), outbox, confirmation.ConfirmedAt, cancellationToken);

    public Task<uint> RescheduleAsync(ScheduleChangeDetails change, int maxReschedules, OutboxEvent outbox, CancellationToken cancellationToken) =>
        CommitAsync(() => request.Reschedule(change, maxReschedules), outbox, change.ChangedAt, cancellationToken);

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

        try
        {
            // The change history (the request's update, the procedures, the history rows, the outbox) is in this save.
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ScheduleChangeKeyIndex })
        {
            // Not reachable while the row lock is held; the unique index is the final guarantee.
            throw new InvalidOperationException("This idempotency key was already used on the request.", e);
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
