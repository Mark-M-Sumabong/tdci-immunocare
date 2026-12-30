using System.Globalization;
using ImmunoCare.Application.Tracking;

namespace ImmunoCare.Application.PemeCertificates;

/// <summary>The two lists as CSV files: what the page shows this viewer, nothing more.</summary>
public static class PemeCertificateExport
{
    public static readonly IReadOnlyList<string> CertificateColumns =
    [
        "Crew ID", "Crew Name", "Position", "On Board", "Certificate", "Required", "Status", "Issued On", "Expires On", "Days Left", "Renewal",
        "Request ID", "Request Target", "Joining Vessel", "Joining Date",
    ];

    public static readonly IReadOnlyList<string> PemeColumns =
    [
        "Request ID", "Crew ID", "Crew Name", "Position", "Clinic", "Appointment Date", "Appointment Time", "Tests Finished", "Tests", "Waiting For",
        "Who Acts", "Since", "Days Waiting", "Target Date", "Won't Finish in Time", "Joining Vessel", "Joining Date", "Completed On",
    ];

    public static readonly IReadOnlyList<string> OutcomeColumns = ["Outcome", "Valid Until"];

    public static byte[] Certificates(IEnumerable<CertificateListItemView> rows) => CsvWriter.Write(CertificateColumns, rows.Select(r => (IReadOnlyList<string?>)
    [
        r.Crew.EmployeeNumber, r.Crew.Name, r.Crew.Position, r.Crew.Vessel?.Name, r.Certificate.Name,
        r.Certificate.Required ? "Yes" : r.Certificate.ToBeConfirmed ? "To be confirmed" : "No",
        Label(r.Certificate.Status), Date(r.Certificate.IssuedOn), Date(r.Certificate.ExpiresOn), Number(r.Certificate.DaysLeft), Label(r.Certificate.Renewal),
        r.Certificate.Request?.RequestNumber, Date(r.Certificate.Request?.TargetDate), r.Crew.Joining?.Vessel.Name, Date(r.Crew.Joining?.Date),
    ]));

    /// <param name="withOutcome">The two outcome columns are only there for those who may see them.</param>
    public static byte[] Pemes(IEnumerable<PemeView> rows, bool withOutcome) => CsvWriter.Write(
        withOutcome ? [.. PemeColumns, .. OutcomeColumns] : PemeColumns,
        rows.Select(r =>
        {
            IReadOnlyList<string?> cells =
            [
                r.RequestNumber, r.EmployeeNumber, r.Name, r.Position, r.Clinic?.Name, Date(r.AppointmentDate),
                r.AppointmentTime?.ToString("HH:mm", CultureInfo.InvariantCulture), Number(r.TestsFinished), Number(r.Tests), Label(r.WaitingFor), Actor(r.WaitingFor),
                Date(r.Since), Number(r.DaysWaiting), Date(r.TargetDate), r.Late ? "Yes" : "No", r.Joining?.Vessel.Name, Date(r.Joining?.Date), Date(r.CompletedOn),
            ];
            return withOutcome ? [.. cells, Label(r.Outcome), Date(r.ValidUntil)] : cells;
        }));

    /// <summary>"export, filters status, search: 12 certificates". Never a filter's value.</summary>
    public static string Detail(CertificateFilter filter, int rows) => Detail(
        [
            (filter.TypeCode is not null, "certificate"),
            (filter.Status is not null, "status"),
            (filter.Renewal is not null, "renewal"),
            (filter.Required, "required"),
            (filter.ExpiresFrom is not null || filter.ExpiresTo is not null, "expiry date"),
            (filter.Crew.VesselId is not null, "vessel"),
            (filter.Crew.Position is not null, "position"),
            (filter.Preset is not null, "tile"),
            (filter.Crew.Text is not null, "search"),
        ],
        rows, "certificates");

    public static string Detail(PemeFilter filter, int rows) => Detail(
        [
            (filter.Waiting is { Count: > 0 }, "waiting for"),
            (filter.ClinicId is not null, "clinic"),
            (filter.AppointmentFrom is not null || filter.AppointmentTo is not null, "appointment"),
            (filter.Late, "late"),
            (filter.Completed, "completed"),
            (filter.Text is not null, "search"),
        ],
        rows, "PEMEs");

    private static string Detail(IEnumerable<(bool Used, string Name)> filters, int rows, string what)
    {
        List<string> used = [.. filters.Where(f => f.Used).Select(f => f.Name)];
        return string.Create(CultureInfo.InvariantCulture, $"export{(used.Count > 0 ? $", filters {string.Join(", ", used)}" : "")}: {rows} {what}");
    }

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string? Number(int? number) => number?.ToString(CultureInfo.InvariantCulture);

    // The page's own labels, in the app's one language: the file is made on the server.
    private static string? Label(string? code) => code switch
    {
        "valid" => "Valid",
        "expiring" => "Expiring",
        "expired" => "Expired",
        "missing" => "Missing",
        "not-started" => "Not started",
        "late" => "Won't finish in time",
        "in-progress" => "In progress",
        "answer" => "Waiting for an answer",
        "approval" => "Waiting for approval",
        "missed" => "Appointment missed",
        "confirmation" => "Clinic to confirm",
        "appointment" => "Booked",
        "examination" => "At the clinic",
        "results" => "Waiting for results",
        "evaluation" => "Further evaluation",
        "release" => "Ready to finalize",
        "under-review" => "Under medical review",
        "cleared" => "Cleared",
        "conditionally-cleared" => "Conditionally Cleared",
        "not-cleared" => "Not Cleared",
        "pending" => "Pending",
        _ => code,
    };

    private static string? Actor(string? waitingFor) => waitingFor switch
    {
        "answer" => "Whoever was asked",
        "approval" => "Approver",
        "missed" => "Crewing",
        "confirmation" or "examination" => "Clinic",
        "results" => "Clinic, then Medical",
        "evaluation" or "under-review" => "Medical",
        "release" => "Medical or Crewing",
        _ => null,
    };
}
