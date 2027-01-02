using System.Globalization;
using ImmunoCare.Application.Tracking;

namespace ImmunoCare.Application.Reports;

/// <summary>A finished file, not sent before its access entry is written.</summary>
/// <param name="Table">Which of the section's tables, for the access log.</param>
public sealed record ReportFile(string FileName, byte[] Content, string Table);

/// <summary>
/// The sections' tables as CSV files: the page's figures, without names of people or requests. One table per file, so a
/// spreadsheet can use it. Only the period's months are in it, so a column adds up to the total on the page; a figure that needs
/// more requests is empty.
/// </summary>
public static class ReportCsv
{
    private const string Months = "months";
    private const string Purposes = "purposes";
    private const string Clinics = "clinics";
    private const string Steps = "steps";

    /// <summary>Each section's tables, the default first.</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Tables = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        [ReportSections.Volume] = [Months, Purposes],
        [ReportSections.Performance] = [Months, Steps],
        [ReportSections.Clinics] = [Clinics],
        [ReportSections.Cost] = [Months, Purposes, Clinics],
        [ReportSections.Readiness] = [Months],
    };

    private static readonly string[] Counts = ["Submitted", "Completed", "Rejected", "Cancelled"];
    private static readonly string[] Amounts = ["Currency", "Requests", "Estimated Total", "Company Share", "Crew Share", "Median per Request"];

    public static ReportFile Volume(ReportVolumeView view, string table) => table == Purposes
        ? File(ReportSections.Volume, table, view.Period, ["Purpose", .. Counts], view.Purposes.Select(p => Row(p.Name, Cells(p.Counts))))
        : File(ReportSections.Volume, table, view.Period, ["Month", .. Counts], view.Months.Where(m => m.InPeriod).Select(m => Row(m.Month, Cells(m.Counts))));

    public static ReportFile Performance(ReportPerformanceView view, string table) => table == Steps
        ? File(ReportSections.Performance, table, view.Period, ["Step", "Requests", "Median Working Days", "Target Working Days", "On Time %"],
            view.Steps.Select(s => Row(s.Name, [Text(s.Requests), Text(s.MedianDays), Text(s.TargetDays), Text(s.OnTimePercent)])))
        : File(ReportSections.Performance, table, view.Period, ["Month", "On Time", "Late", "On Time %"],
            view.Months.Where(m => m.InPeriod).Select(m => Row(m.Month, Cells(m.OnTime))));

    public static ReportFile ClinicList(ReportClinicsView view) =>
        File(ReportSections.Clinics, Clinics, view.Period, ["Clinic", "Completed", "On Time", "Late", "On Time %", "Median Clinic Working Days", "Median Turnaround Working Days"],
            view.Clinics.Select(c => Row(c.Name, [Text(c.Completed), .. Cells(c.OnTime), Text(c.ClinicDays), Text(c.TurnaroundDays)])));

    public static ReportFile Cost(ReportCostView view, string table) => table == Months
        ? File(ReportSections.Cost, table, view.Period, ["Month", .. Amounts],
            view.Currencies.SelectMany(c => c.Months.Where(m => m.InPeriod).Select(m => Row(m.Month, Cells(c.Currency, m.Amounts)))))
        : File(ReportSections.Cost, table, view.Period, [table == Purposes ? "Purpose" : "Clinic", .. Amounts],
            view.Currencies.SelectMany(c => ((table == Purposes ? c.Purposes : c.Clinics) ?? []).Select(g => Row(g.Name, Cells(c.Currency, g.Amounts)))));

    public static ReportFile Readiness(ReportReadinessView view) =>
        File(ReportSections.Readiness, Months, view.Period, ["Month", "Ready Crew %", "Target %"],
            view.Months.Where(m => m.InPeriod).Select(m => Row(m.Month, [Text((decimal?)m.ReadyPercent), Text((decimal)view.TargetPercent)])));

    private static ReportFile File(string section, string table, ReportPeriodView period, IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows) =>
        new($"{section}-{(table == section ? "" : $"{table}-")}{period.From}-to-{period.To}.csv", CsvWriter.Write(header, rows), table);

    private static IReadOnlyList<string?> Row(string name, IEnumerable<string?> cells) => [name, .. cells];

    private static string?[] Cells(ReportCountsView c) => [Text(c.Submitted), Text(c.Completed), Text(c.Rejected), Text(c.Cancelled)];

    private static string?[] Cells(ReportOnTimeView o) => [Text(o.Met), Text(o.Breached), Text(o.OnTimePercent)];

    private static string?[] Cells(string currency, ReportAmountsView a) => [currency, Text(a.Requests), a.Total, a.Company, a.Crew, a.MedianTotal];

    private static string? Text(int? number) => number?.ToString(CultureInfo.InvariantCulture);

    private static string? Text(decimal? number) => number?.ToString("0.0", CultureInfo.InvariantCulture);
}
