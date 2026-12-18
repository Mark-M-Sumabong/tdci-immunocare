using System.Globalization;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

/// <summary>A document type as the screen shows it (GET .../lookups/document-types).</summary>
/// <param name="Clinical">A clinical type (M6): sent only when true, so the upload dialog can say it can't be read
/// back without <c>view-clinical-documents</c>.</param>
public sealed record DocumentTypeView(
    int Id,
    string Code,
    string Name,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Clinical = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Clearance = false);

/// <summary>An attachment as the API returns it: never its storage key or a URL (section 13.10).</summary>
public sealed record AttachmentView(
    int Id,
    string FileName,
    string ContentType,
    long SizeBytes,
    DocumentTypeView DocumentType,
    bool IncludeInRequest,
    DateTimeOffset UploadedAt,
    uint Version);

/// <summary>One required document type and whether an included attachment of it exists.</summary>
public sealed record RequiredDocumentView(DocumentTypeView DocumentType, bool Attached);

/// <summary>GET .../drafts/{id}/required-documents: the package's required types, in display order.</summary>
public sealed record RequiredDocumentsView(IReadOnlyList<RequiredDocumentView> Required, int AttachedCount, int RequiredCount)
{
    public static readonly RequiredDocumentsView None = new([], 0, 0);

    /// <summary>The required types without an included attachment.</summary>
    public IReadOnlyList<DocumentTypeView> Missing => Required.Where(r => !r.Attached).Select(r => r.DocumentType).ToList();

    /// <summary>Matches the attachments against the required types: an included attachment of a type satisfies it.</summary>
    public static RequiredDocumentsView Of(IReadOnlyList<DocumentTypeFacts> required, IReadOnlyCollection<StoredAttachment> attachments)
    {
        var included = attachments.Where(a => a.IncludeInRequest).Select(a => a.DocumentType.Id).ToHashSet();
        var rows = required.Select(t => new RequiredDocumentView(t.View, included.Contains(t.Id))).ToList();
        return new RequiredDocumentsView(rows, rows.Count(r => r.Attached), rows.Count);
    }
}

/// <summary>The draft an attachment belongs to, as Step 4 needs it; only the caller's own drafts.</summary>
/// <param name="PackageId">Step 2's package, which decides the required documents.</param>
/// <param name="AttachmentCount">Attachments that aren't deleted.</param>
public sealed record AttachmentDraftFacts(int DraftId, int ClientId, int CrewMemberId, bool IsDraft, int? PackageId, int AttachmentCount);

public sealed record DocumentTypeFacts(int Id, string Code, string Name, bool IsActive, DocumentSensitivity Sensitivity = DocumentSensitivity.Standard)
{
    public DocumentTypeView View => new(Id, Code, Name, Sensitivity == DocumentSensitivity.Clinical, Sensitivity == DocumentSensitivity.Clearance);

    /// <summary>
    /// Whether an upload to this stage may use the type: a clinical type (the clinic's reports, M5) or the clearance
    /// certificate (R3) only from the Medical Examination on. Step 4 and Clinic Scheduling neither offer nor accept one.
    /// </summary>
    public bool OfferedAt(string? stage) =>
        Sensitivity == DocumentSensitivity.Standard || stage is DocumentStage.MedicalExamination or DocumentStage.ResultsClearance;
}

/// <summary>A stored attachment that isn't deleted, with its storage key (never returned by the API).</summary>
public sealed record StoredAttachment(
    int Id,
    string FileName,
    string ContentType,
    long SizeBytes,
    DocumentTypeFacts DocumentType,
    bool IncludeInRequest,
    DateTimeOffset UploadedAt,
    uint Version,
    string StorageKey)
{
    public AttachmentView View => new(Id, FileName, ContentType, SizeBytes, DocumentType.View, IncludeInRequest, UploadedAt, Version);
}

/// <summary>A checked upload, ready to be recorded.</summary>
public sealed record NewAttachment(
    int DocumentTypeId,
    string FileName,
    string ContentType,
    long SizeBytes,
    string Sha256,
    string StorageKey,
    bool IncludeInRequest);

/// <summary>What a store change reports (the store knows nothing about validation).</summary>
public enum AttachmentStoreOutcome
{
    Done,

    /// <summary>No such draft (or attachment on it) for the caller.</summary>
    NotFound,

    NotADraft,

    /// <summary>The attachment was changed since it was loaded (its own version).</summary>
    StaleVersion,

