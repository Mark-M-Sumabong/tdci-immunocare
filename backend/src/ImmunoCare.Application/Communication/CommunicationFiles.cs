using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Communication;

// A message's files (B1, B2): uploaded first, with Step 4's checks (type, size, content, scanning), at the stage
// `communication`, then named in the message's attachmentIds. Such a file is not a document: no document list, count or
// journal upload row shows it (Module 8). Its content is read through its message only, so the thread's visibility, the
// message's retraction and the document type's sensitivity all apply, and every read is logged.

/// <summary>POST .../{id}/message-files as received: the multipart form's fields as text, the file as a stream.</summary>
/// <param name="FileName">The name the browser sent; only shown after cleaning, never logged.</param>
public sealed record MessageFileUploadInput(Stream? Content, string? FileName, string? DocumentTypeId);

/// <summary>An uploaded message file, not yet on a message: never its storage key or a URL.</summary>
public sealed record MessageFileUploaded(int Id, string FileName, string DocumentType, string ContentType, long SizeBytes, DateTimeOffset UploadedAt);

public enum MessageFileOutcome
{
    Uploaded,

    /// <summary>Field errors, with a <c>code</c> (<see cref="AttachmentErrorCodes"/>).</summary>
    Invalid,

    NotFound,

    /// <summary>404 too, logged as <c>access.denied</c> with <see cref="MessageFileResult.MissingPermission"/>.</summary>
    Refused,
}

/// <param name="CrewMemberId">The request's crew member, for the access log (never with the file name).</param>
public sealed record MessageFileResult(
    MessageFileOutcome Outcome,
    MessageFileUploaded? File = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    string? MissingPermission = null,
    int? CrewMemberId = null);

public enum MessageFileStoreOutcome
{
    Done,
    NotFound,
    TooMany,
    Duplicate,
}

/// <summary>A file on a message, as its content read needs it.</summary>
public sealed record MessageFileData(
    int AttachmentId,
    int MessageId,
    int RequestId,
    ThreadSensitivity ThreadSensitivity,
    bool Retracted,
    string FileName,
    string ContentType,
    long SizeBytes,
    string StorageKey,
    DocumentSensitivity Sensitivity);

/// <summary>Message files' database work (Infrastructure), within the session's client.</summary>
public interface ICommunicationFileStore
{
    /// <summary>The client's active document types, in their order.</summary>
    Task<IReadOnlyList<DocumentTypeFacts>> DocumentTypesAsync(CancellationToken cancellationToken);

    /// <summary>A document type of the client, whatever its status; null when it doesn't exist in the client.</summary>
    Task<DocumentTypeFacts?> DocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken);

    /// <summary>
    /// Records the file at the <c>communication</c> stage, not included in the request. In one transaction it locks the
    /// request row and checks again that it isn't a draft, that it has fewer than <paramref name="maxFiles"/> message files,
    /// and that the same content isn't on the request already (the attachments' unique index covers every stage).
    /// </summary>
    Task<(MessageFileStoreOutcome Outcome, MessageFileUploaded? File)> AddAsync(int requestId, NewAttachment attachment, int maxFiles, CancellationToken cancellationToken);

    /// <summary>The file, if it is on that message and not deleted; null otherwise.</summary>
    Task<MessageFileData?> FileAsync(int messageId, int attachmentId, CancellationToken cancellationToken);
}

public interface ICommunicationFiles
{
    Task<MessageFileResult> UploadAsync(int requestId, MessageFileUploadInput input, CancellationToken cancellationToken);

    /// <summary>The document types a message file may have for this viewer: clinical ones only with clinical access.</summary>
    Task<CommunicationRead<IReadOnlyList<DocumentTypeView>>?> DocumentTypesAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>
    /// A message's file: null (404) when the message, its thread or the file isn't visible, or the message was retracted
    /// (B4); <see cref="DocumentReadOutcome.ClinicalRefused"/> for a clinical document type without the permission.
    /// </summary>
    Task<CommunicationRead<DocumentReadOutcome>?> ContentAsync(int messageId, int attachmentId, CancellationToken cancellationToken);
}

