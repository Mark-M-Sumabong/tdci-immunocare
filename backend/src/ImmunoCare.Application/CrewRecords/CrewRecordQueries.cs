using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// The hub's list, tiles and preview (crew-medical-records.md, section 4). Statuses are compared with today in the query;
// nothing here is stored. Clinical fields are only read with clinical access.

// ---- What is asked ----

/// <summary>The list's parameters as they arrive; everything is optional.</summary>
public sealed record CrewRecordListInput
{
    /// <summary>Crew ID, name, rank or vessel.</summary>
    public string? Q { get; init; }

    /// <summary><c>fit-to-work</c>, <c>fit-with-restrictions</c>, <c>unfit</c>, <c>pending-update</c> or <c>no-record</c>.</summary>
    public string? Status { get; init; }

    /// <summary>The id of the crew member's current vessel.</summary>
    public int? Vessel { get; init; }

    /// <summary>A certificate type's code: crew with a usable certificate of it.</summary>
    public string? CertificateType { get; init; }

    /// <summary><c>expired</c>, or within <c>30</c>, <c>60</c> or <c>90</c> days; of the chosen type, or of any.</summary>
    public string? ExpiryWithin { get; init; }

    /// <summary><c>compliant</c>, <c>action-required</c> or <c>non-compliant</c>.</summary>
    public string? Compliance { get; init; }

    /// <summary>A tile: <c>valid-clearances</c>, <c>expiring-soon</c>, <c>pending-updates</c> or <c>fit-to-work</c>; or <c>review-due</c>.</summary>
    public string? Preset { get; init; }

    /// <summary><c>name</c>, <c>crewId</c>, <c>rank</c>, <c>vessel</c>, <c>status</c>, <c>nextExpiry</c> or <c>compliance</c>; <c>-</c> first for descending.</summary>
    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public enum CrewRecordPreset
{
    ValidClearances,
    ExpiringSoon,
    PendingUpdates,
    FitToWork,

    /// <summary>The next review's date has come (E8).</summary>
    ReviewDue,
}

public enum CrewRecordSort
{
    Name,
    CrewId,
    Rank,
    Vessel,
    Status,
    NextExpiry,
    Compliance,
}

/// <param name="ExpiresFrom">Null for "expired": any day before <paramref name="ExpiresTo"/>.</param>
public sealed record ExpiryRange(DateOnly? ExpiresFrom, DateOnly ExpiresTo);

/// <summary>A checked question; the store limits it to the company's active crew.</summary>
/// <param name="CrewIds">An export's selected rows.</param>
public sealed record CrewRecordFilter(
    string? Text = null,
    CrewMedicalStatus? Status = null,
    int? VesselId = null,
    string? CertificateType = null,
    ExpiryRange? Expiry = null,
    RecordCompliance? Compliance = null,
    CrewRecordPreset? Preset = null,
    IReadOnlyList<int>? CrewIds = null);

public sealed record CrewRecordListQuery(CrewRecordFilter Filter, CrewRecordSort Sort, bool Descending, int Page, int PageSize)
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;

