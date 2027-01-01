using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// The Compliance Report's reads and files (crew-medical-records.md, H1 and H2).

/// <summary>What the PDF prints.</summary>
/// <param name="Filters">"Vessel: MV Aurora", one per filter in use.</param>
/// <param name="AtRisk">The first <see cref="ComplianceFiles.PdfRows"/>.</param>
/// <param name="AtRiskTotal">All of them.</param>
public sealed record ComplianceDocument(
    string CompanyName, string MadeBy, DateTimeOffset MadeAt, IReadOnlyList<string> Filters, ComplianceReportView Report, IReadOnlyList<AtRiskRowView> AtRisk, int AtRiskTotal);

/// <summary>Makes the PDF (Infrastructure).</summary>
public interface ICompliancePdfWriter
{
    byte[] Write(ComplianceDocument document);
}

/// <summary>The report's own reads (Infrastructure), limited to the session's company by the query filter.</summary>
public interface IComplianceStore
{
    Task<ComplianceExtras> ExtrasAsync(int clientId, CancellationToken cancellationToken);

    /// <summary>Clinics that examined somebody, by name.</summary>
    Task<IReadOnlyList<NamedReference>> ClinicsAsync(CancellationToken cancellationToken);

    Task<(string Company, string User)> NamesAsync(int clientId, int userId, CancellationToken cancellationToken);

    // ---- Reviews and shares ----

    /// <summary>Active users who can open the report.</summary>
    Task<IReadOnlyList<NamedReference>> ReadersAsync(CancellationToken cancellationToken);

    /// <summary>Open ones first by due date, then the last 20 closed.</summary>
    Task<IReadOnlyList<ReviewTaskRow>> ReviewsAsync(ReviewTaskType type, CancellationToken cancellationToken);

    /// <summary>Adds the review with its reviewers' notices, or answers the one the key made before.</summary>
    Task<(ReviewTask Task, bool Existing)> AddReviewAsync(ReviewTask review, CancellationToken cancellationToken);

    /// <summary>Tracked, so <see cref="SaveAsync"/> keeps the change.</summary>
    Task<ReviewTask?> FindReviewAsync(int id, CancellationToken cancellationToken);

    /// <returns>False when the row changed after it was read.</returns>
    Task<bool> SaveAsync(CancellationToken cancellationToken);

    /// <summary>Adds the share with a notice for each user.</summary>
    Task<int> AddShareAsync(ComplianceShare share, CancellationToken cancellationToken);

    Task<ComplianceShare?> FindShareAsync(int id, CancellationToken cancellationToken);
}

/// <param name="Value">Null with <paramref name="Errors"/>.</param>
public sealed record ComplianceAnswer<T>(T? Value, IReadOnlyDictionary<string, string[]>? Errors = null)
    where T : class;

public interface IComplianceReports
{
    Task<ComplianceAnswer<ComplianceReportView>> ReportAsync(ComplianceScope scope, CancellationToken cancellationToken);

    Task<ComplianceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken);

    Task<ComplianceAnswer<AtRiskListView>> AtRiskAsync(ComplianceScope scope, int? page, int? pageSize, CancellationToken cancellationToken);

    /// <summary>Null for somebody who isn't active crew of the company.</summary>
    Task<CrewComplianceView?> CrewAsync(int crewId, CancellationToken cancellationToken);

    Task<CrewRecordFileAnswer> CsvAsync(ComplianceScope scope, CancellationToken cancellationToken);

    Task<CrewRecordFileAnswer> PdfAsync(ComplianceScope scope, CancellationToken cancellationToken);
}

public static class ComplianceFiles
{
    /// <summary>The at-risk rows a PDF holds; the CSV has everybody.</summary>
    public const int PdfRows = 200;

    public static readonly IReadOnlyList<string> Columns =
    [
        "Crew ID", "Crew Name", "Rank", "Vessel", "Compliance", "Medical Status", "Certificates Valid", "Certificates Required", "Next Expiry", "Next Record Review",
    ];

