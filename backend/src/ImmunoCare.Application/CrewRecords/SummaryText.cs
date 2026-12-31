using System.Globalization;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

/// <summary>The summary's codes in words, for the PDF: it is made on the server, in the app's one language. The browser has its own.</summary>
public static class SummaryText
{
    public const string NotRecorded = "Not recorded";

    public static string Of(SummarySection section) => section switch
    {
        SummarySection.PersonalInfo => "Personal Info",
        SummarySection.MedicalHistory => "Medical History",
        SummarySection.Certificates => "Certificates & Clearances",
        SummarySection.Examinations => "PEME / Exams",
        SummarySection.FitToWork => "Fit-to-Work Status",
        SummarySection.Immunizations => "Immunization Records",
        SummarySection.Attachments => "Attachments",
        SummarySection.ComplianceNotes => "Compliance Notes",
        _ => "Insights",
    };

    public static string Of(SummaryType type) => type switch
    {
        SummaryType.Full => "Full Medical Summary",
        SummaryType.DeploymentReadiness => "Deployment Readiness Summary",
        SummaryType.Certificates => "Certificates & Clearances Summary",
        _ => "Medical History Summary",
    };

    public static string Of(FitnessOutcome? outcome) => outcome switch
    {
        FitnessOutcome.FitToWork => "Fit to Work",
        FitnessOutcome.FitWithRestrictions => "Fit with Restrictions",
        FitnessOutcome.Unfit => "Unfit",
        FitnessOutcome.Pending => "Pending",
        _ => "",
    };

    public static string Purpose(RecordPurpose? purpose, string? other) => purpose switch
    {
        null => "Certificates filed",
        RecordPurpose.Peme => "PEME",
        RecordPurpose.PostIllness => "Post-Illness",
        RecordPurpose.Other when other is not null => other,
        _ => purpose.Value.ToString(),
    };

    public static string Of(SummaryAssessment assessment) => (assessment.ResultName, assessment.Result) switch
    {
        (null, null) => NotRecorded,
        (null, { } result) => result.ToString(),
        ({ } name, ResultStatus.Flagged) when !string.Equals(name, nameof(ResultStatus.Flagged), StringComparison.OrdinalIgnoreCase) => $"{name} (flagged)",
        ({ } name, _) => name,
    };

    /// <summary>Medical statuses, compliance, certificate statuses, readiness, and its reasons.</summary>
    public static string Code(string code) => code switch
    {
        "ready-for-onboarding" => "Ready for Onboarding",
        "ready-with-restrictions" => "Ready with Restrictions",
        "not-ready" => "Not Ready",
        "ready" => "Medical status and critical certificates are in order",
        "restrictions" => "Fit with restrictions",
        "result-pending" => "The result is still pending",
        "certificate-expired" => "A critical certificate has expired",
        "certificate-missing" => "A critical certificate is missing",
        "onboard" => "On board",
        "joining" => "Joining",
        "none" => "No current assignment",
        _ => CrewRecordExport.Label(code),
    };

    /// <summary>TODO(medical-review): these sentences. They follow from the medical status, because the records keep no recommendation.</summary>
    public static string Recommendation(string status) => status switch
    {
        "fit-to-work" => "Fit for work, as decided in the latest examination.",
        "fit-with-restrictions" => "Fit for work within the restrictions above.",
        "unfit" => "Not fit for work until a new examination says otherwise.",
        "pending-update" => "Wait for the examination's result.",
        _ => "An examination is needed.",
    };

    public static string Of(SummaryInsight insight)
    {
        string Value(string key) => insight.Values.GetValueOrDefault(key, "");
        string Date() => DateOnly.TryParseExact(Value("date"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var on) ? Of(on) : "";
        return insight.Code switch
        {
            SummaryInsights.NoRecord => "There is no medical record yet.",
            SummaryInsights.StatusNeedsAttention => $"The medical status is {Code(Value("status"))}.",
            SummaryInsights.NoExamInPeriod => "No examination in this period.",
            SummaryInsights.NoFindingsInPeriod => "No Unfit or restricted outcome in this period.",
            SummaryInsights.FindingsInPeriod => $"Examinations with an Unfit or restricted outcome in this period: {Value("count")}.",
            SummaryInsights.FlaggedResults => $"Flagged results in this period: {Value("count")}.",
            SummaryInsights.CertificateProblem => $"{Value("certificate")}: its outcome is not acceptable.",
            SummaryInsights.AllCertificatesValid => $"All certificates are valid ({Value("count")}).",
            SummaryInsights.CertificatesValid => $"{Value("count")} of {Value("total")} certificates are valid.",
            SummaryInsights.CertificateExpired => $"{Value("certificate")} expired on {Date()}.",
            SummaryInsights.CertificateMissing => $"{Value("certificate")} is missing.",
            SummaryInsights.UpcomingRenewal => $"{Value("certificate")} is due for renewal by {Date()} ({DaysLeft(Value("days"))}).",
            SummaryInsights.NextRenewal => $"The next renewal is due by {Date()} ({DaysLeft(Value("days"))}).",
            _ => insight.Code,
        };
    }

    public static string Of(SummaryAction action) => action.Code switch
    {
        "renew" when action.Due is { } due => $"Renew {action.Certificate} (valid until {Of(due)})",
        "renew" => $"Renew {action.Certificate}",
        "obtain" => $"Obtain {action.Certificate}",
        "confirm" => $"Confirm whether {action.Certificate} is needed",
        "create-record" => "Create a medical record",
        "await-result" => "Wait for the examination's result",
        "review-fitness" => "Review fitness with a medical officer",
        _ => action.Code,
    };

    public static string Of(SummaryStep step) => step.Code switch
    {
        "exam-done" => "Medical exam done",
        "results-reviewed" => "Results reviewed",
        "certificates-in-order" => "Critical certificates in order",
        "summary-generated" => "Summary generated",
        "ready" => "Ready",
        _ => step.Code,
    };

    /// <summary>"12 Jun 2031".</summary>
    public static string Of(DateOnly? date) => date?.ToString("d MMM yyyy", CultureInfo.InvariantCulture) ?? "–";

    public static string Of(SummaryDue? due) => due is null ? "–" : $"{Of(due.Date)} ({DaysLeft(due.Days.ToString(CultureInfo.InvariantCulture))})";

    private static string DaysLeft(string days) => days switch
    {
        "0" => "today",
        "1" => "1 day left",
        _ => $"{days} days left",
    };
}