    private static readonly IReadOnlyDictionary<string, CrewMedicalStatus> Statuses =
        Enum.GetValues<CrewMedicalStatus>().ToDictionary(CrewRecordCodes.Of, s => s, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, RecordCompliance> Compliances =
        Enum.GetValues<RecordCompliance>().ToDictionary(CrewRecordCodes.Of, c => c, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, CrewRecordPreset> Presets = new Dictionary<string, CrewRecordPreset>(StringComparer.OrdinalIgnoreCase)
    {
        ["valid-clearances"] = CrewRecordPreset.ValidClearances,
        ["expiring-soon"] = CrewRecordPreset.ExpiringSoon,
        ["pending-updates"] = CrewRecordPreset.PendingUpdates,
        ["fit-to-work"] = CrewRecordPreset.FitToWork,
        ["review-due"] = CrewRecordPreset.ReviewDue,
    };

    private static readonly IReadOnlyDictionary<string, CrewRecordSort> Sorts = new Dictionary<string, CrewRecordSort>(StringComparer.OrdinalIgnoreCase)
    {
        ["name"] = CrewRecordSort.Name,
        ["crewId"] = CrewRecordSort.CrewId,
        ["rank"] = CrewRecordSort.Rank,
        ["vessel"] = CrewRecordSort.Vessel,
        ["status"] = CrewRecordSort.Status,
        ["nextExpiry"] = CrewRecordSort.NextExpiry,
        ["compliance"] = CrewRecordSort.Compliance,
    };

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    /// <param name="today">On the company's calendar.</param>
    public static CrewRecordListQuery? Create(CrewRecordListInput input, DateOnly today, FieldErrors errors)
    {
        var text = TrackingListQuery.Text(input.Q, "q", errors);
        var status = Known(input.Status, "status", Statuses, errors);
        var compliance = Known(input.Compliance, "compliance", Compliances, errors);
        var preset = Known(input.Preset, "preset", Presets, errors);
        var type = string.IsNullOrWhiteSpace(input.CertificateType) ? null : input.CertificateType.Trim().ToUpperInvariant();
        if (type?.Length > CrewCertificateType.CodeMaxLength)
        {
            errors.Add("certificateType", "This certificate type isn't known.");
        }

        ExpiryRange? expiry = null;
        switch (input.ExpiryWithin?.Trim())
        {
            case null or "":
                break;
            case "expired":
                expiry = new ExpiryRange(null, today.AddDays(-1));
                break;
            case "30" or "60" or "90":
                expiry = new ExpiryRange(today, today.AddDays(int.Parse(input.ExpiryWithin!.Trim(), CultureInfo.InvariantCulture)));
                break;
            default:
                errors.Add("expiryWithin", "Use expired, 30, 60 or 90.");
                break;
        }

        var sortName = input.Sort?.Trim() ?? "";
        var descending = sortName.StartsWith('-');
        var sort = Known(descending ? sortName[1..] : sortName, "sort", Sorts, errors) ?? CrewRecordSort.Name;
        TrackingListQuery.CheckPage(input.Page, errors);
        if (input.PageSize is < 1 or > MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {MaxPageSize}.");
        }

        return errors.IsEmpty
            ? new CrewRecordListQuery(
                new CrewRecordFilter(text, status, input.Vessel, type, expiry, compliance, preset),
                sort, descending, input.Page ?? 1, input.PageSize ?? DefaultPageSize)
            : null;
    }

    internal static T? Known<T>(string? value, string field, IReadOnlyDictionary<string, T> names, FieldErrors errors)
        where T : struct
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        if (names.TryGetValue(value.Trim(), out var found))
        {
            return found;
        }

        errors.Add(field, $"Use one of: {string.Join(", ", names.Keys)}.");
        return null;
    }
}

// ---- What the store answers ----

/// <param name="Facts">Null when the crew member has no profile yet, which reads as having no record.</param>
/// <param name="UpdateRequested">Somebody asked for an update, and it is open.</param>
/// <param name="UpdatePending">A record update waits for approval.</param>
public sealed record CrewRecordRow(
    int CrewId,
    string EmployeeNumber,
    string FamilyName,
    string GivenName,
    string Rank,
    int? VesselId,
    string? VesselName,
    DeploymentStatus? Assignment,
    CrewRecordFacts? Facts,
    bool UpdateRequested,
    bool UpdatePending = false,
    DateOnly? NextReviewOn = null);

public sealed record CrewRecordPage(IReadOnlyList<CrewRecordRow> Rows, int Total);

/// <summary>Everything counts active crew of the company.</summary>
public sealed record CrewRecordCounts(
    int Crew,
    int WithRecord,
    int ValidClearances,
    int ExpiringSoon,
    int PendingUpdates,
    int FitToWork,
    int Compliant,
    int ActionRequired,
    int NonCompliant,
    int TargetPercent);

/// <param name="Certificates">Those in use.</param>
/// <param name="Requirements">What the crew member needs, by the matrix.</param>
public sealed record CrewCertificateFacts(
    IReadOnlyList<CrewCertificate> Certificates, IReadOnlyList<ResolvedRequirement> Requirements, IReadOnlyList<CrewCertificateType> Types);

/// <summary>The hub's reads (Infrastructure). Every query is limited to the session's company and its active crew.</summary>
public interface ICrewRecordStore
{
    Task<CrewRecordPage> ListAsync(CrewRecordListQuery query, DateOnly today, CancellationToken cancellationToken);

