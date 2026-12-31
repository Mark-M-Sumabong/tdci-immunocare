using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// What a medical summary says (crew-medical-records.md, E4). It is stored as JSON and never changes afterwards, so a name
// or meaning here must not change either: add fields, and raise the version when an old summary would read differently.

/// <summary>The browser's codes: lower-case with hyphens.</summary>
public static class SummaryCodes
{
    public static readonly IReadOnlyDictionary<string, SummaryType> Types = new Dictionary<string, SummaryType>(StringComparer.OrdinalIgnoreCase)
    {
        ["full"] = SummaryType.Full,
        ["deployment-readiness"] = SummaryType.DeploymentReadiness,
        ["certificates"] = SummaryType.Certificates,
        ["medical-history"] = SummaryType.MedicalHistory,
    };

    public static readonly IReadOnlyDictionary<string, SummarySection> Sections = new Dictionary<string, SummarySection>(StringComparer.OrdinalIgnoreCase)
    {
        ["personal-info"] = SummarySection.PersonalInfo,
        ["medical-history"] = SummarySection.MedicalHistory,
        ["certificates"] = SummarySection.Certificates,
        ["examinations"] = SummarySection.Examinations,
        ["fit-to-work"] = SummarySection.FitToWork,
        ["immunizations"] = SummarySection.Immunizations,
        ["attachments"] = SummarySection.Attachments,
        ["compliance-notes"] = SummarySection.ComplianceNotes,
        ["insights"] = SummarySection.Insights,
    };

    public static readonly IReadOnlyDictionary<string, SummaryFormat> Formats = new Dictionary<string, SummaryFormat>(StringComparer.OrdinalIgnoreCase)
    {
        ["pdf"] = SummaryFormat.Pdf,
        ["print"] = SummaryFormat.Print,
        ["share"] = SummaryFormat.Share,
    };

    public static string Of(SummaryType type) => Types.First(t => t.Value == type).Key;

    public static string Of(SummarySection section) => Sections.First(s => s.Value == section).Key;

    public static string Of(SummaryFormat format) => Formats.First(f => f.Value == format).Key;

    public static IReadOnlyList<string> Of(IEnumerable<SummarySection> sections) => [.. sections.Order().Select(Of)];
}

/// <summary>
/// One level of a summary. A part that wasn't asked for, or that this level may not read, is absent; the clinical parts are
/// never in the status-level content.
/// </summary>
/// <param name="AsOf">The company's date it was made on: every status and number of days is as of then.</param>
/// <param name="Sections">What it shows.</param>
/// <param name="Restricted">Asked for, but only for clinical readers.</param>
/// <param name="Medical">With PEME / Exams.</param>
public sealed record SummaryContent(
    int Version,
    DateOnly AsOf,
    string Type,
    DateOnly From,
    DateOnly To,
    IReadOnlyList<string> Sections,
    IReadOnlyList<string> Restricted,
    SummaryCrew Crew,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SummaryPersonal? Personal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SummaryFitness? Fitness = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SummaryCertificate>? Certificates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SummaryCertificate>? Immunizations = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SummaryCompliance? Compliance = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SummaryNextDue? NextDue = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SummaryInsight>? Insights = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SummaryStep>? Timeline = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SummaryMedical? Medical = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SummaryExam>? Examinations = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SummaryHistoryEntry>? History = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SummaryAttachment>? Attachments = null)
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static SummaryContent FromJson(string json) =>
        JsonSerializer.Deserialize<SummaryContent>(json, Json) ?? throw new InvalidOperationException("The summary has no content.");
}

/// <summary>Whose summary it is: always there, whatever the sections.</summary>
public sealed record SummaryCrew(int CrewId, string EmployeeNumber, string Name);

/// <param name="Assignment"><c>onboard</c>, <c>joining</c> or <c>none</c>.</param>
public sealed record SummaryPersonal(string Rank, string? Vessel, string Assignment);

