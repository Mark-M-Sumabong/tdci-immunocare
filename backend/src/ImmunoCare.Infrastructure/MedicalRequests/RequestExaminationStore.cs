using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Check In and Update Progress's database work (medical-request-detail.md, section 11). Limited to the current
/// client by the DbContext's filters and the lock's <c>ClientId</c>; visibility follows decision 8.
/// </summary>
internal sealed class RequestExaminationStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRequestExaminationStore
{
    public async Task<IRequestExaminationSession?> BeginAsync(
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

            // Read under the lock, tracked with its procedures: the session changes these very instances.
            var request = await db.MedicalRequests
                .Include(r => r.Procedures)
                .SingleAsync(r => r.Id == requestId, cancellationToken);
            return new RequestExaminationSession(db, transaction, request);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<IReadOnlyList<WaiveReasonView>?> WaiveReasonsAsync(
        int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        var visible = await db.MedicalRequests.AsNoTracking()
            .AnyAsync(
                r => r.Id == requestId && r.Stage != MedicalRequestStage.Draft && (r.CreatedBy == viewerUserId || viewerCanApprove
                || db.MedicalRequestAssignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == viewerUserId && a.EndedAt == null)),
                cancellationToken);
        if (!visible)
        {
            return null;
        }

        return await db.WaiveReasons.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new WaiveReasonView(r.Code, r.Name))
            .ToListAsync(cancellationToken);
    }
}

/// <summary>One examination transaction; disposing it without committing rolls everything back.</summary>
internal sealed class RequestExaminationSession(
    ImmunoCareDbContext db,
    IDbContextTransaction transaction,
    MedicalRequest request) : IRequestExaminationSession
{
    private bool committed;

    public ExaminationState State { get; } = new(
        request.Id,
        request.Stage,
        request.Version,
        request.ClientId,
        request.CrewMemberId,
        request.ClinicId,
        request.AppointmentDate,
        request.AppointmentTimeZoneId,
        request.IsScheduleConfirmed,
        request.CheckedInAt,
        request.Procedures
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
            .Select(p => new ProcedureState(p.Id, p.Kind, p.IsConditional, p.Status, p.CompletedAt, p.WaiveReasonCode))
            .ToList());

    public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        RequestKeyUses.FindAsync(db, request.Id, idempotencyKey, cancellationToken);

    public Task<bool> IsActiveWaiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        db.WaiveReasons.AsNoTracking().AnyAsync(r => r.Code == reasonCode && r.IsActive, cancellationToken);

    public Task<uint> CheckInAsync(CheckInDetails checkIn, OutboxEvent outbox, CancellationToken cancellationToken) =>
        CommitAsync(() => request.CheckIn(checkIn), outbox, checkIn.RecordedAt, cancellationToken);

    public Task<uint> UpdateProgressAsync(ProgressUpdate update, OutboxEvent outbox, CancellationToken cancellationToken) =>
        CommitAsync(
            () =>
            {
                request.UpdateProgress(update);

                // Only procedure rows changed; touch the request's own row so its version moves on and the next
                // writer's "WHERE xmin = version" sees this update.
                db.Entry(request).Property(r => r.ModifiedAt).IsModified = true;
            },
            outbox,
            update.ChangedAt,
            cancellationToken);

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
        // The status history's unique key index refuses a reused check-in key; the row lock makes that unreachable.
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
