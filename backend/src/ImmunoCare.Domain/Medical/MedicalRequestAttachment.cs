using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// A supporting document on a medical request (Step 4). The file itself is in file storage under
/// <see cref="StorageKey"/>; this row holds only what describes it. Medical and identity documents are sensitive
/// personal information: the file name and storage key are masked in the change history and never logged.
/// </summary>
public sealed class MedicalRequestAttachment : AuditableEntity, IClientOwned
{
    public const int OriginalFileNameMaxLength = 130;
    public const int ContentTypeMaxLength = 50;
    public const int Sha256Length = 64;
    public const int StorageKeyMaxLength = 200;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public MedicalRequest MedicalRequest { get; set; } = null!;

    public int DocumentTypeId { get; set; }

    public DocumentType DocumentType { get; set; } = null!;

    /// <summary>The uploaded name, cleaned: no path, no control or reserved characters, the detected type's extension.</summary>
    public required string OriginalFileName { get; set; }

    /// <summary>The type detected from the file's content: application/pdf, image/jpeg or image/png.</summary>
    public required string ContentType { get; set; }

    public long SizeBytes { get; set; }

    /// <summary>Lower-case hexadecimal SHA-256 of the content, to refuse the same file twice on a request.</summary>
    public required string Sha256 { get; set; }

    /// <summary>Where the file is stored; generated, never derived from the file name, never returned by the API.</summary>
    public required string StorageKey { get; set; }

    /// <summary>
    /// The workflow stage it was uploaded at (<see cref="DocumentStage"/>): Step 4's are <c>request-creation</c>; uploads
    /// after approval are <c>clinic-scheduling</c> (S6), after check-in <c>medical-examination</c> (M5).
    /// </summary>
    public string Stage { get; set; } = DocumentStage.RequestCreation;

    /// <summary>Counts towards the required documents and goes with the request (Step 5). Default true.</summary>
    public bool IncludeInRequest { get; set; } = true;

    public DateTimeOffset? DeletedAt { get; set; }

    public int? DeletedBy { get; set; }

    /// <summary>Concurrency token (PostgreSQL's xmin): changes on every update of this row only.</summary>
    public uint Version { get; set; }

    public bool IsDeleted => DeletedAt is not null;

    /// <summary>Marks the attachment deleted; it is never served again. Deleting twice keeps the first time.</summary>
    public void Delete(DateTimeOffset at, int? by)
    {
        if (IsDeleted)
        {
            return;
        }

        DeletedAt = at;
        DeletedBy = by;
    }
}

/// <summary>The workflow stages a document can belong to (S6). Stored: never rename one.</summary>
public static class DocumentStage
{
    public const int MaxLength = 40;

    public const string RequestCreation = "request-creation";
    public const string ClinicScheduling = "clinic-scheduling";

    /// <summary>Uploads after check-in, such as the clinic's reports (M5).</summary>
    public const string MedicalExamination = "medical-examination";

    /// <summary>Uploads once the results are recorded, such as an amended report or the certificate (R10).</summary>
    public const string ResultsClearance = "results-clearance";

    public static readonly IReadOnlyList<string> All = [RequestCreation, ClinicScheduling, MedicalExamination, ResultsClearance];
}
