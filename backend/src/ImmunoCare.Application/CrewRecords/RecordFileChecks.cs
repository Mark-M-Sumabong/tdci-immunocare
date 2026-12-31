using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>What the wizard and a record update check about an uploaded file before it is stored.</summary>
internal static class RecordFileChecks
{
    /// <summary>
    /// Step 4's checks of an uploaded file (type, size, content, scanning), the record's limit, and the same content twice.
    /// Null and null when it is the very file being replaced.
    /// </summary>
    public static async Task<(RecordDraftResult? Refused, CrewRecordAttachment? File)> CheckAsync(
        RecordDraftState state, Stream? content, string? fileName, int documentTypeId, RecordCoverage? coverage, CrewRecordAttachment? replaced,
        IAttachmentScanner scanner, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var (clientId, crewId) = (state.Draft.ClientId, state.Draft.CrewMemberId);
        RecordDraftResult Refuse(AttachmentResult error) => new(RecordDraftOutcome.Invalid, CrewMemberId: crewId, Code: error.Code, Errors: error.Errors);
        if (UploadChecks.Size(content) is { } sizeError)
        {
            return (Refuse(sizeError), null);
        }

        if (state.Files.Count - (replaced is null ? 0 : 1) >= CrewRecordAttachment.MaxPerRecord)
        {
            return (RecordDraftResult.Invalid(AttachmentFields.File, RecordDraftService.TooManyFiles, crewId, AttachmentErrorCodes.TooManyFiles), null);
        }

        var (fileError, inspected, kind, contentType) = await UploadChecks.ContentAsync(content!, scanner, cancellationToken);
        if (fileError is not null)
        {
            return (Refuse(fileError), null);
        }

        if (replaced?.Sha256 == inspected!.Sha256)
        {
            return (null, null);
        }

        if (state.Files.Exists(f => f.Sha256 == inspected.Sha256))
        {
            return (RecordDraftResult.Invalid(AttachmentFields.File, AttachmentMessages.FileDuplicate, crewId, AttachmentErrorCodes.FileDuplicate), null);
        }

        return (null, new CrewRecordAttachment
        {
            ClientId = clientId,
            CrewMemberId = crewId,
            EntryId = state.Draft.Id,
            Entry = state.Draft,
            DocumentTypeId = documentTypeId,
            Coverage = coverage,
            OriginalFileName = AttachmentFileName.Clean(fileName, kind!.Value),
            ContentType = contentType!,
            SizeBytes = inspected.Length,
            Sha256 = inspected.Sha256,
            StorageKey = StorageKeys.New(clientId, now),
        });
    }
}