    /// <summary>The request already has <see cref="AttachmentRules.MaxFilesPerRequest"/> attachments.</summary>
    TooMany,

    /// <summary>The same content is already attached to the request.</summary>
    Duplicate,
}

public sealed record AttachmentStoreResult(AttachmentStoreOutcome Outcome, StoredAttachment? Attachment = null);

/// <summary>
/// Data access for Step 4's attachments, always within the current client and only for the caller's own drafts.
/// Implemented in Infrastructure (Module 2).
/// </summary>
public interface IAttachmentStore
{
    /// <summary>Null when the draft doesn't exist in the client or is another user's.</summary>
    Task<AttachmentDraftFacts?> GetDraftAsync(int draftId, CancellationToken cancellationToken);

    /// <summary>The client's active document types, in display order.</summary>
    Task<IReadOnlyList<DocumentTypeFacts>> ListDocumentTypesAsync(CancellationToken cancellationToken);

    /// <summary>A document type of the client, whatever its status; null when it doesn't exist in the client.</summary>
    Task<DocumentTypeFacts?> GetDocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken);

    /// <summary>The document types the package marks Required (active or not), in display order; not Optional or Conditional ones (D1).</summary>
    Task<IReadOnlyList<DocumentTypeFacts>> ListRequiredDocumentTypesAsync(int packageId, CancellationToken cancellationToken);

    /// <summary>The draft's attachments that aren't deleted, oldest first.</summary>
    Task<IReadOnlyList<StoredAttachment>> ListAsync(int draftId, CancellationToken cancellationToken);

    /// <summary>The attachment on the draft; null when it isn't there or is deleted.</summary>
    Task<StoredAttachment?> GetAsync(int draftId, int attachmentId, CancellationToken cancellationToken);

    /// <summary>
    /// Records the attachment. In one transaction it locks the request row (without changing its version), and checks
    /// again that the request is the caller's draft, that it has fewer than <paramref name="maxFiles"/> attachments,
    /// and that the same content isn't attached already.
    /// </summary>
    Task<AttachmentStoreResult> AddAsync(int draftId, NewAttachment attachment, int maxFiles, CancellationToken cancellationToken);

    /// <summary>Changes the type and/or the include flag if the attachment still has <paramref name="version"/>.</summary>
    Task<AttachmentStoreResult> UpdateAsync(
        int draftId, int attachmentId, uint version, int? documentTypeId, bool? includeInRequest, CancellationToken cancellationToken);

    /// <summary>Soft-deletes the attachment; <see cref="AttachmentStoreOutcome.Done"/> also when it was deleted already.</summary>
    Task<AttachmentStoreOutcome> DeleteAsync(int draftId, int attachmentId, CancellationToken cancellationToken);

    /// <summary>Saves the remarks (the same column as Step 1) if the draft still has <paramref name="version"/>.</summary>
    Task<DraftUpdateOutcome> UpdateRemarksAsync(int draftId, uint version, string? remarks, CancellationToken cancellationToken);
}

/// <summary>POST .../drafts/{id}/attachments as received: the multipart form's fields as text, the file as a stream.</summary>
/// <param name="Content">The file, readable and seekable; null when the form had none.</param>
/// <param name="FileName">The name the browser sent; only shown after cleaning, never logged.</param>
public sealed record AttachmentUploadInput(Stream? Content, string? FileName, string? DocumentTypeId, string? IncludeInRequest);

/// <summary>PATCH .../drafts/{id}/attachments/{attachmentId}: either field may be left out.</summary>
/// <param name="Version">The attachment's own version, from the list.</param>
public sealed record AttachmentChangeInput(uint? Version, int? DocumentTypeId, bool? IncludeInRequest);

public enum AttachmentOutcome
{
    Saved,

    /// <summary>Field errors, with a <c>code</c> (see <see cref="AttachmentErrorCodes"/>).</summary>
    Invalid,

    NotFound,
    StaleVersion,
    NotADraft,
}

/// <summary>The answer to an upload or a change.</summary>
public sealed record AttachmentResult(
    AttachmentOutcome Outcome,
    AttachmentView? Attachment = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null)
{
    public static AttachmentResult Invalid(string field, string message, string code) =>
        new(AttachmentOutcome.Invalid, Errors: new Dictionary<string, string[]> { [field] = [message] }, Code: code);

    public static AttachmentResult Invalid(FieldErrors errors, string code) =>
        new(AttachmentOutcome.Invalid, Errors: errors.ToDictionary(), Code: code);
}

