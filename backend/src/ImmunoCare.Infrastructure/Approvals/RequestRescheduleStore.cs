using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Approvals;

/// <summary>
/// A reschedule's reads and its change (medical-request-actions.md, Part 2, decisions 7 to 9). As
/// <see cref="RequestEditStore"/>, it shares the change request session's DbContext and transaction, under its lock on
/// the request; the slot lock comes after it, as in the other scheduling commands.
/// </summary>
internal sealed class RequestRescheduleStore(ImmunoCareDbContext db) : IRequestRescheduleStore
{
    public async Task<ReschedulableRequest?> FindAsync(int requestId, CancellationToken cancellationToken)
    {
        var row = await (
                from r in db.MedicalRequests.AsNoTracking()
                where r.Id == requestId
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                select new
                {
                    Request = r,
                    p.SlaTargetWorkingDays,
                    ClinicName = r.Clinic == null ? null : r.Clinic.Name,
                    Deployment = db.CrewDeployments.Where(d => d.Id == r.DeploymentId)
                        .Select(d => new { JoiningDate = (DateOnly?)d.JoiningDate, VesselName = d.Vessel.Name }).FirstOrDefault(),
                    Steps = db.MedicalRequestProcessSnapshots.Where(s => s.MedicalRequestId == r.Id).Select(s => s.Steps).FirstOrDefault(),
                })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var services = await db.MedicalRequestServices.AsNoTracking()
            .Where(s => s.MedicalRequestId == requestId).Select(s => s.ServiceTypeId).ToListAsync(cancellationToken);
        var history = await db.MedicalRequestStatusHistory.AsNoTracking()
            .Where(h => h.MedicalRequestId == requestId)
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
            .Select(h => new StatusChangeView(h.FromStatus, h.ToStatus, h.ChangedAt, h.ChangedBy, null, null))
            .ToListAsync(cancellationToken);
        var request = row.Request;
        return new ReschedulableRequest(
            new SchedulingState(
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
                services,
                row.Deployment?.JoiningDate),
            row.ClinicName,
            request.PurposeId,
            row.SlaTargetWorkingDays,
            request.RequestedAt,
            request.CreatedAt,
            history,
            ProcessSnapshotJson.Read(row.Steps),
            row.Deployment?.VesselName,
            request.ResultsRecordedAt);
    }

    public Task<ClinicFacts?> ClinicAsync(int clinicId, CancellationToken cancellationToken) => ClinicQueries.FactsAsync(db, clinicId, cancellationToken);

    public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        db.RescheduleReasons.AsNoTracking().AnyAsync(r => r.Code == reasonCode && r.IsActive, cancellationToken);

    public async Task LockSlotAsync(AppointmentSlot slot, CancellationToken cancellationToken)
    {
        // The clinic is the current client's (query filter), so its client names the lock.
        var clientId = await db.Clinics.AsNoTracking().Where(c => c.Id == slot.ClinicId).Select(c => (int?)c.ClientId).SingleOrDefaultAsync(cancellationToken);
        if (clientId is { } id)
        {
            await SlotBookingQueries.LockAsync(db, id, slot.ClinicId, slot.Date, slot.StartTime, cancellationToken);
        }
    }

    public Task<int> CountBookingsAsync(int requestId, AppointmentSlot slot, CancellationToken cancellationToken) =>
        SlotBookingQueries.CountAsync(db, requestId, slot.ClinicId, slot.Date, slot.StartTime, cancellationToken);

    public async Task<(MedicalRequestCostEstimate Before, MedicalRequestCostEstimate After)?> EstimateAtAsync(
        int requestId, int clinicId, DateTimeOffset at, int by, CancellationToken cancellationToken)
    {
        // Untracked: taking the next snapshot marks the current one as replaced, which a preview must never save.
        var current = await db.MedicalRequestCostEstimates.AsNoTracking()
            .Include(e => e.Items)
            .SingleOrDefaultAsync(e => e.MedicalRequestId == requestId && e.IsCurrent, cancellationToken);
        var request = await db.MedicalRequests.AsNoTracking().SingleOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (current is null || request is null)
        {
            return null;
        }

        var pricedOn = await CostEstimates.DateOnAsync(db, request.ClientId, at, cancellationToken);
        var input = await CostEstimates.InputAsync(db, CostEstimates.Facts.Of(request) with { ClinicId = clinicId }, pricedOn, at, by, cancellationToken);
        return CostEstimateSnapshots.OnClinicChanged(input, current) is { } after ? (current, after) : null;
    }

    public async Task ApplyAsync(int requestId, ScheduleChangeDetails change, int maxReschedules, OutboxEvent outbox, CancellationToken cancellationToken)
    {
        // Tracked, read under the session's row lock: its UPDATE still carries "WHERE xmin = version".
        var request = await db.MedicalRequests.Include(r => r.Procedures).SingleAsync(r => r.Id == requestId, cancellationToken);
        var procedures = request.Procedures.ToList();
        request.MoveAppointment(change, maxReschedules);
        if (request.Procedures.Count == 0)
        {
            // Another clinic: the cleared confirmation's procedures go with it. Nothing refers to them before check-in.
            db.MedicalRequestProcedures.RemoveRange(procedures);
        }

        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = request.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = change.ChangedAt,
        });
        await db.SaveChangesAsync(cancellationToken);
        await CostEstimates.WriteOnRescheduleAsync(db, request, change.ChangedAt, change.ChangedBy, cancellationToken);
    }
}
