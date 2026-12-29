using System.Globalization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// Export Records, Compliance Report and Generate Medical Summary (crew-medical-records.md, decision 12). A file leaves the
// app's control, so the two CSV files are the same with and without clinical access.

/// <param name="Certificates">By crew id; someone without any has no entry.</param>
public sealed record CrewRecordExportData(
    IReadOnlyList<CrewRecordRow> Rows,
    IReadOnlyDictionary<int, IReadOnlyList<CrewCertificate>> Certificates,
    IReadOnlyDictionary<int, IReadOnlyList<ResolvedRequirement>> Requirements,
    IReadOnlyList<CrewCertificateType> Types);

/// <summary>A finished file, not sent before its access entry is written.</summary>
/// <param name="CrewIds">Whose rows are in it.</param>
/// <param name="Detail">Which filters were used, never their values: with the crew's ids they would tell a medical status.</param>
public sealed record CrewRecordFile(string FileName, byte[] Content, IReadOnlyList<int> CrewIds, string Detail);

/// <param name="TooLarge">More rows than <see cref="TrackingExport.MaxRows"/>: how many.</param>
public sealed record CrewRecordFileAnswer(CrewRecordFile? File, IReadOnlyDictionary<string, string[]>? Errors = null, int? TooLarge = null);

public static class CrewRecordExport
{
    /// <summary>Status level only: no issuer, number, outcome or restriction, and a certificate with a problem reads "Missing".</summary>
    public static byte[] Write(CrewRecordExportData data, DateOnly today)
    {
        var types = data.Types.Where(t => t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name, StringComparer.Ordinal).ToList();
        List<string> header =
        [
            "Crew ID", "Crew Name", "Rank", "Vessel", "Medical Status", "Compliance", "Next Expiry",
            .. types.SelectMany(t => new[] { $"{t.Name} Status", $"{t.Name} Expiry" }),
        ];
        return CsvWriter.Write(header, data.Rows.Select(row =>
        {
            var view = CrewRecordRowView.Of(row, today);
            var lines = CertificateLineView.For(
                CrewCompliance.Lines(data.Certificates.GetValueOrDefault(row.CrewId) ?? [], data.Requirements.GetValueOrDefault(row.CrewId) ?? [], today),
                data.Types,
                new CrewRecordAccess(Clinical: false));
            List<string?> values =
            [
                view.EmployeeNumber, view.Name, view.Rank, view.Vessel?.Name, Label(view.MedicalStatus), Label(view.Compliance), Date(view.NextExpiry),
                .. types.SelectMany(t => Certificate(lines.Where(l => l.TypeCode == t.Code).ToList())),
            ];
            return (IReadOnlyList<string?>)values;
        }));
    }

    /// <summary>The one valid longest, for a type that can have several. Empty when the crew member has none and needs none.</summary>
    private static string?[] Certificate(List<CertificateLineView> ofType)
    {
        if (ofType.Where(l => l.IssuedOn is not null).MaxBy(l => l.ExpiresOn ?? DateOnly.MaxValue) is { } held)
        {
            return [Label(held.Status), Date(held.ExpiresOn)];
        }

        return ofType.FirstOrDefault() switch
        {
            { ToBeConfirmed: true } => ["To be confirmed", null],
            { Required: true } => ["Missing", null],
            _ => [null, null],
        };
    }

    /// <summary>"export, 2 selected: 2 crew" or "export, filters status, search: 12 crew".</summary>
    public static string Detail(CrewRecordFilter filter, int rows)
    {
        List<string> used = [];
        void Add(bool set, string name)
        {
            if (set)
            {
                used.Add(name);
            }
        }

        Add(filter.Status is not null, "status");
        Add(filter.VesselId is not null, "vessel");
        Add(filter.CertificateType is not null, "certificate");
        Add(filter.Expiry is not null, "expiry");
        Add(filter.Compliance is not null, "compliance");
        Add(filter.Preset is not null, "tile");
        Add(filter.Text is not null, "search");
        var what = filter.CrewIds is { } ids ? $", {ids.Count} selected" : used.Count > 0 ? $", filters {string.Join(", ", used)}" : "";
        return string.Create(CultureInfo.InvariantCulture, $"export{what}: {rows} crew");
    }

    // The browser's own labels, in the app's one language: the file is made on the server.
    internal static string Label(string code) => code switch
    {
        "fit-to-work" => "Fit to Work",
        "fit-with-restrictions" => "Fit with Restrictions",
        "unfit" => "Unfit",
        "pending-update" => "Pending Update",
        "no-record" => "No Record",
        "compliant" => "Compliant",
        "action-required" => "Action Required",
        "non-compliant" => "Non-Compliant",
        "valid" => "Valid",
        "expiring" => "Expiring",
        "expired" => "Expired",
        "missing" => "Missing",
        _ => code,
    };

    internal static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

public static class ComplianceReport
{
    /// <summary>The hub's figures, without any name.</summary>
    public static byte[] Write(CrewRecordDashboardView view)
    {
        static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
        static string? OneDecimal(decimal? value) => value?.ToString("0.0", CultureInfo.InvariantCulture);
        var (to, before) = (CrewRecordExport.Date(view.To)!, CrewRecordExport.Date(view.PreviousTo)!);
        IReadOnlyList<string?> Tile(string section, string measure, CrewTileView tile) =>
            [section, measure, Whole(tile.Count), Whole(view.TotalCrew), OneDecimal(tile.Percent), Whole(tile.Trend.Current), Whole(tile.Trend.Previous)];
        IReadOnlyList<string?> Fact(string measure, string? value) => ["Report", measure, value, null, null, null, null];

        return CsvWriter.Write(
            ["Section", "Measure", $"Value today ({CrewRecordExport.Date(view.Today)})", "Out Of", "Percent", $"Value on {to}", $"Value on {before}"],
            [
                Fact("Period", $"{CrewRecordExport.Date(view.From)} to {to}"),
                Fact("Period before", $"{CrewRecordExport.Date(view.PreviousFrom)} to {before}"),
                Fact("Active crew", Whole(view.TotalCrew)),
                Tile("Records", "Crew with a record", view.WithRecord),
                Tile("Records", "Valid clearances", view.ValidClearances),
                Tile("Records", "Expiring soon", view.ExpiringSoon),
                Tile("Records", "Pending updates", view.PendingUpdates),
                Tile("Records", "Fit to work", view.FitToWork),
                Tile("Compliance", "Compliant", view.Compliant),
                Tile("Compliance", "Action required", view.ActionRequired),
                Tile("Compliance", "Non-compliant", view.NonCompliant),
                ["Compliance", "Target", null, null, Whole(view.TargetPercent), null, null],
                .. view.Certificates.Select(c => (IReadOnlyList<string?>)
                    ["Certificates", c.TypeName, Whole(c.Valid), Whole(c.Needed), c.Needed == 0 ? "Not required" : OneDecimal(c.Percent), null, null]),
                ["Renewals", "In the period", Whole(view.RenewalGap.Renewals), null, null, null, null],
                ["Renewals", "Average gap in the period (days)", OneDecimal(view.RenewalGap.AverageDays), null, null, null, null],
                ["Renewals", "In the period before", Whole(view.RenewalGap.PreviousRenewals), null, null, null, null],
                ["Renewals", "Average gap in the period before (days)", OneDecimal(view.RenewalGap.PreviousAverageDays), null, null, null, null],
            ]);
    }
}