public enum AttachmentDeleteOutcome
{
    Deleted,
    NotFound,
    NotADraft,
}

/// <summary>
/// A file to serve. <see cref="OpenAsync"/> opens the stored file only when called, so the caller can record the
/// access first (section 13.10: the view is audited before anything is streamed).
/// </summary>
/// <param name="CrewMemberId">The request's crew member, for the access log (never with the file name).</param>
public sealed record AttachmentContent(
    int DraftId,
    int AttachmentId,
    int CrewMemberId,
    string FileName,
    string ContentType,
    long SizeBytes,
    Func<CancellationToken, Task<Stream?>> OpenAsync);

/// <summary>
/// Step 4's attachments (section 13.10; permission medical-requests.create, the caller's own drafts only).
/// Implemented by <see cref="AttachmentService"/>.
/// </summary>
public interface IMedicalRequestAttachments
{
    Task<IReadOnlyList<DocumentTypeView>> ListDocumentTypesAsync(CancellationToken cancellationToken);

    /// <summary>Null when the draft isn't visible.</summary>
    Task<IReadOnlyList<AttachmentView>?> ListAsync(int draftId, CancellationToken cancellationToken);

    /// <summary>Null when the draft isn't visible.</summary>
    Task<RequiredDocumentsView?> GetRequiredDocumentsAsync(int draftId, CancellationToken cancellationToken);

    Task<AttachmentResult> UploadAsync(int draftId, AttachmentUploadInput input, CancellationToken cancellationToken);

    Task<AttachmentResult> UpdateAsync(int draftId, int attachmentId, AttachmentChangeInput input, CancellationToken cancellationToken);

    Task<AttachmentDeleteOutcome> DeleteAsync(int draftId, int attachmentId, CancellationToken cancellationToken);

    /// <summary>Null when the draft or the attachment isn't visible, or the attachment is deleted.</summary>
    Task<AttachmentContent?> GetContentAsync(int draftId, int attachmentId, CancellationToken cancellationToken);
}

