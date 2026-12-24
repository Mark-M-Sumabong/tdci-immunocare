using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// What an <c>Idempotency-Key</c> already did on a request, wherever it was stored: a status transition, a
/// reschedule, a progress update, a recording of results, a correction, a finalization, a cancellation, an edit or a document review. Shared by the request commands' stores, so a key is never used twice for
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
                MedicalRequestStage.ForReview => KeyUse.RecordResults,
                MedicalRequestStage.Completed => KeyUse.Finalize,
                MedicalRequestStage.Cancelled => KeyUse.Cancel,
                _ => KeyUse.Other,
            };
        }

        if (await db.MedicalRequestScheduleChanges.AsNoTracking()
                .AnyAsync(c => c.MedicalRequestId == requestId && c.IdempotencyKey == idempotencyKey, cancellationToken))
        {
            return KeyUse.Reschedule;
        }

        if (await db.MedicalRequestProcedureChanges.AsNoTracking()
                .AnyAsync(c => c.MedicalRequestId == requestId && c.IdempotencyKey == idempotencyKey, cancellationToken))
        {
            return KeyUse.UpdateProgress;
        }

        if (await db.MedicalRequestDetailEdits.AsNoTracking()
                .AnyAsync(e => e.MedicalRequestId == requestId && e.IdempotencyKey == idempotencyKey, cancellationToken))
        {
            return KeyUse.EditDetails;
        }

        if (await db.MedicalRequestDocumentReviews.AsNoTracking()
                .AnyAsync(r => r.MedicalRequestId == requestId && r.IdempotencyKey == idempotencyKey, cancellationToken))
        {
            return KeyUse.DocumentReview;
        }

        // Request actions (decision 3): a change request created or submitted with this key, a decision on one, or an escalation's event.
        if (await db.ChangeRequests.AsNoTracking()
                .AnyAsync(c => c.MedicalRequestId == requestId && (c.IdempotencyKey == idempotencyKey || c.SubmitIdempotencyKey == idempotencyKey), cancellationToken)
            || await db.ApprovalStepDecisions.AsNoTracking()
                .AnyAsync(d => d.IdempotencyKey == idempotencyKey && db.ApprovalInstances.Any(i => i.Id == d.InstanceId && i.MedicalRequestId == requestId), cancellationToken)
            || await db.EscalationEvents.AsNoTracking()
                .AnyAsync(e => e.MedicalRequestId == requestId && e.IdempotencyKey == idempotencyKey, cancellationToken))
        {
            return KeyUse.ChangeRequest;
        }

        // A recording's snapshot shares its key with the ForReview transition, found above; only corrections reach here.
        var corrected = await db.MedicalRequestResultChanges.AsNoTracking()
            .AnyAsync(c => c.MedicalRequestId == requestId && c.IdempotencyKey == idempotencyKey, cancellationToken);
        return corrected ? KeyUse.CorrectResults : null;
    }
}
