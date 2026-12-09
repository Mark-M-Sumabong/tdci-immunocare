using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// Stage uploads (medical-request-detail.md, S6, M5): POST /api/medical-requests/{id}/documents on an approved request, a
// confirmed schedule or a checked-in examination. Always included; they can't be changed or deleted yet (TODO(stage-document-replace)). Files are
// read through the existing audited content endpoint.

/// <summary>POST .../{id}/documents as received: the multipart form's fields as text, the file as a stream.</summary>
/// <param name="Content">The file, readable and seekable; null when the form had none.</param>
/// <param name="FileName">The name the browser sent; only shown after cleaning, never logged.</param>
public sealed record StageDocumentUploadInput(Stream? Content, string? FileName, string? DocumentTypeId);

/// <summary>An uploaded stage document as the API returns it: never its storage key or a URL.</summary>
public sealed record StageDocumentUploaded(
    int Id,
    string FileName,
    string DocumentType,
    string ContentType,
    long SizeBytes,
    string Stage,
    DateTimeOffset UploadedAt);

/// <summary>The <c>code</c> of a refused stage upload that isn't a file problem (<see cref="AttachmentErrorCodes"/>).</summary>
public static class StageDocumentCodes
{
    /// <summary>The request isn't at a stage that takes documents: 409, with its current status.</summary>
    public const string DocumentsClosed = "documents-closed";
}

public enum StageUploadOutcome
{
    Uploaded,

    /// <summary>Field errors, with a <c>code</c> (<see cref="AttachmentErrorCodes"/>).</summary>
    Invalid,

    NotFound,

    /// <summary>The viewer can't upload (the API's filter normally answers first).</summary>
    Forbidden,

    /// <summary>Not approved, not a confirmed schedule and not checked in.</summary>
    DocumentsClosed,
}

/// <param name="Status">For <see cref="StageUploadOutcome.DocumentsClosed"/>: the request's current status.</param>
/// <param name="CrewMemberId">The request's crew member, for the access log (never with the file name).</param>
public sealed record StageUploadResult(
    StageUploadOutcome Outcome,
    StageDocumentUploaded? Document = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? Code = null,
    MedicalRequestStage? Status = null,
    int? CrewMemberId = null);

/// <summary>A submitted request as a stage upload needs it.</summary>
/// <param name="AttachmentCount">Its attachments that aren't deleted, every stage.</param>
/// <param name="CheckedIn">An InProgress request whose check-in was recorded (M11).</param>
/// <param name="HasResults">A ForReview request whose results were recorded (R11).</param>
public sealed record StageRequestFacts(
    int Id, int ClientId, int CrewMemberId, MedicalRequestStage Stage, bool ScheduleConfirmed, int AttachmentCount, bool CheckedIn = false, bool HasResults = false);

/// <summary>What the store reports for a stage upload.</summary>
public enum StageStoreOutcome
{
    Done,
    NotFound,

    /// <summary>The request moved to a stage that takes no documents meanwhile.</summary>
    DocumentsClosed,

    TooMany,
    Duplicate,
}

public sealed record StageStoreResult(StageStoreOutcome Outcome, StageDocumentUploaded? Document = null, MedicalRequestStage? Status = null);

/// <summary>Stage uploads' database work (Infrastructure), within the session's client and decision 8's visibility.</summary>
public interface IStageDocumentStore
{
    /// <summary>The submitted request, if the viewer may open it; null otherwise (and for drafts).</summary>
    Task<StageRequestFacts?> GetRequestAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken);

    /// <summary>A document type of the client, whatever its status; null when it doesn't exist in the client.</summary>
    Task<DocumentTypeFacts?> GetDocumentTypeAsync(int documentTypeId, CancellationToken cancellationToken);

    /// <summary>The client's active document types, in their order.</summary>
    Task<IReadOnlyList<DocumentTypeFacts>> ListDocumentTypesAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Records the attachment, always included, with <paramref name="stage"/>. In one transaction it locks the request
    /// row (without changing its version) and checks again that it takes documents, that it has fewer than
    /// <paramref name="maxFiles"/> attachments, and that the same content isn't attached already.
    /// </summary>
    Task<StageStoreResult> AddAsync(int requestId, NewAttachment attachment, string stage, int maxFiles, CancellationToken cancellationToken);
}

/// <summary>POST .../{id}/documents. Implemented by <see cref="StageDocumentService"/>.</summary>
public interface IStageDocuments
{
    Task<StageUploadResult> UploadAsync(int requestId, StageDocumentUploadInput input, CancellationToken cancellationToken);

