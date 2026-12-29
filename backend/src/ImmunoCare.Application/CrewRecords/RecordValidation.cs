using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// The validation engine (crew-medical-records.md, decision 7): run on demand and again when the record is created. Pure.
// It compares records in ImmunoCare; it never says that a certificate is authentic or whose name is on it.

public enum CheckLevel
{
    Pass,
    Warn,
    Fail,
}

/// <summary>The rules' codes: the browser's text keys are <c>crewMedicalRecords.validation.{rule}.{message}</c>.</summary>
public static class RecordRules
{
    public const string FileFormat = "file-format";
    public const string Dates = "dates";
    public const string Validity = "validity";
    public const string Duplicate = "duplicate";
    public const string Conflict = "conflict";
    public const string SameExam = "same-exam";
    public const string CrewMatch = "crew-match";
    public const string Completeness = "completeness";

    public static readonly IReadOnlyList<string> All = [FileFormat, Dates, Validity, Duplicate, Conflict, SameExam, CrewMatch, Completeness];
}

/// <param name="Message">The finding within the rule, e.g. <c>expired</c>; <c>ok</c> when it passes.</param>
/// <param name="Params">Values for the text, e.g. the certificate type's code.</param>
public sealed record RecordCheck(
    string Rule,
    [property: JsonConverter(typeof(JsonStringEnumConverter<CheckLevel>))] CheckLevel Level,
    string Message,
    IReadOnlyDictionary<string, string> Params)
{
    public const string Ok = "ok";
}

/// <param name="Checks">Every rule at least once, in <see cref="RecordRules.All"/>'s order.</param>
/// <param name="Completeness">The share of the chosen coverage items that have something filed, a whole percent.</param>
public sealed record RecordValidationResult(IReadOnlyList<RecordCheck> Checks, int Completeness)
{
    public CheckLevel Level => Checks.Max(c => c.Level);

    public bool CanCreate => Level != CheckLevel.Fail;
}

/// <summary>A file on the draft: a certificate's or a supporting one.</summary>
public sealed record RecordFileFacts(string ContentType, long SizeBytes, string Sha256, string? DocumentTypeCode = null, RecordCoverage? Coverage = null);

/// <summary>What the crew data says now, and when the draft was started.</summary>
/// <param name="InCompany">False when the crew member isn't one of this company.</param>
public sealed record RecordCrewFacts(bool InCompany, bool IsActive, int? VesselAtStart, int? VesselNow);

/// <summary>Everything the rules look at.</summary>
/// <param name="Entry">The draft, with its author's values.</param>
/// <param name="Certificates">The draft's certificates.</param>
/// <param name="Files">Every file on the draft.</param>
/// <param name="CurrentCertificates">The crew member's certificates in use.</param>
/// <param name="CorrectedCertificateIds">Current certificates that a draft one replaces, or that are withdrawn with this record: not duplicates.</param>
/// <param name="Entries">The crew member's other entries.</param>
/// <param name="ClearanceRule">The client's clearance validity rule for the record's purpose.</param>
/// <param name="Requirements">The certificate types the crew member needs.</param>
public sealed record RecordValidationInput(
    DateOnly Today,
    MedicalRecordEntry Entry,
    IReadOnlyList<CrewCertificate> Certificates,
    IReadOnlyList<RecordFileFacts> Files,
    RecordCrewFacts Crew,
    IReadOnlyList<CrewCertificate> CurrentCertificates,
    IReadOnlySet<int> CorrectedCertificateIds,
    IReadOnlyList<MedicalRecordEntry> Entries,
    IReadOnlyList<CrewCertificateType> Types,
    ValidityRuleFacts ClearanceRule,
    IReadOnlyList<ResolvedRequirement> Requirements)
{
    /// <summary>Update Record: what the earlier versions of the record already have on file, so nothing needs uploading twice.</summary>
    public IReadOnlyList<RecordFileFacts> CarriedFiles { get; init; } = [];

    /// <summary>The same for the earlier versions' certificates that stay in use.</summary>
    public IReadOnlyList<CrewCertificate> CarriedCertificates { get; init; } = [];
}

public static class RecordValidator
{
    private static readonly HashSet<string> AcceptedTypes =
        [.. Enum.GetValues<AttachmentFileKind>().Select(AttachmentFileTypes.ContentType)];

    public static RecordValidationResult Validate(RecordValidationInput input)
    {
        var found = new List<RecordCheck>();
        void Add(string rule, CheckLevel level, string message, params (string Key, string Value)[] parameters) =>
            found.Add(new RecordCheck(rule, level, message, parameters.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)));

        CheckFiles(input, Add);
        CheckDates(input, Add);
        CheckDuplicates(input, Add);
        CheckConflicts(input, Add);
        CheckCrew(input, Add);
        var completeness = CheckCompleteness(input, Add);

