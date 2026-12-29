using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.CrewRecords;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Finalize &amp; Release's database work (medical-request-detail.md, section 13). Limited to the current client by the
/// DbContext's filters and the lock's <c>ClientId</c>; visibility follows decision 8. Nothing here logs an outcome.
/// </summary>
internal sealed class RequestFinalizationStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRequestFinalizationStore
{
    public async Task<IRequestFinalizationSession?> BeginAsync(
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
            var documents = await FinalDocumentFacts.DocumentsAsync(db, requestId, cancellationToken);
            return new RequestFinalizationSession(db, transaction, request, documents);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<FinalizeOptionsData?> OptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        var request = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId && r.Stage != MedicalRequestStage.Draft && (r.CreatedBy == viewerUserId || viewerCanApprove
                || db.MedicalRequestAssignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == viewerUserId && a.EndedAt == null)))
            .Select(r => new { r.PurposeId, r.PackageId, r.Stage, r.ResultsRecordedAt, r.Clearance, r.ClientId })
            .SingleOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return null;
        }

        var hasResults = request.ResultsRecordedAt is not null && request.Stage is MedicalRequestStage.ForReview or MedicalRequestStage.Completed;
        var reasons = await db.DispositionReasons.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new DispositionReasonView(r.Code, r.Name))
            .ToListAsync(cancellationToken);
        var team = await db.Clients.AsNoTracking()
            .Where(c => c.Id == request.ClientId)
            .Select(c => c.ReceivingTeamName)
            .SingleOrDefaultAsync(cancellationToken);
        return new FinalizeOptionsData(
            request.PurposeId,
            request.PackageId,
            hasResults ? request.Clearance : null,
            await FinalDocumentFacts.RequirementsAsync(db, cancellationToken),
            await FinalDocumentFacts.DocumentsAsync(db, requestId, cancellationToken),
            reasons,
            team);
    }
}

/// <summary>The requirement rows and the request's documents, shared by the options and the session.</summary>
internal static class FinalDocumentFacts
{
    public static async Task<IReadOnlyList<FinalRequirementFacts>> RequirementsAsync(ImmunoCareDbContext db, CancellationToken cancellationToken) =>
        await (
                from r in db.FinalDocumentRequirements.AsNoTracking()
                where r.IsActive
                join t in db.DocumentTypes on r.DocumentTypeId equals t.Id
                where t.IsActive
                orderby t.SortOrder, t.Name, r.Id
                select new FinalRequirementFacts(r.PurposeId, r.PackageId, t.Code, t.Name, r.ClearedOnly))
            .ToListAsync(cancellationToken);

    /// <summary>The request's included attachments that aren't deleted, with their type's code, stage and whether they are linked to the results.</summary>
    public static async Task<IReadOnlyList<FinalDocumentState>> DocumentsAsync(ImmunoCareDbContext db, int requestId, CancellationToken cancellationToken) =>
        await db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => a.MedicalRequestId == requestId && a.IncludeInRequest && a.DeletedAt == null && a.Stage != DocumentStage.Communication)
            .Select(a => new FinalDocumentState(
                a.Id,
                a.DocumentType.Code,
                a.Stage,
                db.MedicalRequestResultDocuments.Any(d => d.MedicalRequestId == requestId && d.MedicalRequestAttachmentId == a.Id)))
            .ToListAsync(cancellationToken);
}

/// <summary>One finalize transaction; disposing it without committing rolls everything back.</summary>
internal sealed class RequestFinalizationSession(
    ImmunoCareDbContext db,
    IDbContextTransaction transaction,
    MedicalRequest request,
    IReadOnlyList<FinalDocumentState> documents) : IRequestFinalizationSession
{
    private bool committed;

    public FinalizeState State { get; } = new(
        request.Id,
        request.Stage,
        request.Version,
        request.ClientId,
        request.CrewMemberId,
        request.PurposeId,
        request.PackageId,
        request.HasResults ? request.Clearance : null,
        request.ClearanceValidUntil,
        documents);

    public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        RequestKeyUses.FindAsync(db, request.Id, idempotencyKey, cancellationToken);

    public Task<IReadOnlyList<FinalRequirementFacts>> RequirementsAsync(CancellationToken cancellationToken) =>
        FinalDocumentFacts.RequirementsAsync(db, cancellationToken);

    public Task<bool> IsActiveDispositionAsync(string code, CancellationToken cancellationToken) =>
        db.DispositionReasons.AsNoTracking().AnyAsync(r => r.Code == code && r.IsActive, cancellationToken);

    public async Task<uint> FinalizeAsync(FinalizationRecord record, OutboxEvent outbox, CancellationToken cancellationToken)
    {
        // The row is locked, so the version can't have moved; the UPDATE still carries "WHERE xmin = version".
        db.Entry(request).Property(r => r.Version).OriginalValue = State.Version;
        var clearance = request.Finalize(record);
        await OpenEscalations.CloseAsync(db, request.Id, record.FinalizedBy, record.FinalizedAt, cancellationToken);

        // One current clearance per crew member and purpose (F3): the earlier one is superseded in the same save. Two
        // requests of the same crew member finalized at once take turns on the crew member's lock, so the second sees the
        // first one's clearance; without it, the unique filtered index would refuse the second.
        await CrewProfiles.LockAsync(db, request.ClientId, request.CrewMemberId, cancellationToken);
        var earlier = await db.CrewMedicalClearances
            .Where(c => c.CrewMemberId == clearance.CrewMemberId && c.PurposeId == clearance.PurposeId && !c.Superseded)
            .ToListAsync(cancellationToken);
        foreach (var row in earlier)
        {
            row.Superseded = true;
        }

        // Superseding is saved first, so the index never sees two current rows.
        if (earlier.Count > 0)
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        db.CrewMedicalClearances.Add(clearance);
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = request.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = record.FinalizedAt,
        });

        // The request, its status history, the crew clearance and the outbox are in this save, in one transaction.
        await db.SaveChangesAsync(cancellationToken);

        // The crew member's medical record (crew-medical-records.md, C-2): the same rule, both or neither.
        await FinalizedRecordWriter.WriteAsync(db, request, record.IdempotencyKey, record.FinalizedAt, cancellationToken);

        // The SLA outcome and step durations (SLA tab, C1): if they can't be written, nothing is committed.
        await SlaOutcomes.WriteAsync(db, request, record.FinalizedAt, cancellationToken);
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
