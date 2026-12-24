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

    public const int ReviewTextMaxLength = 500;

    /// <summary>
    /// The review of a request-creation document (D2): Pending Review from submission (or upload as a replacement or
    /// missing requirement) until verified or rejected. Null for documents that aren't reviewed (later stages, drafts).
    /// </summary>
    public DocumentVerificationStatus? VerificationStatus { get; set; }

    public int? ReviewedBy { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    /// <summary>The reviewer's optional note when verifying, or the text with a rejection. Never logged.</summary>
    public string? ReviewNote { get; set; }

    public string? RejectionReasonCode { get; set; }

    /// <summary>The document this one replaces (D5); that one is Superseded from then on.</summary>
    public int? ReplacesAttachmentId { get; set; }

    /// <summary>Set by the backfill: reviewed before document review existed (no reviewer).</summary>
    public bool VerificationBackfilled { get; set; }

    /// <summary>Starts the review of a submitted or newly added request-creation document. Once only.</summary>
    public void StartReview()
    {
        VerificationStatus ??= DocumentVerificationStatus.PendingReview;
    }

    /// <summary>Pending Review → Verified (D2). The caller has checked who may (D3).</summary>
    public void Verify(int by, DateTimeOffset at, string? note)
    {
        RequirePendingReview();
        if (note?.Length > ReviewTextMaxLength)
        {
            throw new ArgumentException("A note has at most 500 characters.", nameof(note));
        }

        VerificationStatus = DocumentVerificationStatus.Verified;
        ReviewedBy = by;
        ReviewedAt = at;
        ReviewNote = note;
        RejectionReasonCode = null;
    }

    /// <summary>Pending Review → Rejected, with the reason's code and, for <c>other</c>, its text (D5).</summary>
    public void Reject(int by, DateTimeOffset at, string reasonCode, string? text)
    {
        RequirePendingReview();
        if (string.IsNullOrWhiteSpace(reasonCode) || text?.Length > ReviewTextMaxLength)
        {
            throw new ArgumentException("A rejection needs a reason code; its text has at most 500 characters.");
        }

        VerificationStatus = DocumentVerificationStatus.Rejected;
        ReviewedBy = by;
        ReviewedAt = at;
        ReviewNote = text;
        RejectionReasonCode = reasonCode;
    }

    private void RequirePendingReview()
    {
        if (VerificationStatus != DocumentVerificationStatus.PendingReview || IsDeleted)
        {
            throw new InvalidOperationException("Only a document pending review can be verified or rejected.");
        }
    }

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

    /// <summary>
    /// Files attached to a Notes &amp; Communication message (medical-request-audit-communication.md, B1). Not a document
    /// stage: such files belong to their message, so they are not in <see cref="All"/> and no document list shows them.
    /// </summary>
    public const string Communication = "communication";

    /// <summary>
    /// Files attached to a change request (medical-request-actions.md, decision 3). Like <see cref="Communication"/>, they
    /// belong to it and no document list shows them.
    /// </summary>
    public const string ChangeRequest = "change-request";

    /// <summary>Every value the <c>Stage</c> column may hold.</summary>
    public static readonly IReadOnlyList<string> Stored = [.. All, Communication, ChangeRequest];
}
