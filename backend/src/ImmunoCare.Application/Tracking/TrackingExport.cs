using System.Globalization;
using System.Text;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// The hub's CSV export (medical-request-tracking.md, decision 9): the table's rows, without clinical data, clearance or cost.

/// <summary>What the export adds to a list row.</summary>
/// <param name="OverallDays">The stored <c>OverallDays</c>, as the Average Turnaround tile uses; only for completed requests, where known.</param>
public sealed record TrackingExportFacts(
    int RequestId, string RequestingUnit, DateOnly TargetCompletionDate, DateTimeOffset? CompletedAt, decimal? OverallDays);

/// <summary>A finished file, not sent before its access entry is written.</summary>
/// <param name="CrewIds">Whose rows are in it, for the access log.</param>
/// <param name="Detail">The access entry's detail: what was asked and how many rows, never the text searched for.</param>
public sealed record TrackingExportFile(string FileName, byte[] Content, IReadOnlyList<int> CrewIds, string Detail);

/// <summary>A query's file, or why there is none.</summary>
/// <param name="TooLarge">More rows than <see cref="TrackingExport.MaxRows"/>: how many.</param>
public sealed record TrackingExportAnswer(
    TrackingExportFile? File, IReadOnlyDictionary<string, string[]>? Errors = null, string? MissingPermission = null, int? TooLarge = null)
{
    public static readonly TrackingExportAnswer SignedOut = new((TrackingExportFile?)null);
}

public static class TrackingExport
{
    public const int MaxRows = 5000;
    public const int MaxSelected = 200;
    public const string TooLargeCode = "export-too-large";
    public const string IdsMessage = "Choose between 1 and 200 requests.";

    public static readonly IReadOnlyList<string> Columns =
    [
        "Request ID", "Crew ID", "Crew Name", "Service Type", "Requested By", "Clinic", "Appointment Date", "Appointment Time", "Status",
        "Current Step", "Progress %", "Requested On", "Target Completion", "Completed On", "SLA Status", "Turnaround (working days)",
        "Responsible Person", "Issues",
    ];

    /// <summary>
    /// The selected rows' ids from <c>ids=1,2,3</c>; null when not given. They replace the filters; with both, it would be
    /// unclear which rows the file holds.
    /// </summary>
    public static IReadOnlyList<int>? ParseIds(string? value, TrackingListInput input, FieldErrors errors)
    {
        var ids = ParseIds(value, IdsMessage, errors);
        if (ids is not null
            && (input is not { ServiceType: null, ClinicId: null, CrewId: null, From: null, To: null }
                || !string.IsNullOrWhiteSpace(input.Q) || !string.IsNullOrWhiteSpace(input.Status) || !string.IsNullOrWhiteSpace(input.Preset)))
        {
            errors.Add("ids", "Use selected requests or filters, not both.");
        }

        return ids;
    }

    /// <summary>Between 1 and <see cref="MaxSelected"/> different ids; null when not given, or with an error.</summary>
    public static IReadOnlyList<int>? ParseIds(string? value, string message, FieldErrors errors)
    {
        if (value is null)
        {
            return null;
        }

        var ids = new HashSet<int>();
        foreach (var part in value.Split(','))
        {
            if (!int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id < 1)
            {
                errors.Add("ids", message);
                return null;
            }

            ids.Add(id);
        }

        if (ids.Count > MaxSelected)
        {
            errors.Add("ids", message);
        }

        return [.. ids];
    }

    public static IReadOnlyList<string?> Row(TrackingRow row, TrackingFacts facts, TrackingExportFacts extra, WorkingCalendar calendar, DateTimeOffset now)
    {
        var progress = RequestStepProgress.Of(row.Stage, facts.RequestedAt, facts.History, facts.Issues.Steps);
        return
        [
            row.RequestNumber,
            row.CrewEmployeeNumber,
            $"{row.CrewFamilyName.Trim()}, {row.CrewGivenName.Trim()}",
            row.PurposeName,
            extra.RequestingUnit,
            row.ClinicName,
            Date(row.AppointmentDate),
            row.AppointmentStartTime?.ToString("HH:mm", CultureInfo.InvariantCulture),
            Status(row.Stage),
            progress.Current?.Name,
            progress.Percent.ToString(CultureInfo.InvariantCulture),
            Date(row.RequestedAt is { } requested ? calendar.DateOf(requested) : null),
            Date(extra.TargetCompletionDate),
            Date(extra.CompletedAt is { } completed ? calendar.DateOf(completed) : null),
            Sla(SlaCalculator.Calculate(facts.Issues.Sla, calendar, now).Status),
            extra.OverallDays is { } days ? Math.Round(days, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture) : null,
            row.AssigneeName,
            string.Join("; ", RequestIssueRules.Evaluate(facts.Issues, calendar, now).Select(Issue)),
        ];
    }

