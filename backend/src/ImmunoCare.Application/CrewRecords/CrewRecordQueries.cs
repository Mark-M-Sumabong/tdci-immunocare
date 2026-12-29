using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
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

    /// <summary>A tile: <c>valid-clearances</c>, <c>expiring-soon</c>, <c>pending-updates</c> or <c>fit-to-work</c>.</summary>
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
public sealed record CrewRecordFilter(
    string? Text = null,
    CrewMedicalStatus? Status = null,
    int? VesselId = null,
    string? CertificateType = null,
    ExpiryRange? Expiry = null,
    RecordCompliance? Compliance = null,
    CrewRecordPreset? Preset = null);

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
                expiry = new ExpiryRange(today, today.AddDays(int.Parse(input.ExpiryWithin!.Trim(), System.Globalization.CultureInfo.InvariantCulture)));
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

    private static T? Known<T>(string? value, string field, IReadOnlyDictionary<string, T> names, FieldErrors errors)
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
    bool UpdateRequested);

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

    /// <summary>Null for an unknown, inactive or other company's crew member.</summary>
    Task<CrewRecordRow?> FindAsync(int crewId, CancellationToken cancellationToken);

    Task<CrewCertificateFacts> CertificatesAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>The active and superseded entries, newest exam first. Clinical: only called with clinical access.</summary>
    Task<IReadOnlyList<RecordHistoryItemView>> HistoryAsync(int crewId, CancellationToken cancellationToken);

    /// <param name="viewerUserId">May cancel their own request.</param>
    Task<OpenRecordUpdateView?> OpenUpdateAsync(int crewId, int viewerUserId, bool canEdit, CancellationToken cancellationToken);

    /// <summary>The reasons, and the active users who can use the wizard.</summary>
    Task<RecordUpdateOptionsView> UpdateOptionsAsync(CancellationToken cancellationToken);
}

// ---- What the browser gets ----

/// <param name="Assignment"><c>onboard</c> or <c>joining</c>.</param>
public sealed record CrewVesselView(int Id, string Name, string Assignment);

/// <summary>One row: status level only.</summary>
/// <param name="Vessel">Null without a current assignment.</param>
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
    bool UpdateRequested)
{
    /// <summary>Someone without a profile has no record and lacks what everyone needs.</summary>
    private static readonly CrewRecordFacts NoFacts = new(CrewMedicalStatus.NoRecord, true, false, null, null, null, null);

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
            row.UpdateRequested);
    }
}

public sealed record CrewRecordListView(IReadOnlyList<CrewRecordRowView> Items, int Total, int Page, int PageSize);

public sealed record CertificateTypeOption(string Code, string Name);

public sealed record CrewRecordFilterOptionsView(IReadOnlyList<NamedReference> Vessels, IReadOnlyList<CertificateTypeOption> CertificateTypes);

/// <param name="Percent">Of all active crew, one decimal; null without crew.</param>
public sealed record CrewShareView(int Count, decimal? Percent)
{
    public static CrewShareView Of(int count, int crew) =>
        new(count, crew == 0 ? null : Math.Round(100m * count / crew, 1, MidpointRounding.AwayFromZero));
}

/// <summary>The tiles and the donut as they are today. TODO(B1): trends, renewal gap, certificate bars and insights.</summary>
public sealed record CrewRecordDashboardView(
    int TotalCrew,
    int WithRecord,
    CrewShareView ValidClearances,
    CrewShareView ExpiringSoon,
    CrewShareView PendingUpdates,
    CrewShareView FitToWork,
    CrewShareView Compliant,
    CrewShareView ActionRequired,
    CrewShareView NonCompliant,
    int TargetPercent);

/// <summary>The preview panel's data for one tab.</summary>
/// <param name="Clinical">Whether the viewer reads clinical fields.</param>
/// <param name="UpdateRequest">The open update request, if any.</param>
public sealed record CrewRecordPreviewView(
    CrewRecordRowView Crew,
    bool Clinical,
    OpenRecordUpdateView? UpdateRequest,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<CertificateLineView>? Certificates,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ClinicalTabView<RecordHistoryItemView>? History);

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

/// <summary>The preview's tabs. TODO(B1): Examinations and Attachments.</summary>
public enum CrewRecordTab
{
    Certificates,
    History,
}

/// <param name="View">Null with <paramref name="Errors"/>.</param>
public sealed record CrewRecordListAnswer(CrewRecordListView? View, IReadOnlyDictionary<string, string[]>? Errors = null);

public interface ICrewRecordQueries
{
    Task<CrewRecordListAnswer> ListAsync(CrewRecordListInput input, CancellationToken cancellationToken);

    Task<CrewRecordFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken);

    /// <summary>Kept for a minute per company.</summary>
    Task<CrewRecordDashboardView> DashboardAsync(CancellationToken cancellationToken);

    /// <summary>Null for a crew member the viewer's company doesn't have.</summary>
    Task<CrewRecordPreviewView?> PreviewAsync(int crewId, CrewRecordTab tab, CancellationToken cancellationToken);

    Task<RecordUpdateOptionsView> UpdateOptionsAsync(CancellationToken cancellationToken);
}

public sealed class CrewRecordQueryService(
    ICrewRecordStore store,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : ICrewRecordQueries
{
    private sealed record DashboardKey(int ClientId, DateOnly Today);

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

    public async Task<CrewRecordDashboardView> DashboardAsync(CancellationToken cancellationToken)
    {
        var today = await TodayAsync(cancellationToken);
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("The crew records need a client.");
        return await cache.GetAsync(new DashboardKey(clientId, today), async () =>
        {
            var counts = await store.CountsAsync(today, cancellationToken);
            CrewShareView Share(int count) => CrewShareView.Of(count, counts.Crew);
            return new CrewRecordDashboardView(
                counts.Crew,
                counts.WithRecord,
                Share(counts.ValidClearances),
                Share(counts.ExpiringSoon),
                Share(counts.PendingUpdates),
                Share(counts.FitToWork),
                Share(counts.Compliant),
                Share(counts.ActionRequired),
                Share(counts.NonCompliant),
                counts.TargetPercent);
        });
    }

    public async Task<CrewRecordPreviewView?> PreviewAsync(int crewId, CrewRecordTab tab, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || await store.FindAsync(crewId, cancellationToken) is not { } row)
        {
            return null;
        }

        var today = await TodayAsync(cancellationToken);
        var access = CrewRecordAccess.Of(permissions);
        IReadOnlyList<CertificateLineView>? certificates = null;
        ClinicalTabView<RecordHistoryItemView>? history = null;
        if (tab == CrewRecordTab.Certificates)
        {
            var facts = await store.CertificatesAsync(crewId, cancellationToken);
            certificates = CertificateLineView.For(CrewCompliance.Lines(facts.Certificates, facts.Requirements, today), facts.Types, access);
        }
        else
        {
            history = await ClinicalTabView<RecordHistoryItemView>.OfAsync(access, () => store.HistoryAsync(crewId, cancellationToken));
        }

        return new CrewRecordPreviewView(
            CrewRecordRowView.Of(row, today),
            access.Clinical,
            await store.OpenUpdateAsync(crewId, userId, permissions.Has(Permissions.CrewRecordsEdit), cancellationToken),
            certificates,
            history);
    }

    public Task<RecordUpdateOptionsView> UpdateOptionsAsync(CancellationToken cancellationToken) => store.UpdateOptionsAsync(cancellationToken);

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());
}
