using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Stage uploads' database work (medical-request-detail.md, S6). Limited to the current client by the DbContext's
/// filters and the lock's <c>ClientId</c>; visibility follows decision 8.
/// </summary>
internal sealed class StageDocumentStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IStageDocumentStore
{
    private const string ActiveIndex = "IX_MedicalRequestAttachments_Active";

    public async Task<StageRequestFacts?> GetRequestAsync(
        int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
        await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId && r.Stage != MedicalRequestStage.Draft && (r.CreatedBy == viewerUserId || viewerCanApprove
                || db.MedicalRequestAssignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == viewerUserId && a.EndedAt == null)))
            .Select(r => new StageRequestFacts(
                r.Id,
                r.ClientId,
                r.CrewMemberId,
                r.Stage,
                r.ScheduleConfirmedAt != null,
                db.MedicalRequestAttachments.Count(a => a.MedicalRequestId == r.Id && a.DeletedAt == null && a.Stage != DocumentStage.Communication),
                r.CheckedInAt != null,
                r.ResultsRecordedAt != null))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<DocumentTypeFacts?> GetDocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
        db.DocumentTypes.AsNoTracking()
            .Where(t => t.Id == documentTypeId)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive, t.Sensitivity))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<DocumentTypeFacts>> ListDocumentTypesAsync(CancellationToken cancellationToken) =>
        await db.DocumentTypes.AsNoTracking()
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive, t.Sensitivity))
            .ToListAsync(cancellationToken);

    public async Task<StageStoreResult> AddAsync(
        int requestId, NewAttachment attachment, string stage, int maxFiles, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return new StageStoreResult(StageStoreOutcome.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Lock the request row until commit: parallel uploads wait here, and the status, count and duplicate check
        // below can't change before the insert. A lock doesn't change xmin, so the request's version stays.
        var locked = await db.Database
            .SqlQuery<int>($"""
                SELECT "Id" AS "Value" FROM "MedicalRequests"
                WHERE "Id" = {requestId} AND "ClientId" = {clientId}
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            return new StageStoreResult(StageStoreOutcome.NotFound);
        }

        var request = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new { r.Stage, Confirmed = r.ScheduleConfirmedAt != null, CheckedIn = r.CheckedInAt != null, HasResults = r.ResultsRecordedAt != null })
            .SingleAsync(cancellationToken);
        if (StageDocumentService.StageOf(request.Stage, request.Confirmed, request.CheckedIn, request.HasResults) != stage)
        {
            return new StageStoreResult(StageStoreOutcome.DocumentsClosed, Status: request.Stage);
        }

        var active = db.MedicalRequestAttachments.Where(a => a.MedicalRequestId == requestId && a.DeletedAt == null && a.Stage != DocumentStage.Communication);
        if (await active.CountAsync(cancellationToken) >= maxFiles)
        {
            return new StageStoreResult(StageStoreOutcome.TooMany);
        }

        if (await active.AnyAsync(a => a.Sha256 == attachment.Sha256, cancellationToken))
        {
            return new StageStoreResult(StageStoreOutcome.Duplicate);
        }

        var row = new MedicalRequestAttachment
        {
            ClientId = clientId,
            MedicalRequestId = requestId,
            DocumentTypeId = attachment.DocumentTypeId,
            OriginalFileName = attachment.FileName,
            ContentType = attachment.ContentType,
            SizeBytes = attachment.SizeBytes,
            Sha256 = attachment.Sha256,
            StorageKey = attachment.StorageKey,
            IncludeInRequest = true,
            Stage = stage,
        };
        db.MedicalRequestAttachments.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ActiveIndex })
        {
            // Not reachable while the lock is held; the unique index is the final guarantee.
            db.ChangeTracker.Clear();
            return new StageStoreResult(StageStoreOutcome.Duplicate);
        }

        await transaction.CommitAsync(cancellationToken);
        var typeName = await db.DocumentTypes.AsNoTracking()
            .Where(t => t.Id == attachment.DocumentTypeId)
            .Select(t => t.Name)
            .SingleAsync(cancellationToken);
        return new StageStoreResult(
            StageStoreOutcome.Done,
            new StageDocumentUploaded(row.Id, row.OriginalFileName, typeName, row.ContentType, row.SizeBytes, row.Stage, row.CreatedAt));
    }
}
