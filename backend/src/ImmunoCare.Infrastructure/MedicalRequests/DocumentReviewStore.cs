using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The reads document verification shares (medical-request-document-verification.md): the requirements snapshot and
/// the request's documents with their review, superseded ones included. Never storage keys.
/// </summary>
internal static class DocumentReviewReads
{
    public static async Task<IReadOnlyList<RequirementData>> RequirementsAsync(ImmunoCareDbContext db, int requestId, CancellationToken cancellationToken) =>
        await db.MedicalRequestDocumentRequirements.AsNoTracking()
            .Where(r => r.MedicalRequestId == requestId)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Id)
            .Select(r => new RequirementData(
                r.Id, r.DocumentTypeId, r.DocumentType.Name, r.DocumentType.Sensitivity, r.Level, r.Condition, r.Evaluation,
                r.OverrideApplies, r.OverrideReason, r.OverrideBy, r.OverrideAt, r.SortOrder, r.Version))
            .ToListAsync(cancellationToken);

    /// <summary>The request's documents that aren't deleted, every stage, oldest first.</summary>
    public static async Task<IReadOnlyList<ReviewDocumentData>> DocumentsAsync(ImmunoCareDbContext db, int requestId, CancellationToken cancellationToken) =>
        await db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => a.MedicalRequestId == requestId && a.IncludeInRequest && a.DeletedAt == null && a.Stage != DocumentStage.Communication)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new ReviewDocumentData(
                a.Id, a.OriginalFileName, a.DocumentTypeId, a.DocumentType.Name, a.ContentType, a.SizeBytes, a.Stage, a.DocumentType.Sensitivity,
                a.CreatedBy, a.CreatedAt, a.VerificationStatus, a.ReviewedBy, a.ReviewedAt, a.RejectionReasonCode,
                // The reason's name; its code when the client's lookup no longer has it.
                a.RejectionReasonCode == null
                    ? null
                    : db.DocumentRejectionReasons.Where(r => r.Code == a.RejectionReasonCode).Select(r => r.Name).FirstOrDefault() ?? a.RejectionReasonCode,
                a.ReviewNote, a.ReplacesAttachmentId, a.VerificationBackfilled, a.Version))
            .ToListAsync(cancellationToken);

    /// <summary>The requirements of many requests at once, for the hub's issue rules.</summary>
    public static async Task<ILookup<int, RequirementData>> RequirementsAsync(
        ImmunoCareDbContext db, IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken) =>
        (await db.MedicalRequestDocumentRequirements.AsNoTracking()
            .Where(r => requestIds.Contains(r.MedicalRequestId))
            .Select(r => new
            {
                r.MedicalRequestId,
                // Rules only: no name and no reason leaves the database.
                Data = new RequirementData(
                    r.Id, r.DocumentTypeId, string.Empty, r.DocumentType.Sensitivity, r.Level, r.Condition, r.Evaluation,
                    r.OverrideApplies, null, r.OverrideBy, r.OverrideAt, r.SortOrder, r.Version),
            })
            .ToListAsync(cancellationToken))
        .ToLookup(r => r.MedicalRequestId, r => r.Data);

    /// <summary>The documents of many requests, as <see cref="DocumentsAsync"/> but without a file name, a type name or a note.</summary>
    public static async Task<ILookup<int, ReviewDocumentData>> DocumentStatesAsync(
        ImmunoCareDbContext db, IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken) =>
        (await db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => requestIds.Contains(a.MedicalRequestId) && a.IncludeInRequest && a.DeletedAt == null && a.Stage != DocumentStage.Communication)
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new
            {
                a.MedicalRequestId,
                Data = new ReviewDocumentData(
                    a.Id, string.Empty, a.DocumentTypeId, string.Empty, a.ContentType, a.SizeBytes, a.Stage, a.DocumentType.Sensitivity,
                    a.CreatedBy, a.CreatedAt, a.VerificationStatus, a.ReviewedBy, a.ReviewedAt, a.RejectionReasonCode, null,
                    null, a.ReplacesAttachmentId, a.VerificationBackfilled, a.Version),
            })
            .ToListAsync(cancellationToken))
        .ToLookup(a => a.MedicalRequestId, a => a.Data);
}

/// <summary>The Documents tab's reads (section 14.2), for the request the caller has already opened.</summary>
internal sealed class DocumentsTabStore(ImmunoCareDbContext db) : IDocumentsTabStore
{
    public Task<IReadOnlyList<RequirementData>> RequirementsAsync(int requestId, CancellationToken cancellationToken) =>
        DocumentReviewReads.RequirementsAsync(db, requestId, cancellationToken);

