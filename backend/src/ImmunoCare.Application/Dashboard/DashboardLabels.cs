using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Dashboard;

/// <summary>
/// The keys and display labels the dashboard uses for each stored value.
/// They match the sample data the frontend was built with (Modules 2–5).
/// </summary>
public static class DashboardLabels
{
    public static string AppointmentType(AppointmentType type) => type switch
    {
        Domain.Medical.AppointmentType.Peme => "PEME (Pre-Employment)",
        Domain.Medical.AppointmentType.FitToWork => "Medical Fit-to-Work",
        Domain.Medical.AppointmentType.LaboratoryDiagnostics => "Laboratory / Diagnostics",
        Domain.Medical.AppointmentType.Periodic => "Periodic Medical",
        Domain.Medical.AppointmentType.Vaccination => "Vaccination / Immunization",
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static string CaseStatus(MedicalCaseStatus status) => status switch
    {
        MedicalCaseStatus.PendingResults => "pending-results",
        MedicalCaseStatus.ForRenewal => "for-renewal",
        MedicalCaseStatus.InProcess => "in-process",
        MedicalCaseStatus.ForReview => "for-review",
        _ => throw new ArgumentOutOfRangeException(nameof(status), status, null),
    };

    public static (string Key, string Label) Compliance(CertificateType type) => type switch
    {
        CertificateType.Peme => ("peme", "PEME Completion"),
        CertificateType.MedicalCertificate => ("certificate", "Medical Certificate Validity"),
        CertificateType.Vaccination => ("vaccination", "Vaccination / Immunization"),
        CertificateType.TrainingMedicalFit => ("training", "Training Medical Fit"),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };

    public static (string Key, string Label) RequestType(MedicalRequestType type) => type switch
    {
        MedicalRequestType.Peme => ("peme", "PEME (Pre-Employment)"),
        MedicalRequestType.FitToWork => ("fit-to-work", "Fit-to-Work Clearance"),
        MedicalRequestType.Periodic => ("periodic", "Periodic Medical"),
        MedicalRequestType.SpecialExam => ("special", "Special Exam / Diagnostics"),
        MedicalRequestType.Other => ("others", "Others"),
        _ => throw new ArgumentOutOfRangeException(nameof(type), type, null),
    };
}
