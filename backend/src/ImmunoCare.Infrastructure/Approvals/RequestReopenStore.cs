using ImmunoCare.Application.Approvals;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Approvals;

/// <summary>
/// Reopening's reads and its copy (medical-request-actions.md, Part 2, decision 16). It shares the change request session's
/// DbContext and transaction, under its lock on the cancelled request.
/// </summary>
internal sealed class RequestReopenStore(ImmunoCareDbContext db) : IRequestReopenStore
{
    public Task<ReopenableRequest?> FindAsync(int requestId, CancellationToken cancellationToken) =>
        db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new ReopenableRequest(
                r.Id, r.Stage, r.CancelledAt,
                db.MedicalRequests.Where(c => c.ReopenedFromId == r.Id)
                    .Select(c => new ReopenedRequest(c.Id, c.SubmissionNumber ?? c.RequestNumber)).FirstOrDefault()))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<bool> IsActiveReasonAsync(string reasonCode, CancellationToken cancellationToken) =>
        db.ChangeReasons.AsNoTracking().AnyAsync(r => r.Set == ChangeReasonSet.Reopen && r.Code == reasonCode && r.IsActive, cancellationToken);

    public async Task<ReopenedRequest> ReopenAsync(int requestId, int requesterId, DateOnly clientToday, CancellationToken cancellationToken)
    {
        var cancelled = await db.MedicalRequests.AsNoTracking().Include(r => r.Services).SingleAsync(r => r.Id == requestId, cancellationToken);
        var number = await RequestNumbers.NextAsync(db, cancelled.ClientId, clientToday.Year, cancellationToken);
        var draft = MedicalRequest.Reopen(number, cancelled, clientToday);
        db.MedicalRequests.Add(draft);
        await db.SaveChangesAsync(cancellationToken);

        // A draft belongs to its creator, and new rows are stamped with the user of the command: the approver. The change
        // history keeps the approver as who added it.
        await db.MedicalRequests.Where(r => r.Id == draft.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.CreatedBy, requesterId), cancellationToken);
        await db.Entry(draft).ReloadAsync(cancellationToken);
        return new ReopenedRequest(draft.Id, draft.RequestNumber);
    }
}