/// <param name="Reason">A <see cref="ReadinessReasons"/> code.</param>
/// <param name="ValidUntil">The Fit-to-Work Clearance's last valid day.</param>
public sealed record SummaryFitness(string MedicalStatus, string Readiness, string Reason, DateOnly? ValidUntil);

/// <summary>As in the record's Certificates tab. The last three are clinical.</summary>
public sealed record SummaryCertificate(
    string TypeCode,
    string TypeName,
    string Status,
    DateOnly? IssuedOn,
    DateOnly? ExpiresOn,
    bool Required,
    bool Critical,
    bool ToBeConfirmed,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Issuer = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Number = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool HasProblem = false);

/// <param name="Required">How many certificates the crew member needs, and how many of them are valid or expiring.</param>
/// <param name="Restrictions">Clinical.</param>
public sealed record SummaryCompliance(
    string Compliance,
    int Required,
    int Met,
    DateOnly? NextExpiry,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Restrictions = null);

/// <summary>A date with the days left on the summary's date; negative once it has passed.</summary>
public sealed record SummaryDue(DateOnly Date, int Days);

/// <param name="MedicalRenewal">The earlier of the Medical Certificate and the Fit-to-Work Clearance.</param>
public sealed record SummaryNextDue(SummaryDue? MedicalRenewal, SummaryDue? Vaccine, IReadOnlyList<SummaryAction> Actions);

/// <param name="Code"><c>renew</c>, <c>obtain</c> or <c>confirm</c> a certificate; <c>create-record</c>, <c>await-result</c> or <c>review-fitness</c>.</param>
public sealed record SummaryAction(string Code, string? Certificate = null, DateOnly? Due = null);

/// <param name="Level"><c>ok</c>, <c>info</c> or <c>attention</c>.</param>
public sealed record SummaryInsight(string Code, string Level, IReadOnlyDictionary<string, string> Values);

/// <param name="State"><c>done</c> or <c>open</c>.</param>
/// <param name="On">The examination's own dates are clinical.</param>
public sealed record SummaryStep(string Code, string State, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? On = null);

/// <summary>What the examination that decides the medical status says. Clinical in full.</summary>
/// <param name="Peme">The latest PEME in the period; null without one.</param>
/// <param name="Assessments">Null when the examination was entered by hand, so none were recorded.</param>
/// <param name="Recommendation">Follows from the examination's outcome: the records keep no separate recommendation.</param>
public sealed record SummaryMedical(
    SummaryOutcome? Peme,
    SummaryOutcome? Deciding,
    IReadOnlyList<SummaryAssessment>? Assessments,
    string? Restrictions,
    string Recommendation);

public sealed record SummaryOutcome(
    string RecordNumber, DateOnly ExamDate, [property: JsonConverter(typeof(JsonStringEnumConverter<FitnessOutcome>))] FitnessOutcome Outcome);

public sealed record SummaryAssessment(
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ProcedureKind>))] ProcedureKind Kind,
    string? ResultName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ResultStatus>))] ResultStatus? Result);

public sealed record SummaryExam(
    string RecordNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordPurpose>))] RecordPurpose Purpose,
    string? PurposeOtherText,
    DateOnly ExamDate,
    string? Provider,
    [property: JsonConverter(typeof(JsonStringEnumConverter<FitnessOutcome>))] FitnessOutcome Outcome,
    IReadOnlyList<SummaryAssessment> Assessments);

/// <summary>Without the internal notes and the physician's licence number: the reader doesn't need them.</summary>
public sealed record SummaryHistoryEntry(
    string RecordNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordEntryKind>))] RecordEntryKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordPurpose>))] RecordPurpose? Purpose,
    string? PurposeOtherText,
    DateOnly On,
    string? Provider,
    string? PhysicianName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<FitnessOutcome>))] FitnessOutcome? Outcome,
    string? Restrictions);

/// <summary>Never the file's name.</summary>
public sealed record SummaryAttachment(string DocumentType, string RecordNumber, DateOnly AddedOn);
