using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Step 4's attachments in the database (section 13). Like the other draft stores: every query is limited to the
/// current client by the DbContext's filters and to the current user's own requests here, and the change history of
/// each save is written in the same transaction by the interceptor (file names and storage keys masked).
/// Uploads and deletes never change the request's version (section 13.7).
/// </summary>
internal sealed class AttachmentStore(ImmunoCareDbContext db, ICurrentClient currentClient, ICurrentUser currentUser, TimeProvider clock)
    : IAttachmentStore
{
    private const string ActiveIndex = "IX_MedicalRequestAttachments_Active";

    public Task<AttachmentDraftFacts?> GetDraftAsync(int draftId, CancellationToken cancellationToken) =>
        OwnRequests().AsNoTracking()
            .Where(r => r.Id == draftId)
            .Select(r => new AttachmentDraftFacts(
                r.Id,
                r.ClientId,
                r.CrewMemberId,
                r.Stage == MedicalRequestStage.Draft,
                r.PackageId,
                db.MedicalRequestAttachments.Count(a => a.MedicalRequestId == r.Id && a.DeletedAt == null && a.Stage != DocumentStage.Communication)))
            .SingleOrDefaultAsync(cancellationToken)!;

    // Step 4 offers and accepts Standard types only: the clinic's reports (M5) and the clearance certificate (R12) come later.
    public async Task<IReadOnlyList<DocumentTypeFacts>> ListDocumentTypesAsync(CancellationToken cancellationToken) =>
        await db.DocumentTypes.AsNoTracking()
            .Where(t => t.IsActive && t.Sensitivity == DocumentSensitivity.Standard)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive, t.Sensitivity))
            .ToListAsync(cancellationToken);

    public Task<DocumentTypeFacts?> GetDocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
        db.DocumentTypes.AsNoTracking()
            .Where(t => t.Id == documentTypeId && t.Sensitivity == DocumentSensitivity.Standard)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive, t.Sensitivity))
            .SingleOrDefaultAsync(cancellationToken)!;

    public async Task<IReadOnlyList<DocumentTypeFacts>> ListRequiredDocumentTypesAsync(int packageId, CancellationToken cancellationToken) =>
        await db.PackageRequiredDocumentTypes.AsNoTracking()
            // D1 (change 1): only Required types block Step 4; Optional and Conditional ones are checked at review.
            .Where(r => r.PackageId == packageId && r.Level == RequirementLevel.Required)
            .Select(r => r.DocumentType)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<StoredAttachment>> ListAsync(int draftId, CancellationToken cancellationToken) =>
        await Stored(OwnAttachments().Where(a => a.MedicalRequestId == draftId && a.DeletedAt == null)
                .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id))
            .ToListAsync(cancellationToken);

    public Task<StoredAttachment?> GetAsync(int draftId, int attachmentId, CancellationToken cancellationToken) =>
        Stored(OwnAttachments().Where(a => a.Id == attachmentId && a.MedicalRequestId == draftId && a.DeletedAt == null))
            .SingleOrDefaultAsync(cancellationToken)!;

    public async Task<AttachmentStoreResult> AddAsync(int draftId, NewAttachment attachment, int maxFiles, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId || currentUser.UserId is not { } userId)
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.NotFound);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Lock the caller's request row until commit (13.3): parallel uploads to it wait here, so the count and the
        // draft status read below can't change before the insert. A lock doesn't change xmin, so the request's
        // version (Steps 1–3) stays as it is.
        var stage = await db.Database
            .SqlQuery<string>($"""
                SELECT "Stage" AS "Value" FROM "MedicalRequests"
                WHERE "Id" = {draftId} AND "ClientId" = {clientId} AND "CreatedBy" = {userId}
                FOR UPDATE
                """)
            .SingleOrDefaultAsync(cancellationToken);
        if (stage is null)
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.NotFound);
        }

        if (stage != nameof(MedicalRequestStage.Draft))
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.NotADraft);
        }

        var active = db.MedicalRequestAttachments.Where(a => a.MedicalRequestId == draftId && a.DeletedAt == null && a.Stage != DocumentStage.Communication);
        if (await active.CountAsync(cancellationToken) >= maxFiles)
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.TooMany);
        }

        if (await active.AnyAsync(a => a.Sha256 == attachment.Sha256, cancellationToken))
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.Duplicate);
        }

        var row = new MedicalRequestAttachment
        {
            ClientId = clientId,
            MedicalRequestId = draftId,
            DocumentTypeId = attachment.DocumentTypeId,
            OriginalFileName = attachment.FileName,
            ContentType = attachment.ContentType,
            SizeBytes = attachment.SizeBytes,
            Sha256 = attachment.Sha256,
            StorageKey = attachment.StorageKey,
            IncludeInRequest = attachment.IncludeInRequest,
        };
        db.MedicalRequestAttachments.Add(row);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ActiveIndex })
        {
            // Not reachable while the lock is held; the unique index is the final guarantee.
            return new AttachmentStoreResult(AttachmentStoreOutcome.Duplicate);
        }

        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return new AttachmentStoreResult(AttachmentStoreOutcome.Done, await GetAsync(draftId, row.Id, cancellationToken));
    }

    public async Task<AttachmentStoreResult> UpdateAsync(
        int draftId, int attachmentId, uint version, int? documentTypeId, bool? includeInRequest, CancellationToken cancellationToken)
    {
        var found = await OwnAttachments()
            .Where(a => a.Id == attachmentId && a.MedicalRequestId == draftId && a.DeletedAt == null)
            .Select(a => new { Attachment = a, a.MedicalRequest.Stage })
            .SingleOrDefaultAsync(cancellationToken);
        if (found is null)
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.NotFound);
        }

        if (found.Stage != MedicalRequestStage.Draft)
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.NotADraft);
        }

        var attachment = found.Attachment;
        if (attachment.Version != version)
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.StaleVersion);
        }

        if (documentTypeId is { } typeId)
        {
            attachment.DocumentTypeId = typeId;
        }

        if (includeInRequest is { } include)
        {
            attachment.IncludeInRequest = include;
        }

        // The UPDATE carries "WHERE xmin = version": a change by someone else in between fails here.
        db.Entry(attachment).Property(a => a.Version).OriginalValue = version;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new AttachmentStoreResult(AttachmentStoreOutcome.StaleVersion);
        }

        db.ChangeTracker.Clear();
        return new AttachmentStoreResult(AttachmentStoreOutcome.Done, await GetAsync(draftId, attachmentId, cancellationToken));
    }

    public async Task<AttachmentStoreOutcome> DeleteAsync(int draftId, int attachmentId, CancellationToken cancellationToken)
    {
        // Deletes don't send a version (13.7): a change saved in between (type, include) is simply deleted with it.
        for (var attempt = 0; ; attempt++)
        {
            var found = await OwnAttachments()
                .Where(a => a.Id == attachmentId && a.MedicalRequestId == draftId)
                .Select(a => new { Attachment = a, a.MedicalRequest.Stage })
                .SingleOrDefaultAsync(cancellationToken);
            if (found is null)
            {
                return AttachmentStoreOutcome.NotFound;
            }

            if (found.Stage != MedicalRequestStage.Draft)
            {
                return AttachmentStoreOutcome.NotADraft;
            }

            if (found.Attachment.IsDeleted)
            {
                return AttachmentStoreOutcome.Done;
            }

            // Soft delete: the row stays and is never served again; the file is purged later (13.8, TODO(retention)).
            found.Attachment.Delete(clock.GetUtcNow(), currentUser.UserId);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return AttachmentStoreOutcome.Done;
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<DraftUpdateOutcome> UpdateRemarksAsync(int draftId, uint version, string? remarks, CancellationToken cancellationToken)
    {
        var request = await OwnRequests().SingleOrDefaultAsync(r => r.Id == draftId, cancellationToken);
        if (request is null)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.NotFound);
        }

        if (request.Stage != MedicalRequestStage.Draft)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.NotADraft);
        }

        if (request.Version != version)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion);
        }

        request.Remarks = remarks;
        // Always written, like Steps 1–3: the UPDATE carries "WHERE xmin = version" and the version moves on.
        var entry = db.Entry(request);
        entry.Property(r => r.Version).OriginalValue = version;
        entry.Property(r => r.ModifiedAt).IsModified = true;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion);
        }

        return new DraftUpdateOutcome(DraftSaveOutcome.Saved, new DraftSaved(request.Id, request.RequestNumber, request.Stage, request.Version));
    }

    /// <summary>The current user's requests (none without a signed-in user).</summary>
    private IQueryable<MedicalRequest> OwnRequests()
    {
        var userId = currentUser.UserId;
        return db.MedicalRequests.Where(r => userId != null && r.CreatedBy == userId);
    }

    /// <summary>Attachments on the current user's requests, deleted ones included.</summary>
    private IQueryable<MedicalRequestAttachment> OwnAttachments()
    {
        var userId = currentUser.UserId;
        return db.MedicalRequestAttachments.Where(a => userId != null && a.MedicalRequest.CreatedBy == userId && a.Stage != DocumentStage.Communication);
    }

    private static IQueryable<StoredAttachment> Stored(IQueryable<MedicalRequestAttachment> attachments) =>
        attachments.AsNoTracking().Select(a => new StoredAttachment(
            a.Id,
            a.OriginalFileName,
            a.ContentType,
            a.SizeBytes,
            new DocumentTypeFacts(a.DocumentType.Id, a.DocumentType.Code, a.DocumentType.Name, a.DocumentType.IsActive),
            a.IncludeInRequest,
            a.CreatedAt,
            a.Version,
            a.StorageKey));
}