    /// <summary>One row per crew member, at status level.</summary>
    public static byte[] Csv(IEnumerable<CompliancePerson> people) => CsvWriter.Write(Columns, people
        .OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Row.CrewId)
        .Select(p => (IReadOnlyList<string?>)
        [
            p.Row.EmployeeNumber, p.Name, p.Row.Rank, p.Row.VesselName, Label(CrewRecordCodes.Of(p.Category)),
            CrewRecordExport.Label(CrewRecordCodes.Of(p.Facts.MedicalStatus)),
            p.Valid.ToString(CultureInfo.InvariantCulture), p.Certificates.Count.ToString(CultureInfo.InvariantCulture),
            CrewRecordExport.Date(p.Facts.NextExpiry), CrewRecordExport.Date(p.Row.NextReviewOn),
        ]));

    // The page's own words, in the app's one language: files are made on the server.
    public static string Label(string category) => category == "expiring-soon" ? "Compliant - Expiring Soon" : CrewRecordExport.Label(category);

    public static string Of(ComplianceInsightView insight)
    {
        static string Percent(decimal? value) => value is { } v ? string.Create(CultureInfo.InvariantCulture, $"{v:0.#}%") : "–";
        static string Crew(int? count) => count == 1 ? "1 crew member" : string.Create(CultureInfo.InvariantCulture, $"{count} crew members");
        var one = insight.Count == 1;
        return insight.Code switch
        {
            ComplianceInsightCodes.Overall when insight.ChangePoints is { } change =>
                string.Create(CultureInfo.InvariantCulture, $"Overall compliance is {Percent(insight.Percent)} ({change:+0.0;-0.0;0.0} points against the period before)."),
            ComplianceInsightCodes.Overall => $"Overall compliance is {Percent(insight.Percent)}.",
            ComplianceInsightCodes.Expiring => $"{Crew(insight.Count)} {(one ? "has" : "have")} a required certificate that expires within 30 days.",
            ComplianceInsightCodes.LowestVessel => $"{insight.Vessel} has the lowest compliance ({Percent(insight.Percent)}).",
            ComplianceInsightCodes.RenewExpiring => $"Renew the expiring certificates of {Crew(insight.Count)} first.",
            ComplianceInsightCodes.ResolveNonCompliant => $"Resolve the records of {Crew(insight.Count)} who {(one ? "is" : "are")} non-compliant.",
            ComplianceInsightCodes.CoordinateClinics => $"Follow up with the clinics: {Crew(insight.Count)} with a certificate at risk {(one ? "has" : "have")} an open medical request.",
            _ => throw new InvalidOperationException($"No text for {insight.Code}."),
        };
    }
}