        // A rule without a finding passed.
        var checks = RecordRules.All
            .SelectMany(rule => found.Where(c => c.Rule == rule).DefaultIfEmpty(
                new RecordCheck(rule, CheckLevel.Pass, RecordCheck.Ok, new Dictionary<string, string>())))
            .ToList();
        return new RecordValidationResult(checks, completeness);
    }

    private delegate void AddCheck(string rule, CheckLevel level, string message, params (string Key, string Value)[] parameters);

    /// <summary>Damaged and password-protected files are refused at upload; this checks again what was stored.</summary>
    private static void CheckFiles(RecordValidationInput input, AddCheck add)
    {
        if (input.Files.Any(f => !AcceptedTypes.Contains(f.ContentType)))
        {
            add(RecordRules.FileFormat, CheckLevel.Fail, "type");
        }

        if (input.Files.Any(f => f.SizeBytes > AttachmentRules.MaxFileBytes))
        {
            add(RecordRules.FileFormat, CheckLevel.Fail, "size");
        }

        if (input.Files.GroupBy(f => f.Sha256, StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            add(RecordRules.Duplicate, CheckLevel.Fail, "file");
        }
    }

    /// <summary>Whether <see cref="CheckDates"/> would refuse the certificate, so its badge doesn't call it valid.</summary>
    public static bool HasDateProblem(CrewCertificate certificate, CrewCertificateType type, ValidityRuleFacts clearanceRule, DateOnly today) =>
        certificate.IssuedOn > today
        || (certificate.ExpiresOn is { } expires
            ? expires < certificate.IssuedOn || (CertificateValidity.MaxUntil(type, certificate.IssuedOn, clearanceRule) is { } latest && expires > latest)
            : type.NeedsExpiry);

    private static void CheckDates(RecordValidationInput input, AddCheck add)
    {
        if (input.Entry.ExamDate > input.Today)
        {
            add(RecordRules.Dates, CheckLevel.Fail, "exam-in-future");
        }

        foreach (var certificate in input.Certificates)
        {
            var type = TypeOf(input, certificate);
            var name = ("type", type.Code);
            if (certificate.IssuedOn > input.Today)
            {
                add(RecordRules.Dates, CheckLevel.Fail, "issued-in-future", name);
            }

            if (certificate.ExpiresOn is not { } expires)
            {
                if (type.NeedsExpiry)
                {
                    add(RecordRules.Dates, CheckLevel.Fail, "expiry-missing", name);
                }

                continue;
            }

            if (expires < certificate.IssuedOn)
            {
                add(RecordRules.Dates, CheckLevel.Fail, "expiry-before-issue", name);
            }
            else if (expires < input.Today)
            {
                // Old certificates are a legitimate part of a history; compliance still shows them as Expired.
                add(RecordRules.Dates, CheckLevel.Warn, "expired", name);
            }

            if (CertificateValidity.MaxUntil(type, certificate.IssuedOn, input.ClearanceRule) is { } latest && expires > latest)
            {
                add(RecordRules.Validity, CheckLevel.Fail, "too-long", name, ("latest", Iso(latest)));
            }
        }
    }

    private static void CheckDuplicates(RecordValidationInput input, AddCheck add)
    {
        var others = input.CurrentCertificates.Where(c => !input.CorrectedCertificateIds.Contains(c.Id)).ToList();
        for (var i = 0; i < input.Certificates.Count; i++)
        {
            var certificate = input.Certificates[i];
            var overlapping = others.Concat(input.Certificates.Take(i))
                .Where(c => c.CertificateTypeId == certificate.CertificateTypeId && Overlaps(c, certificate))
                .ToList();
            var type = ("type", TypeOf(input, certificate).Code);
            if (Number(certificate) is { } number && overlapping.Any(c => Number(c) == number))
            {
                add(RecordRules.Duplicate, CheckLevel.Fail, "certificate", type);
            }
            else if (overlapping.Any(c => Number(c) is null || Number(certificate) is null))
            {
                add(RecordRules.Duplicate, CheckLevel.Warn, "certificate-unnumbered", type);
            }
        }
    }

    private static void CheckConflicts(RecordValidationInput input, AddCheck add)
    {
        var entry = input.Entry;
        if (entry.Kind != RecordEntryKind.MedicalRecord)
        {
            return;
        }

        if (entry.Outcome == FitnessOutcome.Unfit
            && input.Certificates.Any(c => TypeOf(input, c).Code == StandardCrewRecords.FitToWorkClearanceCode
                && (c.ExpiresOn is not { } until || until >= input.Today)))
        {
            add(RecordRules.Conflict, CheckLevel.Fail, "unfit-with-clearance");
        }

        var others = input.Entries.Where(e => e.IsActiveExam && e.DecidesStatus && e.Id != entry.SupersedesEntryId).ToList();
        if (entry.Outcome is { } outcome && others.Any(e => e.ExamDate > entry.ExamDate && e.Outcome != outcome))
        {
            add(RecordRules.Conflict, CheckLevel.Warn, "newer-outcome");
        }

        if (others.FirstOrDefault(e => RecordFiling.IsSameExam(e, entry)) is { } same)
        {
            add(RecordRules.SameExam, CheckLevel.Fail, "recorded", ("record", same.RecordNumber ?? ""));
        }
        else if (others.FirstOrDefault(e => RecordFiling.IsSameExamDate(e, entry)) is { } sameDay)
        {
            add(RecordRules.SameExam, CheckLevel.Warn, "same-day", ("record", sameDay.RecordNumber ?? ""));
        }
    }

    private static void CheckCrew(RecordValidationInput input, AddCheck add)
    {
        if (!input.Crew.InCompany)
        {
            add(RecordRules.CrewMatch, CheckLevel.Fail, "not-found");
        }
        else if (!input.Crew.IsActive)
        {
            add(RecordRules.CrewMatch, CheckLevel.Fail, "inactive");
        }
        else if (input.Crew.VesselAtStart != input.Crew.VesselNow)
        {
            add(RecordRules.CrewMatch, CheckLevel.Warn, "assignment-changed");
        }
    }

    private static int CheckCompleteness(RecordValidationInput input, AddCheck add)
    {
        var chosen = input.Entry.Coverage.Distinct().Order().ToList();
        var filed = Filed(input);
        foreach (var missing in chosen.Where(c => !filed.Contains(c)))
        {
            add(RecordRules.Completeness, CheckLevel.Fail, "coverage-missing", ("coverage", missing.ToString()));
        }

        // What the crew member would still miss once this record is created.
        var held = input.CurrentCertificates.Concat(input.Certificates)
            .Where(c => c.Outcome != CertificateOutcome.NotAcceptable)
            .Select(c => c.CertificateTypeId)
            .ToHashSet();
        foreach (var requirement in input.Requirements.Where(r => r.Applies && !held.Contains(r.CertificateTypeId)))
        {
            add(RecordRules.Completeness, CheckLevel.Warn, "required-missing",
                ("type", input.Types.First(t => t.Id == requirement.CertificateTypeId).Code));
        }

        return chosen.Count == 0 ? 100 : chosen.Count(filed.Contains) * 100 / chosen.Count;
    }

    /// <summary>The coverage items that have something filed: the exam's details, a certificate, a file, or "None to declare".</summary>
    private static HashSet<RecordCoverage> Filed(RecordValidationInput input)
    {
        var filed = input.Files.Concat(input.CarriedFiles).Select(f => f.Coverage ?? CoverageOf(f.DocumentTypeCode)).OfType<RecordCoverage>().ToHashSet();
        if (input.Entry is { ExamDate: not null, Outcome: not null })
        {
            filed.Add(RecordCoverage.MedicalHistoryExam);
        }

        if (input.Entry.NoIncidentsDeclared)
        {
            filed.Add(RecordCoverage.HospitalizationIncident);
        }

        foreach (var certificate in input.Certificates.Concat(input.CarriedCertificates))
        {
            filed.Add(RecordCoverage.Certificates);
            RecordCoverage? item = TypeOf(input, certificate).Code switch
            {
                StandardCrewRecords.FitToWorkClearanceCode => RecordCoverage.FitnessToWorkClearance,
                StandardCrewRecords.VaccinationCode => RecordCoverage.Vaccination,
                StandardCrewRecords.DrugAlcoholTestCode => RecordCoverage.LaboratoryTests,
                StandardCrewRecords.SpecialExamCode => RecordCoverage.SpecialExams,
                _ => null,
            };
            if (item is { } covered)
            {
                filed.Add(covered);
            }
        }

        return filed;
    }

    /// <summary>What a document type documents when the author didn't choose a coverage item.</summary>
    private static RecordCoverage? CoverageOf(string? documentTypeCode) => documentTypeCode switch
    {
        StandardDocumentTypes.MedicalExamReportCode or StandardDocumentTypes.PreviousMedicalRecordCode => RecordCoverage.MedicalHistoryExam,
        StandardDocumentTypes.LaboratoryResultsCode or StandardDocumentTypes.DrugTestResultCode => RecordCoverage.LaboratoryTests,
        StandardDocumentTypes.RadiologyReportCode or StandardDocumentTypes.EcgReportCode => RecordCoverage.Diagnostics,
        StandardDocumentTypes.VaccinationRecordCode => RecordCoverage.Vaccination,
        StandardDocumentTypes.FitToWorkAssessmentCode or StandardDocumentTypes.ClearanceCertificateCode => RecordCoverage.FitnessToWorkClearance,
        _ => null,
    };

    /// <summary>Both are valid on at least one common day. Without an expiry, a certificate stays valid.</summary>
    private static bool Overlaps(CrewCertificate a, CrewCertificate b) =>
        a.IssuedOn <= (b.ExpiresOn ?? DateOnly.MaxValue) && b.IssuedOn <= (a.ExpiresOn ?? DateOnly.MaxValue);

    private static string? Number(CrewCertificate certificate) =>
        string.IsNullOrWhiteSpace(certificate.Number) ? null : certificate.Number.Trim().ToUpperInvariant();

    private static CrewCertificateType TypeOf(RecordValidationInput input, CrewCertificate certificate) =>
        input.Types.FirstOrDefault(t => t.Id == certificate.CertificateTypeId)
        ?? throw new ArgumentException($"Certificate type {certificate.CertificateTypeId} isn't one of the client's.", nameof(input));

    private static string Iso(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