    Task<CrewRecordFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken);

    Task<CrewRecordCounts> CountsAsync(DateOnly today, CancellationToken cancellationToken);

    /// <summary>What the trends, bars and renewal gap are worked out from.</summary>
    Task<CrewTimelineData> TimelineAsync(CancellationToken cancellationToken);

    /// <summary>The query's first <paramref name="limit"/> rows, whatever its page, with their certificates in use.</summary>
    Task<CrewRecordExportData> ExportAsync(CrewRecordListQuery query, int limit, DateOnly today, CancellationToken cancellationToken);

    /// <summary>Null for an unknown, inactive or other company's crew member.</summary>
    Task<CrewRecordRow?> FindAsync(int crewId, CancellationToken cancellationToken);

    Task<CrewCertificateFacts> CertificatesAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>The active and superseded entries, newest exam first. Clinical: only called with clinical access.</summary>
    Task<IReadOnlyList<RecordHistoryItemView>> HistoryAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>The active examinations, newest first, with their tests. Clinical: only called with clinical access.</summary>
    Task<IReadOnlyList<RecordExaminationView>> ExaminationsAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>The record's files, newest first. Clinical: only called with clinical access.</summary>
    Task<IReadOnlyList<RecordFileView>> FilesAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>Where a file of the record is kept; null when there is none, or it was removed.</summary>
    Task<StoredRecordFile?> StoredFileAsync(int crewId, RecordFileSource source, int id, CancellationToken cancellationToken);

    /// <param name="viewerUserId">May cancel their own request.</param>
    Task<OpenRecordUpdateView?> OpenUpdateAsync(int crewId, int viewerUserId, bool canEdit, CancellationToken cancellationToken);

    /// <summary>When the crew member's record is next reviewed; null when none was ever set.</summary>
    Task<CrewMedicalReview?> ReviewAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>The reasons, and the active users who can use the wizard.</summary>
    Task<RecordUpdateOptionsView> UpdateOptionsAsync(CancellationToken cancellationToken);
}

// ---- What the browser gets ----

/// <param name="Assignment"><c>onboard</c> or <c>joining</c>.</param>
public sealed record CrewVesselView(int Id, string Name, string Assignment);

/// <summary>One row: status level only.</summary>
/// <param name="Vessel">Null without a current assignment.</param>
/// <param name="UpdatePending">A record update waits for approval.</param>
/// <param name="ReviewDue">The next review's date has come. It changes neither compliance nor readiness.</param>
public sealed record CrewRecordRowView(
    int CrewId,
    string EmployeeNumber,
    string Name,
    string Rank,
    CrewVesselView? Vessel,
    string MedicalStatus,
    DateOnly? NextExpiry,
    string Compliance,
    string Readiness,
    bool UpdateRequested,
    bool UpdatePending,
    bool ReviewDue)
{
    /// <summary>Someone without a profile has no record and lacks what everyone needs.</summary>
    internal static readonly CrewRecordFacts NoFacts = new(CrewMedicalStatus.NoRecord, true, false, null, null, null, null);

    public static CrewRecordRowView Of(CrewRecordRow row, DateOnly today)
    {
        var facts = row.Facts ?? NoFacts;
        return new CrewRecordRowView(
            row.CrewId,
            row.EmployeeNumber,
            $"{row.FamilyName.Trim()}, {row.GivenName.Trim()}",
            row.Rank,
            row.VesselId is { } vesselId ? new CrewVesselView(vesselId, row.VesselName ?? "", CrewAssignments.Of(row.Assignment)) : null,
            CrewRecordCodes.Of(facts.MedicalStatus),
            facts.NextExpiry,
            CrewRecordCodes.Of(CrewCompliance.ComplianceOf(facts, today)),
            CrewRecordCodes.Of(CrewCompliance.ReadinessOf(facts, today)),
            row.UpdateRequested,
            row.UpdatePending,
            CrewMedicalReview.IsDue(row.NextReviewOn, today));
    }
}

