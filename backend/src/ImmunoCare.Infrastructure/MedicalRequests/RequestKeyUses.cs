using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// What an <c>Idempotency-Key</c> already did on a request, wherever it was stored: a status transition, a
/// reschedule or a progress update. Shared by the request commands' stores, so a key is never used twice for
/// different changes.
/// </summary>
internal static class RequestKeyUses
{
    public static async Task<KeyUse?> FindAsync(ImmunoCareDbContext db, int requestId, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        var transition = await db.MedicalRequestStatusHistory.AsNoTracking()
            .Where(h => h.MedicalRequestId == requestId && h.IdempotencyKey == idempotencyKey)
            .Select(h => (MedicalRequestStage?)h.ToStatus)
            .SingleOrDefaultAsync(cancellationToken);
        if (transition is { } to)
        {
            return to switch
            {
                MedicalRequestStage.Scheduled => KeyUse.ConfirmSchedule,
                MedicalRequestStage.InProgress => KeyUse.CheckIn,
                _ => KeyUse.Other,
            };
        }

        if (await db.MedicalRequestScheduleChanges.AsNoTracking()
                .AnyAsync(c => c.MedicalRequestId == requestId && c.IdempotencyKey == idempotencyKey, cancellationToken))
        {
            return KeyUse.Reschedule;
        }

        var progressed = await db.MedicalRequestProcedureChanges.AsNoTracking()
            .AnyAsync(c => c.MedicalRequestId == requestId && c.IdempotencyKey == idempotencyKey, cancellationToken);
        return progressed ? KeyUse.UpdateProgress : null;
    }
}
