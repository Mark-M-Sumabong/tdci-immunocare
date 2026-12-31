using System.Text.Json.Serialization;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// Medical summaries (crew-medical-records.md, E4, E5, E8 and section 12): what is asked, what the browser gets, and what
// the service needs.

// ---- What is asked ----

/// <summary>POST {crewId}/summaries and …/summaries/preview, which needs none of them and ignores the notes.</summary>
/// <param name="Type"><c>full</c>, <c>deployment-readiness</c>, <c>certificates</c> or <c>medical-history</c>.</param>
/// <param name="Sections">Codes, e.g. <c>fit-to-work</c>.</param>
public sealed record SummaryInput(string? Type, DateOnly? From, DateOnly? To, IReadOnlyList<string?>? Sections, string? Notes = null);

public sealed record SummaryShareInput(IReadOnlyList<int>? UserIds);

/// <param name="Format"><c>pdf</c>, <c>print</c> or <c>share</c>.</param>
public sealed record SummaryTemplateInput(string? Name, string? Type, IReadOnlyList<string?>? Sections, string? Format);

public static class SummaryFields
{
    public const string Type = "type";
    public const string From = "from";
    public const string To = "to";
    public const string Sections = "sections";
    public const string Notes = "notes";
    public const string UserIds = "userIds";
    public const string Name = "name";
    public const string Format = "format";
    public const string IdempotencyKey = "idempotencyKey";
}

/// <summary>The <c>code</c> of a 409.</summary>
public static class SummaryConflicts
{
    public const string KeyReused = "idempotency-key-reused";
    public const string TooManyTemplates = "template-limit";

    /// <summary>The stored file is gone, or isn't the one that was made.</summary>
    public const string FileUnavailable = "file-unavailable";
}

// ---- What the browser gets ----

/// <param name="Sections">What the form starts with for this type, without what the viewer may not read.</param>
/// <param name="Required">These can't be taken out.</param>
/// <param name="Available">False when the viewer may not read a required section.</param>
public sealed record SummaryTypeOption(string Code, IReadOnlyList<string> Sections, IReadOnlyList<string> Required, bool Available);

/// <param name="Locked">Needs clinical access, which the viewer doesn't have.</param>
public sealed record SummarySectionOption(string Code, bool Locked);

/// <summary>The live preview: nothing of it is stored.</summary>
/// <param name="ValidCertificates">Certificates in use that haven't expired.</param>
/// <param name="LatestExam">Left out without clinical access.</param>
public sealed record SummaryPreviewView(
    CrewRecordRowView Crew,
    bool Clinical,
    int ValidCertificates,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? LatestExam,
    SummaryContent Content,
    IReadOnlyList<SummaryTypeOption> Types,
    IReadOnlyList<SummarySectionOption> Sections);

public sealed record SummaryGeneratedView(int Id, string Number);

/// <summary>A summary at the reader's own access level.</summary>
/// <param name="Clinical">The clinical content is shown.</param>
/// <param name="Notes">Left out when they were written with clinical access and the reader has none.</param>
/// <param name="CanDownload">The reader can generate summaries, or this one was shared with them.</param>
/// <param name="SharedWith">Only for users who can share, and for who generated it.</param>
public sealed record MedicalSummaryView(
    int Id,
    string Number,
    string VerificationCode,
    DateTimeOffset GeneratedAt,
    string? GeneratedByName,
    bool Clinical,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Notes,
    SummaryContent Content,
    bool CanDownload,
    bool CanShare,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SummaryShareView>? SharedWith);

public sealed record SummaryShareView(string Name, DateTimeOffset SharedAt, string? SharedByName);

/// <param name="Clinical">Whether they will see the clinical content.</param>
/// <param name="Shared">It was shared with them already.</param>
public sealed record SummaryRecipientView(int Id, string Name, bool Clinical, bool Shared);

public sealed record SummaryShareOptionsView(IReadOnlyList<SummaryRecipientView> Users);

/// <param name="Shared">How many of them didn't have it yet; only they get a notice.</param>
public sealed record SummarySharedView(int Shared);

/// <param name="Sections">Without those the user may no longer read.</param>
/// <param name="Available">False when the type needs a section the user may no longer read.</param>
public sealed record SummaryTemplateView(int Id, string Name, string Type, IReadOnlyList<string> Sections, string Format, bool Available);

public sealed record SummaryTemplatesView(IReadOnlyList<SummaryTemplateView> Items, int Max);

/// <param name="Clinical">Which of the two files it is.</param>
public sealed record SummaryFile(string FileName, byte[] Content, bool Clinical);

/// <param name="CrewMemberId">For the access log.</param>
/// <param name="Clinical">Whether the answer has clinical content, for the access log.</param>
public sealed record MedicalSummaryResult(
    RecordDraftOutcome Outcome,
    int? CrewMemberId = null,
    string? Code = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? MissingPermission = null,
    bool Clinical = false,
    SummaryPreviewView? Preview = null,
    SummaryGeneratedView? Generated = null,
    MedicalSummaryView? View = null,
    SummaryFile? File = null,
    SummaryShareOptionsView? ShareOptions = null,
    SummarySharedView? Shared = null,
    SummaryTemplatesView? Templates = null)
{
    public static readonly MedicalSummaryResult NotFound = new(RecordDraftOutcome.NotFound);
}