public sealed class ComplianceReportService(
    ICrewRecordStore records,
    IComplianceStore store,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICompliancePdfWriter pdf,
    TimeProvider clock) : IComplianceReports
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    private sealed record BoardKey(int ClientId, DateOnly Today);

    public async Task<ComplianceAnswer<ComplianceReportView>> ReportAsync(ComplianceScope scope, CancellationToken cancellationToken)
    {
        var (board, filter, errors) = await ReadAsync(scope, cancellationToken);
        return filter is null ? new(null, errors) : new(board!.Report(filter));
    }

    public async Task<ComplianceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken)
    {
        var options = await records.FilterOptionsAsync(cancellationToken);
        return new ComplianceFilterOptionsView(options.Vessels, options.CertificateTypes, await store.ClinicsAsync(cancellationToken));
    }

    public async Task<ComplianceAnswer<AtRiskListView>> AtRiskAsync(ComplianceScope scope, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var paging = new FieldErrors();
        TrackingListQuery.CheckPage(page, paging);
        if (pageSize is < 1 or > MaxPageSize)
        {
            paging.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {MaxPageSize}.");
        }

        if (!paging.IsEmpty)
        {
            return new(null, paging.ToDictionary());
        }

        var (board, filter, errors) = await ReadAsync(scope, cancellationToken);
        if (filter is null)
        {
            return new(null, errors);
        }

        var rows = board!.AtRisk(filter);
        var (number, size) = (page ?? 1, pageSize ?? DefaultPageSize);
        return new(new AtRiskListView([.. rows.Skip((number - 1) * size).Take(size)], rows.Count, number, size));
    }

    public async Task<CrewComplianceView?> CrewAsync(int crewId, CancellationToken cancellationToken) => (await BoardAsync(cancellationToken)).Board.Crew(crewId);

    public async Task<CrewRecordFileAnswer> CsvAsync(ComplianceScope scope, CancellationToken cancellationToken)
    {
        var (board, filter, errors) = await ReadAsync(scope, cancellationToken);
        if (filter is null)
        {
            return new CrewRecordFileAnswer(null, errors);
        }

        var people = board!.Matching(filter);
        return people.Count > TrackingExport.MaxRows
            ? new CrewRecordFileAnswer(null, TooLarge: people.Count)
            : new CrewRecordFileAnswer(new CrewRecordFile(
                FileName(board.Report(filter).Today, "csv"), ComplianceFiles.Csv(people), [.. people.Select(p => p.Row.CrewId).Order()],
                string.Create(CultureInfo.InvariantCulture, $"compliance report, CSV{filter.Names()}: {people.Count} crew")));
    }

    public async Task<CrewRecordFileAnswer> PdfAsync(ComplianceScope scope, CancellationToken cancellationToken)
    {
        var (board, filter, errors) = await ReadAsync(scope, cancellationToken);
        if (filter is null)
        {
            return new CrewRecordFileAnswer(null, errors);
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var report = board!.Report(filter);
        var atRisk = board.AtRisk(filter);
        var shown = atRisk.Take(ComplianceFiles.PdfRows).ToList();
        var (company, user) = await store.NamesAsync(ClientId, currentUser.UserId!.Value, cancellationToken);
        var content = pdf.Write(new ComplianceDocument(
            company, user, TimeZoneInfo.ConvertTime(now, calendar.Zone), await FiltersAsync(filter, cancellationToken), report, shown, atRisk.Count));
        var crew = shown.Select(r => r.CrewId).Distinct().Order().ToList();
        return new CrewRecordFileAnswer(new CrewRecordFile(
            FileName(report.Today, "pdf"), content, crew, string.Create(CultureInfo.InvariantCulture, $"compliance report, PDF{filter.Names()}: {crew.Count} crew named")));
    }

    private async Task<IReadOnlyList<string>> FiltersAsync(ComplianceFilter filter, CancellationToken cancellationToken)
    {
        var options = await FilterOptionsAsync(cancellationToken);
        List<string> lines = [];
        if (filter.VesselId is not null || filter.NoVessel)
        {
            lines.Add($"Vessel: {(filter.NoVessel ? "No vessel" : options.Vessels.FirstOrDefault(v => v.Id == filter.VesselId)?.Name ?? "Unknown")}");
        }

        if (filter.TypeCode is { } type)
        {
            lines.Add($"Record type: {options.CertificateTypes.FirstOrDefault(t => t.Code == type)?.Name ?? "Unknown"}");
        }

        if (filter.ClinicId is { } clinic)
        {
            lines.Add($"Clinic: {options.Clinics.FirstOrDefault(c => c.Id == clinic)?.Name ?? "Unknown"}");
        }

        if (filter.Category is { } category)
        {
            lines.Add($"Compliance: {ComplianceFiles.Label(CrewRecordCodes.Of(category))}");
        }

        return lines;
    }

    private static string FileName(DateOnly today, string extension) => string.Create(CultureInfo.InvariantCulture, $"compliance-report-{today:yyyy-MM-dd}.{extension}");

    private int ClientId => currentClient.ClientId ?? throw new InvalidOperationException("The compliance report needs a client.");

    private async Task<(ComplianceBoard? Board, ComplianceFilter? Filter, IReadOnlyDictionary<string, string[]>? Errors)> ReadAsync(
        ComplianceScope scope, CancellationToken cancellationToken)
    {
        var today = (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());
        var errors = new FieldErrors();
        return ComplianceFilter.Create(scope, today, errors) is { } filter
            ? ((await BoardAsync(cancellationToken)).Board, filter, null)
            : (null, null, errors.ToDictionary());
    }

    /// <summary>Kept for a minute per company, like the hub's figures. The filters are applied to it afterwards.</summary>
    private async Task<BoardHolder> BoardAsync(CancellationToken cancellationToken)
    {
        var calendar = await calendars.GetAsync(cancellationToken);
        var today = calendar.DateOf(clock.GetUtcNow());
        return await cache.GetAsync(new BoardKey(ClientId, today), async () =>
        {
            var rows = (await records.ListAsync(new CrewRecordListQuery(new CrewRecordFilter(), CrewRecordSort.Name, false, 1, int.MaxValue), today, cancellationToken)).Rows;
            return new BoardHolder(new ComplianceBoard(
                rows, await records.TimelineAsync(cancellationToken), await store.ExtrasAsync(ClientId, cancellationToken), calendar, today));
        });
    }

    private sealed record BoardHolder(ComplianceBoard Board);
}
