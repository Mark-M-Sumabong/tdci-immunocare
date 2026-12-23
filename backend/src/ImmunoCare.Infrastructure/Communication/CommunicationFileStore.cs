using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ImmunoCare.Infrastructure.Communication;

/// <summary>
/// Message files' database work (medical-request-audit-communication.md, B1): attachments at the <c>communication</c>
/// stage. Limited to the current client by the DbContext's filters and the lock's <c>ClientId</c>.
/// </summary>
internal sealed class CommunicationFileStore(ImmunoCareDbContext db, ICurrentClient currentClient) : ICommunicationFileStore
{
    private const string ActiveIndex = "IX_MedicalRequestAttachments_Active";

    public async Task<IReadOnlyList<DocumentTypeFacts>> DocumentTypesAsync(CancellationToken cancellationToken) =>
        await db.DocumentTypes.AsNoTracking()
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive, t.Sensitivity))
            .ToListAsync(cancellationToken);

    public Task<DocumentTypeFacts?> DocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
        db.DocumentTypes.AsNoTracking()
            .Where(t => t.Id == documentTypeId)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive, t.Sensitivity))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<(MessageFileStoreOutcome Outcome, MessageFileUploaded? File)> AddAsync(
        int requestId, NewAttachment attachment, int maxFiles, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return (MessageFileStoreOutcome.NotFound, null);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Lock the request row until commit, as the stage uploads do: the count and the duplicate check can't change
        // before the insert. A lock doesn't change xmin, so the request's version stays.
        var locked = await db.Database
            .SqlQuery<int>($"""
                SELECT "Id" AS "Value" FROM "MedicalRequests"
                WHERE "Id" = {requestId} AND "ClientId" = {clientId} AND "Stage" <> 'Draft'
                FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
        if (locked.Count == 0)
        {
            return (MessageFileStoreOutcome.NotFound, null);
        }

        var files = db.MedicalRequestAttachments.Where(a => a.MedicalRequestId == requestId && a.DeletedAt == null && a.Stage == DocumentStage.Communication);
        if (await files.CountAsync(cancellationToken) >= maxFiles)
        {
            return (MessageFileStoreOutcome.TooMany, null);
        }

        // The unique index covers every stage, so the same content can't be a document and a message file at once.
        if (await db.MedicalRequestAttachments.AnyAsync(a => a.MedicalRequestId == requestId && a.DeletedAt == null && a.Sha256 == attachment.Sha256, cancellationToken))
        {
            return (MessageFileStoreOutcome.Duplicate, null);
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
            IncludeInRequest = false,
            Stage = DocumentStage.Communication,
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
            return (MessageFileStoreOutcome.Duplicate, null);
        }

        await transaction.CommitAsync(cancellationToken);
        var typeName = await db.DocumentTypes.AsNoTracking()
            .Where(t => t.Id == attachment.DocumentTypeId)
            .Select(t => t.Name)
            .SingleAsync(cancellationToken);
        return (MessageFileStoreOutcome.Done, new MessageFileUploaded(row.Id, row.OriginalFileName, typeName, row.ContentType, row.SizeBytes, row.CreatedAt));
    }

    public Task<MessageFileData?> FileAsync(int messageId, int attachmentId, CancellationToken cancellationToken) =>
        (from link in db.CommunicationMessageAttachments.AsNoTracking()
         where link.MessageId == messageId && link.AttachmentId == attachmentId
         join message in db.CommunicationMessages on link.MessageId equals message.Id
         join thread in db.CommunicationThreads on message.ThreadId equals thread.Id
         join file in db.MedicalRequestAttachments on link.AttachmentId equals file.Id
         where file.DeletedAt == null && file.Stage == DocumentStage.Communication
         select new MessageFileData(
             file.Id,
             message.Id,
             thread.MedicalRequestId,
             thread.Sensitivity,
             message.RetractedAt != null,
             file.OriginalFileName,
             file.ContentType,
             file.SizeBytes,
             file.StorageKey,
             file.DocumentType.Sensitivity))
        .SingleOrDefaultAsync(cancellationToken);
}