    /// <summary>
    /// The document types the upload dialog offers; null when the viewer can't open the request or can't upload
    /// (404). Offered whatever the request's status, so the dialog can say why uploading is closed.
    /// </summary>
    Task<IReadOnlyList<DocumentTypeView>?> DocumentTypesAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>
/// Checks a stage upload with Step 4's rules (section 13.3), stores the file, then records it. A file stored for an
/// upload that ends up not recorded is deleted again, so no file is left without a row.
/// </summary>
public sealed class StageDocumentService(
    IStageDocumentStore store,
    IFileStorage storage,
    IAttachmentScanner scanner,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IStageDocuments
{
    /// <summary>
    /// The stage a request at this status uploads to; null when it takes no documents. Older Scheduled and InProgress
    /// requests (no confirmation or check-in record) take none (S10, M11).
    /// </summary>
    public static string? StageOf(MedicalRequestStage stage, bool scheduleConfirmed, bool checkedIn = false, bool hasResults = false) => stage switch
    {
        MedicalRequestStage.Approved => DocumentStage.ClinicScheduling,
        MedicalRequestStage.Scheduled when scheduleConfirmed => DocumentStage.ClinicScheduling,
        MedicalRequestStage.InProgress when checkedIn => DocumentStage.MedicalExamination,
        MedicalRequestStage.ForReview when hasResults => DocumentStage.ResultsClearance,
        _ => null,
    };

    public async Task<StageUploadResult> UploadAsync(int requestId, StageDocumentUploadInput input, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return new StageUploadResult(StageUploadOutcome.NotFound);
        }

        if (!permissions.Has(Permissions.MedicalRequestsUploadDocuments))
        {
            return new StageUploadResult(StageUploadOutcome.Forbidden);
        }

        var request = await store.GetRequestAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (request is null)
        {
            return new StageUploadResult(StageUploadOutcome.NotFound);
        }

        if (StageOf(request.Stage, request.ScheduleConfirmed, request.CheckedIn, request.HasResults) is not { } stage)
        {
            return Closed(request.Stage, request.CrewMemberId);
        }

        if (UploadChecks.Size(input.Content) is { } sizeError)
        {
            return Invalid(sizeError, request.CrewMemberId);
        }

        if (request.AttachmentCount >= AttachmentRules.MaxFilesPerRequest)
        {
            return Invalid(
                AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.TooManyFiles, AttachmentErrorCodes.TooManyFiles),
                request.CrewMemberId);
        }

        var documentTypeId = int.TryParse(input.DocumentTypeId, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && id > 0 ? id : (int?)null;
        var type = documentTypeId is { } typeId ? await store.GetDocumentTypeAsync(typeId, cancellationToken) : null;
        if (type is not { IsActive: true } || !type.OfferedAt(stage))
        {
            var message = string.IsNullOrEmpty(input.DocumentTypeId) ? AttachmentMessages.ChooseDocumentType : AttachmentMessages.DocumentTypeUnavailable;
            return Invalid(
                AttachmentResult.Invalid(AttachmentFields.DocumentTypeId, message, AttachmentErrorCodes.DocumentType), request.CrewMemberId);
        }

        var content = input.Content!;
        var (fileError, inspected, kind, contentType) = await UploadChecks.ContentAsync(content, scanner, cancellationToken);
        if (fileError is not null)
        {
            return Invalid(fileError, request.CrewMemberId);
        }

        var key = StorageKeys.New(request.ClientId, clock.GetUtcNow());
        var attachment = new NewAttachment(
            type.Id, AttachmentFileName.Clean(input.FileName, kind!.Value), contentType!, inspected!.Length, inspected.Sha256, key, IncludeInRequest: true);

        await storage.SaveAsync(key, content, cancellationToken);
        StageStoreResult stored;
        try
        {
            stored = await store.AddAsync(request.Id, attachment, stage, AttachmentRules.MaxFilesPerRequest, cancellationToken);
        }
        catch
        {
            await storage.TryDeleteAsync(key, CancellationToken.None);
            throw;
        }

        if (stored.Outcome != StageStoreOutcome.Done)
        {
            await storage.TryDeleteAsync(key, CancellationToken.None);
        }

        return stored.Outcome switch
        {
            StageStoreOutcome.Done => new StageUploadResult(StageUploadOutcome.Uploaded, stored.Document, CrewMemberId: request.CrewMemberId),
            StageStoreOutcome.TooMany => Invalid(
                AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.TooManyFiles, AttachmentErrorCodes.TooManyFiles), request.CrewMemberId),
            StageStoreOutcome.Duplicate => Invalid(
                AttachmentResult.Invalid(AttachmentFields.File, AttachmentMessages.FileDuplicate, AttachmentErrorCodes.FileDuplicate), request.CrewMemberId),
            StageStoreOutcome.DocumentsClosed => Closed(stored.Status ?? request.Stage, request.CrewMemberId),
            _ => new StageUploadResult(StageUploadOutcome.NotFound),
        };
    }

    public async Task<IReadOnlyList<DocumentTypeView>?> DocumentTypesAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || !permissions.Has(Permissions.MedicalRequestsUploadDocuments))
        {
            return null;
        }

        var request = await store.GetRequestAsync(requestId, userId, permissions.Has(Permissions.MedicalRequestsApprove), cancellationToken);
        if (request is null)
        {
            return null;
        }

        // Clinical types only where they can be uploaded (M5); a closed request lists the standard ones.
        var stage = StageOf(request.Stage, request.ScheduleConfirmed, request.CheckedIn, request.HasResults);
        return (await store.ListDocumentTypesAsync(cancellationToken)).Where(t => t.OfferedAt(stage)).Select(t => t.View).ToList();
    }

    private static StageUploadResult Invalid(AttachmentResult error, int crewMemberId) =>
        new(StageUploadOutcome.Invalid, Errors: error.Errors, Code: error.Code, CrewMemberId: crewMemberId);

    /// <summary>A closed request (F2) answers <c>request-closed</c>; an open one at a status that takes no documents, <c>documents-closed</c>.</summary>
    private static StageUploadResult Closed(MedicalRequestStage status, int crewMemberId) =>
        new(StageUploadOutcome.DocumentsClosed,
            Code: ClosedRequests.IsClosed(status) ? ClosedRequests.Code : StageDocumentCodes.DocumentsClosed,
            Status: status, CrewMemberId: crewMemberId);
}
