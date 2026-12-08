namespace ImmunoCare.Application.MedicalRequests;

/// <summary>
/// The document types every client starts with, and what the standard PEME package requires
/// (docs/architecture/medical-request-draft.md, section 13.5). Codes are stored and must never change; names may.
/// Added by the Step 4 migration for existing clients and by the start-up sync for later ones; a client's own edits
/// are never overwritten.
/// </summary>
public static class StandardDocumentTypes
{
    public const string CrewInformationSheetCode = "CREW_INFO_SHEET";
    public const string PreviousMedicalRecordCode = "PREVIOUS_MEDICAL_RECORD";
    public const string ValidIdPassportCode = "VALID_ID_PASSPORT";
    public const string VaccinationRecordCode = "VACCINATION_RECORD";
    public const string OtherCode = "OTHER";

    /// <summary>The clinic's appointment confirmation, uploaded at Clinic Scheduling (S6).</summary>
    public const string AppointmentConfirmationCode = "APPOINTMENT_CONFIRMATION";

    public static readonly IReadOnlyList<StandardDocumentType> All =
    [
        new(CrewInformationSheetCode, "Crew Information Sheet", 10),
        new(PreviousMedicalRecordCode, "Previous Medical Record", 20),
        new(ValidIdPassportCode, "Valid ID / Passport", 30),
        new(VaccinationRecordCode, "Vaccination Record", 40),
        new(AppointmentConfirmationCode, "Appointment Confirmation", 50),
        new(OtherCode, "Other", 90),
    ];

    /// <summary>Package code → the document type codes it requires, in display order.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> RequiredByPackage =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [StandardServiceCoverage.SeafarerPemePackageCode] =
                [CrewInformationSheetCode, PreviousMedicalRecordCode, ValidIdPassportCode, VaccinationRecordCode],
        };
}

public sealed record StandardDocumentType(string Code, string Name, int SortOrder);
