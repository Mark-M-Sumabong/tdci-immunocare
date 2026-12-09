using ImmunoCare.Domain.Medical;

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

    /// <summary>
    /// The clinic's reports, uploaded at the Medical Examination (M5), all clinical (M6). TODO(product-review): marked
    /// for review. Added for existing clients by the MedicalExaminationData migration.
    /// </summary>
    public const string MedicalExamReportCode = "MEDICAL_EXAM_REPORT";
    public const string LaboratoryResultsCode = "LABORATORY_RESULTS";
    public const string RadiologyReportCode = "RADIOLOGY_REPORT";
    public const string EcgReportCode = "ECG_REPORT";
    public const string DrugTestResultCode = "DRUG_TEST_RESULT";

    /// <summary>
    /// The clearance certificate (R3, R12): sensitivity Clearance, read with view-clearance or clinical access.
    /// TODO(product-review): marked for review. Added for existing clients by the ResultsClearanceData migration.
    /// </summary>
    public const string ClearanceCertificateCode = "MEDICAL_CLEARANCE_CERTIFICATE";

    /// <summary>
    /// The clinic's Fit-to-Work assessment (section 13, F4): it states fitness, not test values, so its sensitivity is
    /// Clearance, like the certificate. TODO(product-review): marked for review. Added for existing clients by the
    /// Fit-to-Work data migration.
    /// </summary>
    public const string FitToWorkAssessmentCode = "FIT_TO_WORK_ASSESSMENT";

    public static readonly IReadOnlyList<StandardDocumentType> All =
    [
        new(CrewInformationSheetCode, "Crew Information Sheet", 10),
        new(PreviousMedicalRecordCode, "Previous Medical Record", 20),
        new(ValidIdPassportCode, "Valid ID / Passport", 30),
        new(VaccinationRecordCode, "Vaccination Record", 40),
        new(AppointmentConfirmationCode, "Appointment Confirmation", 50),
        new(MedicalExamReportCode, "Medical Examination Report", 60, DocumentSensitivity.Clinical),
        new(LaboratoryResultsCode, "Laboratory Results", 61, DocumentSensitivity.Clinical),
        new(RadiologyReportCode, "Radiology Report", 62, DocumentSensitivity.Clinical),
        new(EcgReportCode, "ECG Report", 63, DocumentSensitivity.Clinical),
        new(DrugTestResultCode, "Drug Test Result", 64, DocumentSensitivity.Clinical),
        new(ClearanceCertificateCode, "Medical Clearance Certificate", 65, DocumentSensitivity.Clearance),
        new(FitToWorkAssessmentCode, "Fit-to-Work Assessment", 66, DocumentSensitivity.Clearance),
        new(OtherCode, "Other", 90),
    ];

    /// <summary>
    /// Purpose code → the final documents it requires before finalizing (section 13, F4), in display order: the
    /// certificate only when cleared, the assessment for every outcome. TODO(product-review): marked for review. Added
    /// for existing clients by the FitToWorkFinalData migration; a client that has its own rows keeps them.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<StandardFinalRequirement>> FinalRequirementsByPurpose =
        new Dictionary<string, IReadOnlyList<StandardFinalRequirement>>(StringComparer.Ordinal)
        {
            [StandardLookups.PemeCode] =
                [new(ClearanceCertificateCode, ClearedOnly: true), new(FitToWorkAssessmentCode, ClearedOnly: false)],
        };

    /// <summary>Package code → the document type codes it requires, in display order.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> RequiredByPackage =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            [StandardServiceCoverage.SeafarerPemePackageCode] =
                [CrewInformationSheetCode, PreviousMedicalRecordCode, ValidIdPassportCode, VaccinationRecordCode],
        };
}

/// <summary>A standard required final document (F4).</summary>
public sealed record StandardFinalRequirement(string DocumentTypeCode, bool ClearedOnly);

/// <param name="Sensitivity">Clinical types are only read in full with <c>view-clinical-documents</c> (M6).</param>
public sealed record StandardDocumentType(string Code, string Name, int SortOrder, DocumentSensitivity Sensitivity = DocumentSensitivity.Standard);