public sealed record CrewRecordListView(IReadOnlyList<CrewRecordRowView> Items, int Total, int Page, int PageSize);

public sealed record CertificateTypeOption(string Code, string Name);

public sealed record CrewRecordFilterOptionsView(IReadOnlyList<NamedReference> Vessels, IReadOnlyList<CertificateTypeOption> CertificateTypes);

/// <summary>The preview panel's data for one tab.</summary>
/// <param name="Clinical">Whether the viewer reads clinical fields.</param>
/// <param name="UpdateRequest">The open update request, if any.</param>
/// <param name="NextReview">Null when none was ever set.</param>
public sealed record CrewRecordPreviewView(
    CrewRecordRowView Crew,
    bool Clinical,
    OpenRecordUpdateView? UpdateRequest,
    NextReviewView? NextReview,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CertificateLineView>? Certificates,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClinicalTabView<RecordHistoryItemView>? History,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClinicalTabView<RecordExaminationView>? Examinations,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClinicalTabView<RecordFileView>? Attachments);

/// <summary>One active examination. Clinical in full.</summary>
/// <param name="Tests">Only when it came from, or is linked to, a medical request.</param>
public sealed record RecordExaminationView(
    int EntryId,
    string RecordNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordPurpose>))] RecordPurpose Purpose,
    string? PurposeOtherText,
    DateOnly ExamDate,
    string? Provider,
    [property: JsonConverter(typeof(JsonStringEnumConverter<FitnessOutcome>))] FitnessOutcome Outcome,
    int? MedicalRequestId,
    IReadOnlyList<RecordTestView> Tests);

/// <param name="ResultName">The coded result's name; null when none was recorded.</param>
public sealed record RecordTestView(
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ProcedureKind>))] ProcedureKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ProcedureStatus>))] ProcedureStatus Status,
    string? ResultName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ResultStatus>))] ResultStatus? Result);

public enum RecordFileSource
{
    /// <summary>Uploaded to the record: <c>/files/{id}/content</c>.</summary>
    Record,

    /// <summary>A certificate's, also when it belongs to a medical request: <c>/certificates/{id}/content</c>.</summary>
    Certificate,
}

/// <summary>One file of the Attachments tab. Clinical in full; the name is never logged.</summary>
/// <param name="Id">The file's id, or the certificate's: <paramref name="Source"/> tells which address opens it.</param>
/// <param name="Coverage">The coverage item it documents; null for a certificate.</param>
public sealed record RecordFileView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordFileSource>))] RecordFileSource Source,
    int Id,
    string RecordNumber,
    string DocumentTypeName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordCoverage>))] RecordCoverage? Coverage,
    string FileName,
    string ContentType,
    long SizeBytes,
    int? MedicalRequestId,
    DateTimeOffset UploadedAt);

/// <summary>Never leaves the server: the key is only used to open the file.</summary>
public sealed record StoredRecordFile(string StorageKey, string FileName, string ContentType);

public sealed record RecordFileContent(string FileName, string ContentType, Func<CancellationToken, Task<Stream?>> OpenAsync);

