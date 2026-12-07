namespace ImmunoCare.Application.MedicalRequests;

/// <summary>Step 4's upload limits (section 13.3).</summary>
public static class AttachmentRules
{
    /// <summary>10 MB per file.</summary>
    public const long MaxFileBytes = 10L * 1024 * 1024;

    /// <summary>Attachments per request that aren't deleted.</summary>
    public const int MaxFilesPerRequest = 10;

    /// <summary>The upload endpoint's request size limit: one file plus room for the form's other fields.</summary>
    public const long UploadRequestLimitBytes = MaxFileBytes + (64 * 1024);
}

/// <summary>Field keys of Step 4's validation errors: the names of the multipart fields and JSON properties.</summary>
public static class AttachmentFields
{
    public const string File = "file";
    public const string DocumentTypeId = "documentTypeId";
    public const string IncludeInRequest = "includeInRequest";
    public const string Version = "version";
    public const string Mode = "mode";
    public const string Remarks = "remarks";

    /// <summary>The readiness rules that failed on Next (PUT .../review in advance mode).</summary>
    public const string Readiness = "readiness";
}

/// <summary>
/// The <c>code</c> of a 400 from an attachment upload or change (section 13.10), so the browser can show the right
/// message on the file's row.
/// </summary>
public static class AttachmentErrorCodes
{
    public const string FileRequired = "file-required";
    public const string FileType = "file-type";
    public const string FileTooLarge = "file-too-large";
    public const string FileEmpty = "file-empty";
    public const string FileCorrupt = "file-corrupt";
    public const string FileDuplicate = "file-duplicate";
    public const string FileRejected = "file-rejected";
    public const string TooManyFiles = "too-many-files";
    public const string DocumentType = "document-type";

    /// <summary>Any other field error (e.g. includeInRequest or version).</summary>
    public const string Invalid = "invalid";
}

/// <summary>The messages of Step 4's validation errors (English; the browser shows its own text by code).</summary>
public static class AttachmentMessages
{
    public const string FileRequired = "Choose a file to upload.";
    public const string FileType = "Only PDF, JPG and PNG files can be attached.";
    public const string FileTooLarge = "The file is larger than 10 MB.";
    public const string FileEmpty = "The file is empty.";
    public const string FileCorrupt = "The file is damaged or password-protected.";
    public const string FileDuplicate = "This file is already attached.";
    public const string FileRejected = "The file was refused by the security check.";
    public const string TooManyFiles = "A request can have at most 10 attachments.";
    public const string ChooseDocumentType = "Choose a document type.";
    public const string DocumentTypeUnavailable = "This document type is not available.";
    public const string TrueOrFalse = "Must be true or false.";
}