    /// <summary>"export, scope team, status in-progress, search: yes: 12 requests". Every name in it was checked first.</summary>
    public static string Detail(TrackingListQuery query, TrackingListInput input, int? selected, int rows)
    {
        var parts = new List<string> { "export", $"scope {query.Filter.Scope.ToString().ToLowerInvariant()}" };
        if (selected is { } count)
        {
            parts.Add($"{count.ToString(CultureInfo.InvariantCulture)} selected");
        }

        void Add(string name, object? value)
        {
            if (value is not null)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{name} {value}"));
            }
        }

        Add("status", string.IsNullOrWhiteSpace(input.Status) ? null : input.Status.Trim().ToLowerInvariant());
        Add("preset", string.IsNullOrWhiteSpace(input.Preset) ? null : input.Preset.Trim());
        Add("service type", input.ServiceType);
        Add("clinic", input.ClinicId);
        Add("crew", input.CrewId);
        Add("from", Date(input.From));
        Add("to", Date(input.To));
        if (query.Filter.Text is not null)
        {
            parts.Add("search: yes");
        }

        return string.Create(CultureInfo.InvariantCulture, $"{string.Join(", ", parts)}: {rows} {(rows == 1 ? "request" : "requests")}");
    }

    // The browser's own labels, in the app's one language: the file is made on the server. Completed isn't called
    // "Fit-to-Work / Final" here: beside the name of someone who wasn't cleared, a file can't explain it.

    public static string Status(MedicalRequestStage stage) => stage switch
    {
        MedicalRequestStage.PendingApproval => "Pending Approval",
        MedicalRequestStage.Scheduled => "Clinic Scheduled",
        MedicalRequestStage.InProgress => "Medical Examination",
        MedicalRequestStage.ForReview => "Results & Clearance",
        _ => stage.ToString(),
    };

    public static string Sla(SlaStatus status) => status switch
    {
        SlaStatus.NotStarted => "Not Started",
        SlaStatus.OnTrack => "On Track",
        SlaStatus.AtRisk => "At Risk",
        SlaStatus.NotApplicable => "Not Applicable",
        _ => status.ToString(),
    };

    public static string Issue(string code) => code switch
    {
        RequestIssueCodes.SlaBreached => "SLA breached",
        RequestIssueCodes.SlaAtRisk => "SLA at risk",
        RequestIssueCodes.EscalationOpen => "Escalation open",
        RequestIssueCodes.DocumentRejected => "Document rejected",
        RequestIssueCodes.DocumentMissing => "Document missing",
        RequestIssueCodes.ApprovalOverdue => "Approval overdue",
        RequestIssueCodes.AppointmentPassed => "Appointment passed",
        _ => code,
    };

    private static string? Date(DateOnly? date) => date?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}

/// <summary>Writes CSV that a spreadsheet opens as text: no value can start a formula.</summary>
public static class CsvWriter
{
    /// <summary>UTF-8 with a byte order mark, for Excel; lines end with CR LF.</summary>
    public static byte[] Write(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string?>> rows)
    {
        var text = new StringBuilder();
        Line(text, header);
        foreach (var row in rows)
        {
            Line(text, row);
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(text.ToString())];
    }

    /// <summary>Quoted, with quotes doubled. A value a spreadsheet could run as a formula gets a leading <c>'</c>.</summary>
    public static string Field(string? value)
    {
        var text = value ?? "";
        var guard = text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r' or '\n' ? "'" : "";
        return $"\"{guard}{text.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
    }

    private static void Line(StringBuilder text, IReadOnlyList<string?> values) => text.AppendJoin(',', values.Select(Field)).Append("\r\n");
}