/// <summary>Generate Medical Summary: the print view's data. The history and examinations need clinical access.</summary>
public sealed record CrewMedicalSummaryView(
    DateTimeOffset GeneratedAt,
    CrewRecordRowView Crew,
    bool Clinical,
    IReadOnlyList<CertificateLineView> Certificates,
    ClinicalTabView<RecordHistoryItemView> History,
    ClinicalTabView<RecordExaminationView> Examinations);

/// <param name="CanCancel">The viewer asked for it, or can edit records.</param>
public sealed record OpenRecordUpdateView(
    int Id, uint Version, string ReasonCode, string ReasonName, DateOnly? DueDate, string AssigneeName, string RequestedByName, DateTimeOffset RequestedAt, bool CanCancel);

public sealed record RecordUpdateOptionsView(IReadOnlyList<RecordUpdateReasonView> Reasons, IReadOnlyList<NamedReference> Assignees);

public sealed record RecordUpdateReasonView(string Code, string Name);

/// <summary>One entry of the Medical History tab. Clinical in full.</summary>
/// <param name="Provider">The clinic, or the external provider.</param>
/// <param name="MedicalRequestId">The finalized request it came from or is linked to.</param>
/// <param name="SupersededBy">The record number that took its place.</param>
public sealed record RecordHistoryItemView(
    int EntryId,
    string RecordNumber,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordEntryKind>))] RecordEntryKind Kind,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordEntrySource>))] RecordEntrySource Source,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordEntryStatus>))] RecordEntryStatus Status,
    [property: JsonConverter(typeof(JsonStringEnumConverter<RecordPurpose>))] RecordPurpose? Purpose,
    string? PurposeOtherText,
    DateOnly? ExamDate,
    string? Provider,
    string? PhysicianName,
    string? PhysicianLicense,
    [property: JsonConverter(typeof(JsonStringEnumConverter<FitnessOutcome>))] FitnessOutcome? Outcome,
    string? RestrictionSummary,
    string? Notes,
    string? ReviewNotes,
    int? MedicalRequestId,
    string? SupersededBy,
    DateTimeOffset CreatedAt,
    string? CreatedByName);

// ---- The service ----

/// <summary>The preview's tabs. All but Certificates are clinical.</summary>
public enum CrewRecordTab
{
    Certificates,
    History,
    Examinations,
    Attachments,
}

/// <param name="View">Null with <paramref name="Errors"/>.</param>
public sealed record CrewRecordDashboardAnswer(CrewRecordDashboardView? View, IReadOnlyDictionary<string, string[]>? Errors = null);

/// <param name="View">Null with <paramref name="Errors"/>.</param>
public sealed record CrewRecordListAnswer(CrewRecordListView? View, IReadOnlyDictionary<string, string[]>? Errors = null);

public interface ICrewRecordQueries
{
    Task<CrewRecordListAnswer> ListAsync(CrewRecordListInput input, CancellationToken cancellationToken);

    Task<CrewRecordFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken);

    /// <summary>Kept for a minute per company and range. Without days, the last 30.</summary>
    Task<CrewRecordDashboardAnswer> DashboardAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken);

    /// <summary>Null for a crew member the viewer's company doesn't have.</summary>
    Task<CrewRecordPreviewView?> PreviewAsync(int crewId, CrewRecordTab tab, CancellationToken cancellationToken);

    Task<RecordUpdateOptionsView> UpdateOptionsAsync(CancellationToken cancellationToken);

    /// <summary>A file of the record; the caller has checked clinical access. Null for one the viewer's company doesn't have.</summary>
    Task<RecordFileContent?> FileAsync(int crewId, RecordFileSource source, int id, CancellationToken cancellationToken);

    /// <param name="ids"><c>1,2,3</c>: the selected crew members instead of the filters; null for the filters.</param>
    Task<CrewRecordFileAnswer> ExportAsync(CrewRecordListInput input, string? ids, CancellationToken cancellationToken);

    Task<CrewRecordFileAnswer> ComplianceReportAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken);

    /// <summary>Null for a crew member the viewer's company doesn't have.</summary>
    Task<CrewMedicalSummaryView?> SummaryAsync(int crewId, CancellationToken cancellationToken);
}

