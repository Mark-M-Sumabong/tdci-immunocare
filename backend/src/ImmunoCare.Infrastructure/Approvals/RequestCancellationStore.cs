using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Approvals;

/// <summary>
/// An approved cancellation's reads and its change (medical-request-actions.md, Part 2, decisions 13 to 15). It shares the
/// change request session's DbContext and transaction, under its lock on the request, as <see cref="RequestRescheduleStore"/> does.
/// </summary>
internal sealed class RequestCancellationStore(ImmunoCareDbContext db, IRequestJournal journal) : IRequestCancellationStore
{
    public Task<CancellableRequest?> FindAsync(int requestId, CancellationToken cancellationToken) =>
        db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new CancellableRequest(
                r.Id, r.ClientId, r.CrewMemberId, r.Stage, r.Version, r.Clinic == null ? null : r.Clinic.Name, r.AppointmentDate, r.AppointmentStartTime))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        db.CancelReasons.AsNoTracking().AnyAsync(r => r.Code == reasonCode && r.IsActive, cancellationToken);

    public async Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(CancellationToken cancellationToken) =>
        await db.ApprovalPolicies.AsNoTracking()
            .Include(p => p.Steps)
            .Where(p => p.ActionType == ApprovalActionType.Cancellation)
            .OrderBy(p => p.Order).ThenBy(p => p.Id)
            .ToListAsync(cancellationToken);

    public async Task ApplyAsync(int requestId, RequestCancellation cancellation, OutboxEvent outbox, CancellationToken cancellationToken)
    {
        // Tracked, read under the session's row lock: its UPDATE still carries "WHERE xmin = version".
        var request = await db.MedicalRequests.SingleAsync(r => r.Id == requestId, cancellationToken);
        await RequestCancellations.ApplyAsync(db, journal, request, cancellation, outbox, cancellationToken);
    }
}
