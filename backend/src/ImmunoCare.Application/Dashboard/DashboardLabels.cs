using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Dashboard;

/// <summary>
/// The keys and display labels the dashboard uses for each stored value.
/// They match the sample data the frontend was built with (Modules 2–5).
/// </summary>
public static class DashboardLabels
{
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