public sealed class CrewRecordQueryService(
    ICrewRecordStore store,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    IFileStorage storage,
    TimeProvider clock) : ICrewRecordQueries
{
    private sealed record DashboardKey(int ClientId, DateOnly Today, DateOnly From, DateOnly To);

    public async Task<CrewRecordListAnswer> ListAsync(CrewRecordListInput input, CancellationToken cancellationToken)
    {
        var today = await TodayAsync(cancellationToken);
        var errors = new FieldErrors();
        if (CrewRecordListQuery.Create(input, today, errors) is not { } query)
        {
            return new CrewRecordListAnswer(null, errors.ToDictionary());
        }

        var page = await store.ListAsync(query, today, cancellationToken);
        return new CrewRecordListAnswer(new CrewRecordListView([.. page.Rows.Select(r => CrewRecordRowView.Of(r, today))], page.Total, query.Page, query.PageSize));
    }

    public Task<CrewRecordFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken) => store.FilterOptionsAsync(cancellationToken);

    public async Task<CrewRecordDashboardAnswer> DashboardAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var calendar = await calendars.GetAsync(cancellationToken);
        var today = calendar.DateOf(clock.GetUtcNow());
        var errors = new FieldErrors();
        if (CrewRecordDashboard.Range(from, to, today, errors) is not { } range)
        {
            return new CrewRecordDashboardAnswer(null, errors.ToDictionary());
        }

        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("The crew records need a client.");
        return new CrewRecordDashboardAnswer(await cache.GetAsync(new DashboardKey(clientId, today, range.From, range.To), async () =>
            CrewRecordDashboard.Build(
                await store.CountsAsync(today, cancellationToken),
                new CrewRecordTimeline(await store.TimelineAsync(cancellationToken), calendar),
                range,
                today)));
    }

    public async Task<CrewRecordPreviewView?> PreviewAsync(int crewId, CrewRecordTab tab, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || await store.FindAsync(crewId, cancellationToken) is not { } row)
        {
            return null;
        }

        var today = await TodayAsync(cancellationToken);
        var access = CrewRecordAccess.Of(permissions);
        return new CrewRecordPreviewView(
            CrewRecordRowView.Of(row, today),
            access.Clinical,
            await store.OpenUpdateAsync(crewId, userId, permissions.Has(Permissions.CrewRecordsEdit), cancellationToken),
            await store.ReviewAsync(crewId, cancellationToken) is { } review ? NextReviewView.Of(review, today) : null,
            tab == CrewRecordTab.Certificates ? await CertificatesAsync(crewId, access, today, cancellationToken) : null,
            tab == CrewRecordTab.History ? await HistoryAsync(crewId, access, cancellationToken) : null,
            tab == CrewRecordTab.Examinations ? await ExaminationsAsync(crewId, access, cancellationToken) : null,
            tab == CrewRecordTab.Attachments
                ? await ClinicalTabView<RecordFileView>.OfAsync(access, () => store.FilesAsync(crewId, cancellationToken))
                : null);
    }

    private async Task<IReadOnlyList<CertificateLineView>> CertificatesAsync(int crewId, CrewRecordAccess access, DateOnly today, CancellationToken cancellationToken)
    {
        var facts = await store.CertificatesAsync(crewId, cancellationToken);
        return CertificateLineView.For(CrewCompliance.Lines(facts.Certificates, facts.Requirements, today), facts.Types, access);
    }

    private Task<ClinicalTabView<RecordHistoryItemView>> HistoryAsync(int crewId, CrewRecordAccess access, CancellationToken cancellationToken) =>
        ClinicalTabView<RecordHistoryItemView>.OfAsync(access, () => store.HistoryAsync(crewId, cancellationToken));

    private Task<ClinicalTabView<RecordExaminationView>> ExaminationsAsync(int crewId, CrewRecordAccess access, CancellationToken cancellationToken) =>
        ClinicalTabView<RecordExaminationView>.OfAsync(access, () => store.ExaminationsAsync(crewId, cancellationToken));

    public async Task<RecordFileContent?> FileAsync(int crewId, RecordFileSource source, int id, CancellationToken cancellationToken)
    {
        if (!CrewRecordAccess.Of(permissions).Clinical
            || await store.FindAsync(crewId, cancellationToken) is null
            || await store.StoredFileAsync(crewId, source, id, cancellationToken) is not { } file)
        {
            return null;
        }

        return new RecordFileContent(file.FileName, file.ContentType, token => storage.OpenReadAsync(file.StorageKey, token));
    }

    public async Task<CrewRecordFileAnswer> ExportAsync(CrewRecordListInput input, string? ids, CancellationToken cancellationToken)
    {
        var today = await TodayAsync(cancellationToken);
        var errors = new FieldErrors();
        var selected = TrackingExport.ParseIds(ids, CrewIdsMessage, errors);
        if (selected is not null
            && (input.Vessel is not null
                || new[] { input.Q, input.Status, input.CertificateType, input.ExpiryWithin, input.Compliance, input.Preset }.Any(v => !string.IsNullOrWhiteSpace(v))))
        {
            errors.Add("ids", "Use selected crew or filters, not both.");
        }

        if (CrewRecordListQuery.Create(input with { Page = null, PageSize = null }, today, errors) is not { } query || !errors.IsEmpty)
        {
            return new CrewRecordFileAnswer(null, errors.ToDictionary());
        }

        query = query with { Filter = query.Filter with { CrewIds = selected } };
        var total = (await store.ListAsync(query with { PageSize = 1 }, today, cancellationToken)).Total;
        if (total > TrackingExport.MaxRows)
        {
            return new CrewRecordFileAnswer(null, TooLarge: total);
        }

        var data = await store.ExportAsync(query, TrackingExport.MaxRows, today, cancellationToken);
        return new CrewRecordFileAnswer(new CrewRecordFile(
            string.Create(CultureInfo.InvariantCulture, $"crew-medical-records-{today:yyyy-MM-dd}.csv"),
            CrewRecordExport.Write(data, today),
            [.. data.Rows.Select(r => r.CrewId).Order()],
            CrewRecordExport.Detail(query.Filter, data.Rows.Count)));
    }

    private const string CrewIdsMessage = "Choose between 1 and 200 crew members.";

    public async Task<CrewRecordFileAnswer> ComplianceReportAsync(DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        var answer = await DashboardAsync(from, to, cancellationToken);
        if (answer.View is not { } view)
        {
            return new CrewRecordFileAnswer(null, answer.Errors);
        }

        var period = string.Create(CultureInfo.InvariantCulture, $"{view.From:yyyy-MM-dd} to {view.To:yyyy-MM-dd}");
        return new CrewRecordFileAnswer(new CrewRecordFile(
            $"medical-record-compliance-{period.Replace(' ', '-')}.csv", ComplianceReport.Write(view), [], $"compliance report, {period}"));
    }

    public async Task<CrewMedicalSummaryView?> SummaryAsync(int crewId, CancellationToken cancellationToken)
    {
        if (await store.FindAsync(crewId, cancellationToken) is not { } row)
        {
            return null;
        }

        var today = await TodayAsync(cancellationToken);
        var access = CrewRecordAccess.Of(permissions);
        return new CrewMedicalSummaryView(
            clock.GetUtcNow(),
            CrewRecordRowView.Of(row, today),
            access.Clinical,
            await CertificatesAsync(crewId, access, today, cancellationToken),
            await HistoryAsync(crewId, access, cancellationToken),
            await ExaminationsAsync(crewId, access, cancellationToken));
    }

    public Task<RecordUpdateOptionsView> UpdateOptionsAsync(CancellationToken cancellationToken) => store.UpdateOptionsAsync(cancellationToken);

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());
}
