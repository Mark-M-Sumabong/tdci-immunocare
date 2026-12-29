using System.Globalization;
using ImmunoCare.Application.Tracking;

namespace ImmunoCare.Application.Workforce;

/// <summary>The list as a CSV file: what the page shows, nothing more.</summary>
public static class WorkforceExport
{
    public static readonly IReadOnlyList<string> Columns =
    [
        "Crew ID", "Crew Name", "Position", "On Board", "Joining Vessel", "Joining Position", "Joining Date", "Days to Joining", "Readiness Today",
        "Readiness on Joining", "Main Blocker", "Certificate", "Certificate Expiry", "Who Acts", "In Progress", "Request ID", "Request Target",
        "Needs Attention",
    ];

    public static byte[] Write(IEnumerable<WorkforceRowView> rows) => CsvWriter.Write(Columns, rows.Select(r => (IReadOnlyList<string?>)
    [
        r.EmployeeNumber, r.Name, r.Position, r.Vessel?.Name, r.Joining?.Vessel.Name, r.Joining?.Position, Date(r.Joining?.Date),
        r.Joining is { DaysToJoining: >= 0 } joining ? joining.DaysToJoining.ToString(CultureInfo.InvariantCulture) : null, Label(r.Readiness), Label(r.Joining?.Readiness),
        Blocker(r.MainBlocker?.Code), r.MainBlocker?.Certificate, Date(r.MainBlocker?.ExpiresOn), Label(r.MainBlocker?.Actor), Label(r.Progress),
        r.Request?.RequestNumber, Date(r.Request?.TargetDate), r.NeedsAttention ? "Yes" : "No",
    ]));

    /// <summary>"export, filters blocker, search: 12 crew". Never a filter's value.</summary>
    public static string Detail(WorkforceFilter filter, int rows)
    {
        List<string> used = [.. new[]
        {
            (filter.VesselId is not null || filter.JoiningVesselId is not null, "vessel"),
            (filter.Position is not null, "position"),
            (filter.Readiness is not null || filter.OnJoining is not null, "readiness"),
            (filter.Blocker is not null, "blocker"),
            (filter.Progress is not null, "progress"),
            (filter.JoiningFrom is not null || filter.JoiningTo is not null, "joining date"),
            (filter.Preset is not null, "tile"),
            (filter.Text is not null, "search"),
        }.Where(f => f.Item1).Select(f => f.Item2)];
        return string.Create(CultureInfo.InvariantCulture, $"export{(used.Count > 0 ? $", filters {string.Join(", ", used)}" : "")}: {rows} crew");
    }

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    // The page's own labels, in the app's one language: the file is made on the server.
    private static string? Blocker(string? code) => code switch
    {
        "not-cleared" => "Not medically cleared",
        "no-record" => "No medical record",
        "certificate-expired" => "Certificate expired",
        "certificate-missing" => "Certificate missing",
        "expires-before-joining" => "Certificate ends before joining",
        _ => code,
    };

    private static string? Label(string? code) => code switch
    {
        "ready-for-onboarding" => "Ready for Onboarding",
        "ready-with-restrictions" => "Ready with Restrictions",
        "ready-to-join" => "Ready to Join",
        "expires-before-joining" => "Expires before Joining",
        "not-ready" => "Not Ready",
        "expired" => "Expired",
        "overdue" => "Overdue",
        "in-time" => "In progress",
        "late" => "Won't finish in time",
        "none" => "No",
        "medical" => "Medical",
        "crewing" => "Crewing",
        _ => code,
    };
}