    public Task<IReadOnlyList<ReviewDocumentData>> DocumentsAsync(int requestId, CancellationToken cancellationToken) =>
        DocumentReviewReads.DocumentsAsync(db, requestId, cancellationToken);

    public async Task<IReadOnlyList<string>> VerifierRolesAsync(CancellationToken cancellationToken) =>
        await db.Roles.AsNoTracking()
            .Where(r => r.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsVerifyDocuments))
            .OrderBy(r => r.Name)
            .Select(r => r.Name)
            .ToListAsync(cancellationToken);
}

/// <summary>
/// The review commands' database work (D3 to D5). Limited to the current client by the DbContext's filters and the
/// lock's <c>ClientId</c>; visibility follows decision 8 (an approver opens any submitted request, everyone their own).
/// </summary>
internal sealed class DocumentReviewStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IDocumentReviewStore
{
    public async Task<IDocumentReviewSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return null;
        }

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // Lock the request row until the transaction ends: reviews, uploads, approvals and status changes of the
            // request wait here. A lock doesn't change xmin. Drafts are never reviewed.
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

            var state = await db.MedicalRequests.AsNoTracking()
                .Where(r => r.Id == requestId)
                .Select(r => new ReviewState(r.Id, r.Stage, r.ClientId, r.CrewMemberId))
                .SingleAsync(cancellationToken);
            return new DocumentReviewSession(db, transaction, state);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public async Task<IReadOnlyList<RejectionReasonView>> RejectionReasonsAsync(CancellationToken cancellationToken) =>
        await db.DocumentRejectionReasons.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new RejectionReasonView(r.Code, r.Name, r.Code == DocumentRejectionReason.OtherCode))
            .ToListAsync(cancellationToken);
}

/// <summary>One review transaction; disposing it without committing rolls everything back.</summary>
internal sealed class DocumentReviewSession(ImmunoCareDbContext db, IDbContextTransaction transaction, ReviewState state) : IDocumentReviewSession
{
    private const string ActiveIndex = "IX_MedicalRequestAttachments_Active";
    private const string ReplacesIndex = "IX_MedicalRequestAttachments_Replaces";

    private bool committed;

    public ReviewState State => state;

    public async Task<ReviewByKey?> ReviewByKeyAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        await db.MedicalRequestDocumentReviews.AsNoTracking()
            .Where(r => r.MedicalRequestId == state.Id && r.IdempotencyKey == idempotencyKey)
            .Select(r => new ReviewByKey(r.Action, r.AttachmentId, r.NewAttachmentId, r.RequirementId))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
        RequestKeyUses.FindAsync(db, state.Id, idempotencyKey, cancellationToken);