public interface IMedicalSummaries
{
    Task<MedicalSummaryResult> PreviewAsync(int crewId, SummaryInput input, CancellationToken cancellationToken);

    Task<MedicalSummaryResult> GenerateAsync(int crewId, SummaryInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<MedicalSummaryResult> GetAsync(int id, CancellationToken cancellationToken);

    /// <summary>The PDF of the reader's access level.</summary>
    Task<MedicalSummaryResult> FileAsync(int id, CancellationToken cancellationToken);

    Task<MedicalSummaryResult> ShareOptionsAsync(int id, CancellationToken cancellationToken);

    /// <summary>Sharing again with the same user changes nothing, so it needs no idempotency key.</summary>
    Task<MedicalSummaryResult> ShareAsync(int id, SummaryShareInput input, CancellationToken cancellationToken);

    Task<MedicalSummaryResult> TemplatesAsync(CancellationToken cancellationToken);

    /// <summary>Adds one. A name can be used once, so a repeat is refused.</summary>
    Task<MedicalSummaryResult> SaveTemplateAsync(SummaryTemplateInput input, CancellationToken cancellationToken);

    Task<MedicalSummaryResult> DeleteTemplateAsync(int id, CancellationToken cancellationToken);
}

// ---- What the service needs ----

/// <summary>What the PDF prints beside the content.</summary>
/// <param name="GeneratedAt">On the company's clock.</param>
public sealed record SummaryDocument(
    string CompanyName, string Number, string VerificationCode, DateTimeOffset GeneratedAt, string GeneratedByName, string? Notes, bool Clinical, SummaryContent Content);

/// <summary>Makes a summary's PDF (Infrastructure). It prints what it is given, so the content decides who may read it.</summary>
public interface ISummaryPdfWriter
{
    byte[] Write(SummaryDocument document);
}

/// <param name="ActiveEntryIds">Every record entry and certificate in use, for the summary's sources.</param>
public sealed record SummarySources(int? CurrentEntryId, IReadOnlyList<int> ActiveEntryIds, IReadOnlyList<int> CertificateIds);

/// <summary>The database work (Infrastructure), limited to the session's company by the query filter.</summary>
public interface IMedicalSummaryStore
{
    Task<SummarySources> SourcesAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>Null when there is none, or its crew member isn't active any more.</summary>
    Task<MedicalSummary?> FindAsync(int id, CancellationToken cancellationToken);

    Task<string?> UserNameAsync(int userId, CancellationToken cancellationToken);

    Task<bool> IsSharedWithAsync(int id, int userId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SummaryShareView>> SharesAsync(int id, CancellationToken cancellationToken);

    Task<CrewGeneratedDocument?> DocumentAsync(int id, SummaryLevel level, CancellationToken cancellationToken);

    /// <summary>Active users who can view crew records, except the one who asks.</summary>
    Task<IReadOnlyList<SummaryRecipientView>> RecipientsAsync(int id, int exceptUserId, CancellationToken cancellationToken);

    Task<IReadOnlyList<SummaryTemplate>> TemplatesAsync(int userId, CancellationToken cancellationToken);

    /// <summary>One transaction for a command.</summary>
    Task<IMedicalSummarySession> BeginAsync(CancellationToken cancellationToken);
}

/// <summary>One transaction. Disposing without committing rolls back.</summary>
public interface IMedicalSummarySession : IAsyncDisposable
{
    int ClientId { get; }

    /// <summary>Locks the crew member's records, so the snapshot is of one moment. False for an unknown, inactive or other company's.</summary>
    Task<bool> LockCrewAsync(int crewId, CancellationToken cancellationToken);

    Task<MedicalSummary?> ByKeyAsync(Guid key, CancellationToken cancellationToken);

    Task<string> CompanyNameAsync(CancellationToken cancellationToken);

    Task<string> NextNumberAsync(int year, CancellationToken cancellationToken);

    /// <summary>Adds and saves the summary with its files.</summary>
    Task AddAsync(MedicalSummary summary, IReadOnlyList<CrewGeneratedDocument> documents, CancellationToken cancellationToken);

    /// <summary>Shares it and tells each user in the app; users who have it already are left out.</summary>
    /// <returns>How many were new.</returns>
    Task<int> ShareAsync(int id, IReadOnlyList<int> userIds, int by, DateTimeOffset at, CancellationToken cancellationToken);

    /// <summary>The user's templates, locked against a second change at the same time.</summary>
    Task<IReadOnlyList<SummaryTemplate>> LockTemplatesAsync(int userId, CancellationToken cancellationToken);

    void Add(SummaryTemplate template);

    void Remove(SummaryTemplate template);

    Task CommitAsync(CancellationToken cancellationToken);
}