public sealed class CommunicationFileService(
    CommunicationAccess access,
    ICommunicationFileStore store,
    IFileStorage storage,
    IAttachmentScanner scanner,
    TimeProvider clock) : ICommunicationFiles
{
    /// <summary>
    /// Message files a request may hold, apart from its documents' own limit. Generous (5 a message), but bounded: an
    /// unattached file is never served, so a runaway client can't fill the storage without a trace.
    /// </summary>
    public const int MaxFilesPerRequest = 200;

    public async Task<MessageFileResult> UploadAsync(int requestId, MessageFileUploadInput input, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, Permissions.MedicalRequestsPostMessage, cancellationToken, answering: true);
        if (missing is not null)
        {
            return new MessageFileResult(MessageFileOutcome.Refused, MissingPermission: missing);
        }

        if (context is null)
        {
            return new MessageFileResult(MessageFileOutcome.NotFound);
        }

        var crewMemberId = context.Request.Crew.Id;
        if (UploadChecks.Size(input.Content) is { } sizeError)
        {
            return Invalid(sizeError, crewMemberId);
        }

        var documentTypeId = int.TryParse(input.DocumentTypeId, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var id) && id > 0
            ? id
            : (int?)null;
        var type = documentTypeId is { } typeId ? await store.DocumentTypeAsync(typeId, cancellationToken) : null;
        if (type is not { IsActive: true } || !ClinicalAccess.CanRead(type.Sensitivity, context.Viewer))
        {
            // Nobody uploads a file they couldn't read back.
            var message = string.IsNullOrEmpty(input.DocumentTypeId) ? AttachmentMessages.ChooseDocumentType : AttachmentMessages.DocumentTypeUnavailable;
            return Invalid(AttachmentResult.Invalid(AttachmentFields.DocumentTypeId, message, AttachmentErrorCodes.DocumentType), crewMemberId);
        }

        var content = input.Content!;
        var (fileError, inspected, kind, contentType) = await UploadChecks.ContentAsync(content, scanner, cancellationToken);
        if (fileError is not null)
        {
            return Invalid(fileError, crewMemberId);
        }

        var key = StorageKeys.New(context.ClientId, clock.GetUtcNow());
        var attachment = new NewAttachment(
            type.Id, AttachmentFileName.Clean(input.FileName, kind!.Value), contentType!, inspected!.Length, inspected.Sha256, key, IncludeInRequest: false);

        await storage.SaveAsync(key, content, cancellationToken);
        (MessageFileStoreOutcome Outcome, MessageFileUploaded? File) stored;
        try
        {
            stored = await store.AddAsync(requestId, attachment, MaxFilesPerRequest, cancellationToken);
        }
        catch
        {
            await storage.TryDeleteAsync(key, CancellationToken.None);
            throw;
        }

        if (stored.Outcome != MessageFileStoreOutcome.Done)
        {
            await storage.TryDeleteAsync(key, CancellationToken.None);
        }

        return stored.Outcome switch
        {
            MessageFileStoreOutcome.Done => new MessageFileResult(MessageFileOutcome.Uploaded, stored.File, CrewMemberId: crewMemberId),
            MessageFileStoreOutcome.TooMany => Invalid(
                AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.TooManyFiles, AttachmentErrorCodes.TooManyFiles), crewMemberId),
            MessageFileStoreOutcome.Duplicate => Invalid(
                AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileDuplicate, AttachmentErrorCodes.FileDuplicate), crewMemberId),
            _ => new MessageFileResult(MessageFileOutcome.NotFound),
        };
    }

    public async Task<CommunicationRead<IReadOnlyList<DocumentTypeView>>?> DocumentTypesAsync(int requestId, CancellationToken cancellationToken)
    {
        var (missing, context) = await access.OpenAsync(requestId, Permissions.MedicalRequestsPostMessage, cancellationToken, answering: true);
        if (missing is not null)
        {
            return new CommunicationRead<IReadOnlyList<DocumentTypeView>>(null, missing);
        }

        if (context is null)
        {
            return null;
        }

        IReadOnlyList<DocumentTypeView> types = (await store.DocumentTypesAsync(cancellationToken))
            .Where(t => ClinicalAccess.CanRead(t.Sensitivity, context.Viewer))
            .Select(t => t.View)
            .ToList();
        return new CommunicationRead<IReadOnlyList<DocumentTypeView>>(types, null);
    }

    public async Task<CommunicationRead<DocumentReadOutcome>?> ContentAsync(int messageId, int attachmentId, CancellationToken cancellationToken)
    {
        if (await store.FileAsync(messageId, attachmentId, cancellationToken) is not { } file)
        {
            return null;
        }

        var (missing, context) = await access.OpenAsync(file.RequestId, permission: null, cancellationToken);
        if (missing is not null)
        {
            return new CommunicationRead<DocumentReadOutcome>(null, missing);
        }

        // B3 and B4: a Clinical thread is absent without clinical access, and a retracted message has no files.
        if (context is null || !CommunicationRules.CanSee(file.ThreadSensitivity, context.CanViewClinical) || file.Retracted)
        {
            return null;
        }

        var crewMemberId = context.Request.Crew.Id;
        if (!ClinicalAccess.CanRead(file.Sensitivity, context.Viewer))
        {
            return new CommunicationRead<DocumentReadOutcome>(new DocumentReadOutcome(null, ClinicalRefused: true, file.RequestId, file.AttachmentId, crewMemberId), null);
        }

        var key = file.StorageKey;
        var content = new AttachmentContent(
            file.RequestId, file.AttachmentId, crewMemberId, file.FileName, file.ContentType, file.SizeBytes, token => storage.OpenReadAsync(key, token));
        return new CommunicationRead<DocumentReadOutcome>(new DocumentReadOutcome(content, ClinicalRefused: false, file.RequestId, file.AttachmentId, crewMemberId), null);
    }

    private static MessageFileResult Invalid(AttachmentResult error, int crewMemberId) =>
        new(MessageFileOutcome.Invalid, Errors: error.Errors, Code: error.Code, CrewMemberId: crewMemberId);
}