/// <summary>
/// Checks uploads (section 13.3), stores the file, then records it. A file stored for an upload that ends up not
/// recorded is deleted again, so no file is left without a row.
/// </summary>
public sealed class AttachmentService(IAttachmentStore store, IFileStorage storage, IAttachmentScanner scanner, TimeProvider clock)
    : IMedicalRequestAttachments
{
    public async Task<IReadOnlyList<DocumentTypeView>> ListDocumentTypesAsync(CancellationToken cancellationToken) =>
        (await store.ListDocumentTypesAsync(cancellationToken)).Select(t => t.View).ToList();

    public async Task<IReadOnlyList<AttachmentView>?> ListAsync(int draftId, CancellationToken cancellationToken)
    {
        // A submitted request's files are not a draft's any more (section 14.12): the API answers not-a-draft.
        if (await store.GetDraftAsync(draftId, cancellationToken) is not { IsDraft: true })
        {
            return null;
        }

        return (await store.ListAsync(draftId, cancellationToken)).Select(a => a.View).ToList();
    }

    public async Task<RequiredDocumentsView?> GetRequiredDocumentsAsync(int draftId, CancellationToken cancellationToken)
    {
        var draft = await store.GetDraftAsync(draftId, cancellationToken);
        return draft is { IsDraft: true } ? await RequiredDocumentsAsync(store, draft, cancellationToken) : null;
    }

    /// <summary>The draft's required documents and which are attached (also used by the readiness check).</summary>
    public static async Task<RequiredDocumentsView> RequiredDocumentsAsync(
        IAttachmentStore store, AttachmentDraftFacts draft, CancellationToken cancellationToken)
    {
        if (draft.PackageId is not int packageId)
        {
            return RequiredDocumentsView.None;
        }

        var required = await store.ListRequiredDocumentTypesAsync(packageId, cancellationToken);
        if (required.Count == 0)
        {
            return RequiredDocumentsView.None;
        }

        return RequiredDocumentsView.Of(required, await store.ListAsync(draft.DraftId, cancellationToken));
    }

    public async Task<AttachmentResult> UploadAsync(int draftId, AttachmentUploadInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var documentTypeId = ParseId(input.DocumentTypeId);
        var include = ParseBool(input.IncludeInRequest, errors);

        var draft = await store.GetDraftAsync(draftId, cancellationToken);
        if (draft is null)
        {
            return new AttachmentResult(AttachmentOutcome.NotFound);
        }

        if (!draft.IsDraft)
        {
            return new AttachmentResult(AttachmentOutcome.NotADraft);
        }

        // The file's size and the request's count first: cheap, and the most likely problems.
        if (UploadChecks.Size(input.Content) is { } sizeError)
        {
            return sizeError;
        }

        if (draft.AttachmentCount >= AttachmentRules.MaxFilesPerRequest)
        {
            return AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.TooManyFiles, AttachmentErrorCodes.TooManyFiles);
        }

        await CheckDocumentTypeAsync(documentTypeId, currentTypeId: null, errors, cancellationToken);
        if (!errors.IsEmpty)
        {
            return AttachmentResult.Invalid(
                errors, errors.Has(AttachmentFields.DocumentTypeId) ? AttachmentErrorCodes.DocumentType : AttachmentErrorCodes.Invalid);
        }

        var content = input.Content!;
        var (fileError, inspected, kind, contentType) = await UploadChecks.ContentAsync(content, scanner, cancellationToken);
        if (fileError is not null)
        {
            return fileError;
        }

        var key = StorageKeys.New(draft.ClientId, clock.GetUtcNow());
        var attachment = new NewAttachment(
            documentTypeId!.Value, AttachmentFileName.Clean(input.FileName, kind!.Value), contentType!, inspected!.Length, inspected.Sha256, key, include ?? true);

        await storage.SaveAsync(key, content, cancellationToken);
        AttachmentStoreResult stored;
        try
        {
            stored = await store.AddAsync(draftId, attachment, AttachmentRules.MaxFilesPerRequest, cancellationToken);
        }
        catch
        {
            await storage.TryDeleteAsync(key, CancellationToken.None);
            throw;
        }

        if (stored.Outcome != AttachmentStoreOutcome.Done)
        {
            await storage.TryDeleteAsync(key, CancellationToken.None);
        }

        return stored.Outcome switch
        {
            AttachmentStoreOutcome.Done => new AttachmentResult(AttachmentOutcome.Saved, stored.Attachment!.View),
            AttachmentStoreOutcome.TooMany =>
                AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.TooManyFiles, AttachmentErrorCodes.TooManyFiles),
            AttachmentStoreOutcome.Duplicate =>
                AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileDuplicate, AttachmentErrorCodes.FileDuplicate),
            AttachmentStoreOutcome.NotADraft => new AttachmentResult(AttachmentOutcome.NotADraft),
            _ => new AttachmentResult(AttachmentOutcome.NotFound),
        };
    }

    public async Task<AttachmentResult> UpdateAsync(int draftId, int attachmentId, AttachmentChangeInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (input.Version is null)
        {
            errors.Add(AttachmentFields.Version, MedicalRequestDraftValidator.VersionRequired);
        }

        var draft = await store.GetDraftAsync(draftId, cancellationToken);
        var current = draft is null ? null : await store.GetAsync(draftId, attachmentId, cancellationToken);
        if (draft is null || current is null)
        {
            return new AttachmentResult(AttachmentOutcome.NotFound);
        }

        if (!draft.IsDraft)
        {
            return new AttachmentResult(AttachmentOutcome.NotADraft);
        }

        if (input.DocumentTypeId is not null)
        {
            await CheckDocumentTypeAsync(input.DocumentTypeId, current.DocumentType.Id, errors, cancellationToken);
        }

        if (!errors.IsEmpty)
        {
            return AttachmentResult.Invalid(
                errors, errors.Has(AttachmentFields.DocumentTypeId) ? AttachmentErrorCodes.DocumentType : AttachmentErrorCodes.Invalid);
        }

        var stored = await store.UpdateAsync(draftId, attachmentId, input.Version!.Value, input.DocumentTypeId, input.IncludeInRequest, cancellationToken);
        return stored.Outcome switch
        {
            AttachmentStoreOutcome.Done => new AttachmentResult(AttachmentOutcome.Saved, stored.Attachment!.View),
            AttachmentStoreOutcome.StaleVersion => new AttachmentResult(AttachmentOutcome.StaleVersion),
            AttachmentStoreOutcome.NotADraft => new AttachmentResult(AttachmentOutcome.NotADraft),
            _ => new AttachmentResult(AttachmentOutcome.NotFound),
        };
    }

    public async Task<AttachmentDeleteOutcome> DeleteAsync(int draftId, int attachmentId, CancellationToken cancellationToken) =>
        await store.DeleteAsync(draftId, attachmentId, cancellationToken) switch
        {
            AttachmentStoreOutcome.Done => AttachmentDeleteOutcome.Deleted,
            AttachmentStoreOutcome.NotADraft => AttachmentDeleteOutcome.NotADraft,
            _ => AttachmentDeleteOutcome.NotFound,
        };

    public async Task<AttachmentContent?> GetContentAsync(int draftId, int attachmentId, CancellationToken cancellationToken)
    {
        // Only a draft's files are served here; a submitted request's need their own permission (13.12, question 3).
        var draft = await store.GetDraftAsync(draftId, cancellationToken);
        var attachment = draft is { IsDraft: true } ? await store.GetAsync(draftId, attachmentId, cancellationToken) : null;
        if (draft is null || attachment is null)
        {
            return null;
        }

        var key = attachment.StorageKey;
        return new AttachmentContent(
            draft.DraftId, attachment.Id, draft.CrewMemberId, attachment.FileName, attachment.ContentType, attachment.SizeBytes,
            token => storage.OpenReadAsync(key, token));
    }

    /// <summary>
    /// The type must exist in the client and be active; an inactive type the attachment already has may be kept.
    /// </summary>
    private async Task CheckDocumentTypeAsync(int? documentTypeId, int? currentTypeId, FieldErrors errors, CancellationToken cancellationToken)
    {
        if (documentTypeId is not > 0)
        {
            errors.Add(AttachmentFields.DocumentTypeId, documentTypeId is null ? AttachmentMessages.ChooseDocumentType : AttachmentMessages.DocumentTypeUnavailable);
            return;
        }

        var type = await store.GetDocumentTypeAsync(documentTypeId.Value, cancellationToken);
        if (type is null || (!type.IsActive && type.Id != currentTypeId))
        {
            errors.Add(AttachmentFields.DocumentTypeId, AttachmentMessages.DocumentTypeUnavailable);
        }
    }

    /// <summary>A positive whole number, or null (missing or malformed: both mean "choose a type").</summary>
    private static int? ParseId(string? text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : (text is null or "" ? null : 0);

    private static bool? ParseBool(string? text, FieldErrors errors)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        if (bool.TryParse(text, out var value))
        {
            return value;
        }

        errors.Add(AttachmentFields.IncludeInRequest, AttachmentMessages.TrueOrFalse);
        return null;
    }
}

