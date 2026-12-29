using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>
/// The lookups every client starts with (crew-medical-records.md, decisions 3 and 11). Codes are stored and must never
/// change; names may. TODO(product-review): the types, the matrix, the months and the target need business and medical review.
/// </summary>
public static class StandardCrewRecords
{
    public const string MedicalCertificateCode = "MEDICAL_CERTIFICATE";
    public const string FitToWorkClearanceCode = "FIT_TO_WORK_CLEARANCE";
    public const string VaccinationCode = "VACCINATION";
    public const string DrugAlcoholTestCode = "DRUG_ALCOHOL_TEST";
    public const string SpecialExamCode = "SPECIAL_EXAM";
    public const string OtherCode = "OTHER";

    public static readonly IReadOnlyList<StandardCertificateType> CertificateTypes =
    [
        new(MedicalCertificateCode, "Medical Certificate", 10, NeedsExpiry: true, UsesClearanceValidity: true),
        new(FitToWorkClearanceCode, "Fit-to-Work Clearance", 20, NeedsExpiry: true, UsesClearanceValidity: true),
        new(VaccinationCode, "Vaccination / Immunization", 30),
        new(DrugAlcoholTestCode, "Drug & Alcohol Test", 40, NeedsOutcome: true),
        new(SpecialExamCode, "Special Exam / Diagnostics", 50),
        new(OtherCode, "Other Certificate", 90, AllowsSeveral: true),
    ];

    public static readonly IReadOnlyList<StandardCertificateRequirement> Requirements =
    [
        new(MedicalCertificateCode, IsCritical: true),
        new(FitToWorkClearanceCode, IsCritical: true),
        new(VaccinationCode, IsCritical: false, StandardDocumentTypes.PanamaFlagCondition),
    ];

    public static readonly IReadOnlyList<StandardUpdateReason> UpdateReasons =
    [
        new("certificate-expiring", "Certificate is expiring", 10),
        new("certificate-missing", "Certificate is missing", 20),
        new("information-outdated", "Information is out of date", 30),
        new("document-unreadable", "Document can't be read", 40),
        new("other", "Other", 90),
    ];
}

public sealed record StandardCertificateType(
    string Code,
    string Name,
    int SortOrder,
    bool NeedsExpiry = false,
    bool NeedsOutcome = false,
    bool UsesClearanceValidity = false,
    bool AllowsSeveral = false);

public sealed record StandardCertificateRequirement(string TypeCode, bool IsCritical, string? Condition = null);

public sealed record StandardUpdateReason(string Code, string Name, int SortOrder);

/// <summary>How long a certificate may be valid (decisions 3 and 7). Pure.</summary>
public static class CertificateValidity
{
    /// <summary>The medical request purpose whose clearance validity rule a record's purpose uses; null for the client's default rule.</summary>
    public static string? RequestPurposeCode(RecordPurpose? purpose) => purpose switch
    {
        RecordPurpose.Peme => StandardLookups.PemeCode,
        RecordPurpose.Periodic => FinalizedRecords.PeriodicCode,
        _ => null,
    };

    /// <param name="clearanceRule">The client's clearance validity rule for the record's purpose.</param>
    public static DateOnly? DefaultUntil(CrewCertificateType type, DateOnly issuedOn, ValidityRuleFacts clearanceRule) =>
        Add(issuedOn, type.UsesClearanceValidity ? clearanceRule.DefaultMonths : type.DefaultMonths);

    /// <summary>The latest expiry allowed; null for no limit.</summary>
    public static DateOnly? MaxUntil(CrewCertificateType type, DateOnly issuedOn, ValidityRuleFacts clearanceRule) =>
        Add(issuedOn, type.UsesClearanceValidity ? clearanceRule.MaxMonths : type.MaxMonths);

    private static DateOnly? Add(DateOnly date, int? months) => months is { } count ? date.AddMonths(count) : null;
}