    public Task<ReviewAttachmentFacts?> AttachmentAsync(int attachmentId, CancellationToken cancellationToken) =>
        db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => a.Id == attachmentId && a.MedicalRequestId == state.Id && a.IncludeInRequest && a.DeletedAt == null && a.Stage != DocumentStage.Communication)
            .Select(a => new ReviewAttachmentFacts(
                a.Id, a.DocumentTypeId, a.DocumentType.Sensitivity, a.Stage, a.CreatedBy, a.VerificationStatus,
                db.MedicalRequestAttachments.Any(n => n.MedicalRequestId == a.MedicalRequestId && n.ReplacesAttachmentId == a.Id),
                a.Version))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<ReviewRequirementFacts?> RequirementAsync(int requirementId, CancellationToken cancellationToken)
    {
        var row = await db.MedicalRequestDocumentRequirements.AsNoTracking()
            .Where(r => r.Id == requirementId && r.MedicalRequestId == state.Id)
            .Select(r => new { r.Id, r.DocumentTypeId, r.Level, r.Evaluation, r.OverrideApplies, r.Version })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : new ReviewRequirementFacts(
                row.Id, row.DocumentTypeId, row.Level,
                row.OverrideApplies switch
                {
                    true => RequirementApplicability.Applies,
                    false => RequirementApplicability.DoesNotApply,
                    null => row.Evaluation,
                },
                row.Version);
    }

    public Task<bool> IsRequirementTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
        db.MedicalRequestDocumentRequirements.AnyAsync(r => r.MedicalRequestId == state.Id && r.DocumentTypeId == documentTypeId, cancellationToken);

    public Task<bool> RejectionReasonActiveAsync(string code, CancellationToken cancellationToken) =>
        db.DocumentRejectionReasons.AnyAsync(r => r.Code == code && r.IsActive, cancellationToken);

    public Task<DocumentTypeFacts?> DocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken) =>
        db.DocumentTypes.AsNoTracking()
            .Where(t => t.Id == documentTypeId)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive, t.Sensitivity))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<uint> CommitVerdictAsync(DocumentVerdict verdict, CancellationToken cancellationToken)
    {
        var attachment = await db.MedicalRequestAttachments.SingleAsync(a => a.Id == verdict.AttachmentId && a.MedicalRequestId == state.Id, cancellationToken);
        if (verdict.Verified)
        {
            attachment.Verify(verdict.By, verdict.At, verdict.Text);
        }
        else
        {
            attachment.Reject(verdict.By, verdict.At, verdict.ReasonCode!, verdict.Text);
        }

        AddReview(verdict.Verified ? DocumentReviewAction.Verified : DocumentReviewAction.Rejected, verdict.By, verdict.At, verdict.IdempotencyKey,
            attachmentId: attachment.Id, code: verdict.ReasonCode);

        // The change history (the attachment's update, the review's insert) is written in this save; no log or outbox gets the text.
        await db.SaveChangesAsync(cancellationToken);
        await CommitAsync(cancellationToken);
        return attachment.Version;
    }

    public async Task<uint> CommitApplicabilityAsync(ApplicabilityChange change, CancellationToken cancellationToken)
    {
        var requirement = await db.MedicalRequestDocumentRequirements.SingleAsync(
            r => r.Id == change.RequirementId && r.MedicalRequestId == state.Id, cancellationToken);
        requirement.SetApplicability(change.Applies, change.Reason, change.By, change.At);
        AddReview(DocumentReviewAction.ApplicabilitySet, change.By, change.At, change.IdempotencyKey,
            requirementId: requirement.Id, code: change.Applies ? "applies" : "does-not-apply");

        await db.SaveChangesAsync(cancellationToken);
        await CommitAsync(cancellationToken);
        return requirement.Version;
    }

    public async Task<ReviewUploadResult> CommitUploadAsync(
        NewAttachment attachment, int? replaces, int by, DateTimeOffset at, Guid? idempotencyKey, int maxFiles, CancellationToken cancellationToken)
    {
        // The row lock is held, so the count and duplicate check can't change before the insert.
        var active = db.MedicalRequestAttachments.Where(a => a.MedicalRequestId == state.Id && a.DeletedAt == null && a.Stage != DocumentStage.Communication);
        if (await active.CountAsync(cancellationToken) >= maxFiles)
        {
            return new ReviewUploadResult(ReviewUploadOutcome.TooMany);
        }

        if (await active.AnyAsync(a => a.Sha256 == attachment.Sha256, cancellationToken))
        {
            return new ReviewUploadResult(ReviewUploadOutcome.Duplicate);
        }

        var row = new MedicalRequestAttachment
        {
            ClientId = state.ClientId,
            MedicalRequestId = state.Id,
            DocumentTypeId = attachment.DocumentTypeId,
            OriginalFileName = attachment.FileName,
            ContentType = attachment.ContentType,
            SizeBytes = attachment.SizeBytes,
            Sha256 = attachment.Sha256,
            StorageKey = attachment.StorageKey,
            IncludeInRequest = true,
            Stage = DocumentStage.RequestCreation,
            ReplacesAttachmentId = replaces,
        };
        row.StartReview();
        db.MedicalRequestAttachments.Add(row);
        try
        {
            // The new row's id first: the review row points at it.
            await db.SaveChangesAsync(cancellationToken);
            if (replaces is { } old)
            {
                AddReview(DocumentReviewAction.Replaced, by, at, idempotencyKey!.Value, attachmentId: old, newAttachmentId: row.Id);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: ActiveIndex or ReplacesIndex })
        {
            // Not reachable while the lock is held; the unique indexes are the final guarantee.
            db.ChangeTracker.Clear();
            return new ReviewUploadResult(ReviewUploadOutcome.Duplicate);
        }

        await CommitAsync(cancellationToken);
        return new ReviewUploadResult(ReviewUploadOutcome.Done, row.Id, row.Version);
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        if (!committed)
        {
            // A refused or failed command leaves nothing behind, not even in the change tracker.
            db.ChangeTracker.Clear();
        }
    }

    private void AddReview(
        DocumentReviewAction action, int by, DateTimeOffset at, Guid key, int? attachmentId = null, int? newAttachmentId = null, int? requirementId = null,
        string? code = null) =>
        db.MedicalRequestDocumentReviews.Add(new MedicalRequestDocumentReview
        {
            ClientId = state.ClientId,
            MedicalRequestId = state.Id,
            Action = action,
            AttachmentId = attachmentId,
            NewAttachmentId = newAttachmentId,
            RequirementId = requirementId,
            Code = code,
            ActedBy = by,
            ActedAt = at,
            IdempotencyKey = key,
        });

    private async Task CommitAsync(CancellationToken cancellationToken)
    {
        await transaction.CommitAsync(cancellationToken);
        committed = true;
    }
}