/// <summary>Step 4's checks of an uploaded file (section 13.3), shared with the stage uploads (S6).</summary>
public static class UploadChecks
{
    /// <summary>A file is there, not empty and not too large; null when it passes.</summary>
    public static AttachmentResult? Size(Stream? content)
    {
        if (content is null)
        {
            return AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileRequired, AttachmentErrorCodes.FileRequired);
        }

        if (content.Length == 0)
        {
            return AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileEmpty, AttachmentErrorCodes.FileEmpty);
        }

        return content.Length > AttachmentRules.MaxFileBytes
            ? AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileTooLarge, AttachmentErrorCodes.FileTooLarge)
            : null;
    }

    /// <summary>
    /// The content's real type, that it isn't damaged or encrypted, and the scanner. On success the error is null
    /// and the stream is back at its start.
    /// </summary>
    public static async Task<(AttachmentResult? Error, InspectedFile? File, AttachmentFileKind? Kind, string? ContentType)> ContentAsync(
        Stream content, IAttachmentScanner scanner, CancellationToken cancellationToken)
    {
        var inspected = await AttachmentFileInspector.InspectAsync(content, cancellationToken);
        if (inspected.Kind is not { } kind)
        {
            return (AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileType, AttachmentErrorCodes.FileType), null, null, null);
        }

        if (inspected.Corrupt)
        {
            return (AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileCorrupt, AttachmentErrorCodes.FileCorrupt), null, null, null);
        }

        var contentType = AttachmentFileTypes.ContentType(kind);
        if (!await scanner.IsCleanAsync(content, contentType, cancellationToken))
        {
            return (AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileRejected, AttachmentErrorCodes.FileRejected), null, null, null);
        }

        content.Position = 0;
        return (null, inspected, kind, contentType);
    }
}
