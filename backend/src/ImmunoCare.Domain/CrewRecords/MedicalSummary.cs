using System.Security.Cryptography;
using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.CrewRecords;

// Medical summaries (crew-medical-records.md, E4, E5 and E8).

public enum SummaryType
{
    Full,
    DeploymentReadiness,
    Certificates,
    MedicalHistory,
}

public enum SummarySection
{
    PersonalInfo,

    /// <summary>Clinical.</summary>
    MedicalHistory,

    Certificates,

    /// <summary>PEME / Exams. Clinical.</summary>
    Examinations,

    FitToWork,
    Immunizations,

    /// <summary>Clinical: document types and dates, never file names.</summary>
    Attachments,

    ComplianceNotes,
    Insights,
}

/// <summary>What a template asks for after generating. A summary itself is the same for all three.</summary>
public enum SummaryFormat
{
    Pdf,
    Print,
    Share,
}

/// <summary>Who may read a stored file of a summary: anyone who can view the record, or clinical readers only.</summary>
public enum SummaryLevel
{
    Status,
    Clinical,
}

/// <summary>
/// A generated medical summary (table <c>MedicalSummaries</c>): the crew member's record as it was at that moment. The row
/// is never changed. What a status-level reader sees and what a clinical one sees are two separate snapshots, so showing
/// the first never touches the second.
/// </summary>
public sealed class MedicalSummary : AuditableEntity, IClientOwned
{
    public const int NotesMaxLength = 500;

    public int ClientId { get; set; }

    public int CrewMemberId { get; init; }

    public required string Number { get; init; }

    /// <summary>Printed on the document, to check it with its number.</summary>
    public required string VerificationCode { get; init; }

    public SummaryType Type { get; init; }

    public DateOnly PeriodFrom { get; init; }

    public DateOnly PeriodTo { get; init; }

    public List<SummarySection> Sections { get; init; } = [];

    /// <summary>With a clinical snapshot these can be clinical, so status-level readers don't get them.</summary>
    public string? Notes { get; init; }

    /// <summary>The status-level content, as JSON.</summary>
    public required string StatusSnapshot { get; init; }

    /// <summary>The content for clinical readers, as JSON; null when it was generated without clinical access.</summary>
    public string? ClinicalSnapshot { get; init; }

    /// <summary>
    /// The active record entries it was made from. An active entry never changes, a newer one takes its place, so an id is a
    /// version.
    /// </summary>
    public List<int> EntryIds { get; init; } = [];

    /// <summary>The same for the certificates in use.</summary>
    public List<int> CertificateIds { get; init; } = [];

    public int GeneratedBy { get; init; }

    public DateTimeOffset GeneratedAt { get; init; }

    /// <summary>The <c>Idempotency-Key</c> of the command.</summary>
    public Guid IdempotencyKey { get; init; }
}

/// <summary>
/// A summary was shown to a user (table <c>MedicalSummaryShares</c>). It gives no access: the reader's own permissions
/// decide every time. It does let them save the file.
/// </summary>
public sealed class MedicalSummaryShare : AuditableEntity, IClientOwned
{
    /// <summary>The most users one command may share with.</summary>
    public const int MaxPerCommand = 20;

    public int ClientId { get; set; }

    public int MedicalSummaryId { get; set; }

    public int UserId { get; set; }

    public int SharedBy { get; set; }

    public DateTimeOffset SharedAt { get; set; }
}

/// <summary>A user's own way of filling in the form (table <c>SummaryTemplates</c>, E8).</summary>
public sealed class SummaryTemplate : AuditableEntity, IClientOwned
{
    public const int NameMaxLength = 60;
    public const int MaxPerUser = 20;

    public int ClientId { get; set; }

    public int UserId { get; set; }

    public string Name { get; set; } = "";

    public SummaryType Type { get; set; }

    public List<SummarySection> Sections { get; set; } = [];

    public SummaryFormat Format { get; set; }
}

/// <summary>
/// A PDF made by the system (table <c>CrewGeneratedDocuments</c>, E5): made once and served as stored. Of a medical summary,
/// which can have one for each level, or of a deployment clearance, which has one.
/// </summary>
public sealed class CrewGeneratedDocument : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int? MedicalSummaryId { get; set; }

    /// <summary>Instead of a summary.</summary>
    public int? DeploymentClearanceId { get; set; }

    public SummaryLevel Level { get; set; }

    public string StorageKey { get; set; } = "";

    public string Sha256 { get; set; } = "";

    public long SizeBytes { get; set; }
}

/// <summary>The code on a generated document: 16 random characters, 80 bits. Without I, L, O and U, which are easily misread.</summary>
public static class VerificationCode
{
    public const int Length = 16;

    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    public static string New() => RandomNumberGenerator.GetString(Alphabet, Length);

    public static bool IsValid(string? value) => value?.Length == Length && value.All(Alphabet.Contains);

    /// <summary>In groups of four, as printed.</summary>
    public static string Display(string code) => string.Join('-', code.Chunk(4).Select(group => new string(group)));
}
