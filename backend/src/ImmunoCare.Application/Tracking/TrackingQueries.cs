using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Tracking;

// The hub's list, tiles and Quick Track, and "Track Another Request"'s search (medical-request-tracking.md, section 4.1).
// The answers carry names and statuses, never an outcome, a cost or a document's name.

// ---- What is asked ----

/// <summary>The list's parameters as they arrive; everything is optional.</summary>
public sealed record TrackingListInput
{
    /// <summary><c>my</c> (default), <c>team</c>, <c>all</c> or <c>accessible</c>.</summary>
    public string? Scope { get; init; }

    /// <summary>The hub's search box: request ID, crew ID, crew name, clinic and service type.</summary>
    public string? Q { get; init; }

    /// <summary>A purpose's id.</summary>
    public int? ServiceType { get; init; }

    public int? ClinicId { get; init; }

    public int? CrewId { get; init; }

    /// <summary>A status name, or <c>in-progress</c>, <c>with-issues</c> or <c>closed</c>.</summary>
    public string? Status { get; init; }

    /// <summary>A Quick Track preset, instead of a status.</summary>
    public string? Preset { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    /// <summary><c>crew</c> or <c>clinic</c>.</summary>
    public string? GroupBy { get; init; }

    /// <summary><c>requested</c>, <c>appointment</c>, <c>crew</c>, <c>status</c> or <c>target</c>; <c>-</c> first for descending.</summary>
    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <summary>The search's own parameters, beside the list's filters.</summary>
public sealed record TrackingSearchInput
{
    /// <summary><c>requestId</c>, <c>crewId</c>, <c>crewName</c> or <c>clinicRef</c>, with <see cref="Value"/>.</summary>
    public string? By { get; init; }

    public string? Value { get; init; }

    /// <summary>"Include My Requests Only".</summary>
    public bool? Mine { get; init; }

    /// <summary>One crew member, chosen by name; <c>by=crewId</c> also finds the numbers that start the same.</summary>
    public int? CrewId { get; init; }

    public int? ServiceType { get; init; }

    public int? ClinicId { get; init; }

    public string? Status { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    public int? Page { get; init; }
}

public enum TrackingSort
{
    Requested,
    Appointment,
    Crew,
    Status,
    Target,
}

public enum TrackingGroup
{
    Crew,
    Clinic,
}

public enum TrackingSearchBy
{
    RequestId,
    CrewId,
    CrewName,
    ClinicRef,
}

public sealed record TrackingSearchTerm(TrackingSearchBy By, string Value);

/// <summary>Which of the scope's requests, checked. The store applies the scope to every query itself.</summary>
/// <param name="Stages">Null for every submitted status.</param>
/// <param name="From">The first submission day, on the company's calendar.</param>
/// <param name="Ids">Only these, for what the C# rules decide (With Issues, Ready for Deployment); still limited to the scope.</param>
public sealed record TrackingFilter(
    RequestScope Scope,
    string? Text = null,
    TrackingSearchTerm? Search = null,
    int? ServiceTypeId = null,
    int? ClinicId = null,
    int? CrewId = null,
    IReadOnlyList<MedicalRequestStage>? Stages = null,
    DateOnly? From = null,
    DateOnly? To = null,
    IReadOnlyCollection<int>? Ids = null);

/// <summary>A checked list question.</summary>
/// <param name="WithIssues">Only requests with an issue.</param>
/// <param name="ReadyForDeployment">Only those of the preset; the viewer was checked for the outcome.</param>
public sealed record TrackingListQuery(
    TrackingFilter Filter,
    bool WithIssues,
    bool ReadyForDeployment,
    TrackingGroup? GroupBy,
    TrackingSort Sort,
    bool Descending,
    int Page,
    int PageSize)
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;
    public const string InProgressStatus = "in-progress";
    public const string WithIssuesStatus = "with-issues";
    public const string ClosedStatus = "closed";
    public const string StatusMessage = "The status must be a request status, in-progress, with-issues or closed.";
    public const string ScopeMessage = "The scope must be my, team, all or accessible.";

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    /// <param name="canSeeOutcome">Without it, Ready for Deployment is unknown, like any other wrong name.</param>
    /// <param name="today">On the company's calendar.</param>
    public static TrackingListQuery? Create(TrackingListInput input, bool canSeeOutcome, DateOnly today, FieldErrors errors)
    {
        var scope = ParseScope(input.Scope, RequestScope.My, errors);
        var (stages, withIssues) = ParseStatus(input.Status, errors);
        QuickTrackPreset? preset = null;
        if (!string.IsNullOrWhiteSpace(input.Preset))
        {
            preset = QuickTrackPresets.Find(input.Preset.Trim(), canSeeOutcome);
            if (preset is null)
            {
                errors.Add("preset", "This preset isn't available.");
            }
            else if (!string.IsNullOrWhiteSpace(input.Status))
            {
                errors.Add("preset", "Use a preset or a status, not both.");
            }
        }

        TrackingGroup? groupBy = null;
        if (!string.IsNullOrWhiteSpace(input.GroupBy))
        {
            if (TryParse(input.GroupBy, out TrackingGroup group))
            {
                groupBy = group;
            }
            else
            {
                errors.Add("groupBy", "Group by crew or clinic.");
            }
        }

        var sort = TrackingSort.Requested;
        var descending = true;
        if (!string.IsNullOrWhiteSpace(input.Sort))
        {
            var name = input.Sort.Trim();
            descending = name.StartsWith('-');
            if (groupBy is not null)
            {
                errors.Add("sort", "Groups are listed by name.");
            }
            else if (!TryParse(descending ? name[1..] : name, out sort))
            {
                errors.Add("sort", "The sort must be requested, appointment, crew, status or target.");
            }
        }

        CheckDates(input.From, input.To, errors);
        CheckPage(input.Page, errors);
        if (input.PageSize is < 1 or > MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {MaxPageSize}.");
        }

        var text = Text(input.Q, "q", errors);
        if (!errors.IsEmpty)
        {
            return null;
        }

        var from = preset?.SubmittedFrom(today) is { } first && (input.From is null || first > input.From) ? first : input.From;
        return new TrackingListQuery(
            new TrackingFilter(
                preset?.Scope ?? scope, text, null, input.ServiceType, input.ClinicId, input.CrewId, preset is null ? stages : preset.Stages, from, input.To),
            withIssues,
            preset?.ReadyForDeployment == true,
            groupBy,
            sort,
            descending,
            input.Page ?? 1,
            input.PageSize ?? DefaultPageSize);
    }

    /// <summary>The same for a search: everything the viewer can open, or only their own.</summary>
    public static TrackingListQuery? Create(TrackingSearchInput input, FieldErrors errors)
    {
        var (stages, withIssues) = ParseStatus(input.Status, errors);
        CheckDates(input.From, input.To, errors);
        CheckPage(input.Page, errors);
        TrackingSearchTerm? term = null;
        var hasBy = !string.IsNullOrWhiteSpace(input.By);
        var value = Text(input.Value, "value", errors);
        if (hasBy)
        {
            if (!TryParse(input.By!, out TrackingSearchBy by))
            {
                errors.Add("by", "Search by requestId, crewId, crewName or clinicRef.");
            }
            else if (value is not null)
            {
                term = new TrackingSearchTerm(by, value);
            }
            else if (!errors.Has("value"))
            {
                errors.Add("value", "Enter what to search for.");
            }
        }
        else if (value is not null)
        {
            errors.Add("by", "Choose what to search by.");
        }
        else if (string.IsNullOrWhiteSpace(input.Status) && input is { CrewId: null, ServiceType: null, ClinicId: null, From: null, To: null } && input.Mine != true && errors.IsEmpty)
        {
            errors.Add("value", "Enter what to search for, or choose a filter.");
        }

        return errors.IsEmpty
            ? new TrackingListQuery(
                new TrackingFilter(
                    input.Mine == true ? RequestScope.My : RequestScope.Accessible, null, term, input.ServiceType, input.ClinicId, input.CrewId, stages, input.From, input.To),
                withIssues,
                ReadyForDeployment: false,
                GroupBy: null,
                TrackingSort.Requested,
                Descending: true,
                input.Page ?? 1,
                DefaultPageSize)
            : null;
    }

    public static RequestScope ParseScope(string? value, RequestScope fallback, FieldErrors errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return fallback;
        }

        if (!TryParse(value, out RequestScope scope))
        {
            errors.Add("scope", ScopeMessage);
        }

        return scope;
    }

    private static (IReadOnlyList<MedicalRequestStage>? Stages, bool WithIssues) ParseStatus(string? value, FieldErrors errors)
    {
        switch (value?.Trim())
        {
            case null or "":
                return (null, false);
            case InProgressStatus:
                return (RequestStatusGroups.InProgress, false);
            case WithIssuesStatus:
                return (RequestStatusGroups.Open, true);
            case ClosedStatus:
                return (RequestStatusGroups.Closed, false);
            case { } name when TryParse(name, out MedicalRequestStage stage) && stage != MedicalRequestStage.Draft:
                return ([stage], false);
            default:
                errors.Add("status", StatusMessage);
                return (null, false);
        }
    }

    internal static string? Text(string? value, string field, FieldErrors errors)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (text?.Length < RequestListQuery.MinSearchLength)
        {
            errors.Add(field, $"Enter at least {RequestListQuery.MinSearchLength} characters.");
        }
        else if (text?.Length > RequestListQuery.MaxSearchLength)
        {
            errors.Add(field, MedicalRequestDraftValidator.TooLong(RequestListQuery.MaxSearchLength));
        }

        return text;
    }

    internal static void CheckDates(DateOnly? from, DateOnly? to, FieldErrors errors)
    {
        // The first and last years leave no room for the time zone and the day after.
        if (from is { Year: < 1900 or > 9000 })
        {
            errors.Add("from", "Choose another date.");
        }

        if (to is { Year: < 1900 or > 9000 })
        {
            errors.Add("to", "Choose another date.");
        }

        if (from > to)
        {
            errors.Add("from", "The start date can't be after the end date.");
        }
    }

    internal static void CheckPage(int? page, FieldErrors errors)
    {
        // The upper limit keeps page × size a valid offset.
        if (page is < 1 or > 1_000_000)
        {
            errors.Add(MedicalRequestFields.Page, "The page must be 1 or more.");
        }
    }

    // Names only: Enum.TryParse would also accept numbers ("1").
    internal static bool TryParse<T>(string value, out T result) where T : struct, Enum
    {
        var name = Enum.GetNames<T>().FirstOrDefault(n => string.Equals(n, value.Trim(), StringComparison.OrdinalIgnoreCase));
        result = name is null ? default : Enum.Parse<T>(name);
        return name is not null;
    }
}

// ---- What is answered ----

public sealed record TrackingCrewView(int Id, string Name, string Code);

/// <param name="AppointmentTime"><c>HH:mm</c> on the clinic's clock.</param>
public sealed record TrackingClinicView(int? Id, string? Name, DateOnly? AppointmentDate, string? AppointmentTime);

public sealed record TrackingProgressView(int Completed, int Total, int Percent);

/// <param name="Clinic">Null without a clinic.</param>
/// <param name="Assignee">The responsible person now; null without one.</param>
/// <param name="Issues"><see cref="RequestIssueCodes"/>, the browser's text keys.</param>
public sealed record TrackingItemView(
    int Id,
    string RequestNumber,
    TrackingCrewView Crew,
    NamedReference ServiceType,
    TrackingClinicView? Clinic,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    TrackingProgressView Progress,
    NamedReference? Assignee,
    DateTimeOffset? RequestedAt,
    IReadOnlyList<string> Issues);

/// <summary>One crew member's or one clinic's requests.</summary>
/// <param name="Key">The crew member's or clinic's id, for the list's filter.</param>
/// <param name="Code">The crew ID; null for a clinic.</param>
/// <param name="InProgress">As the In Progress tile.</param>
public sealed record TrackingGroupView(int Key, string Name, string? Code, int Total, int InProgress, int Completed, int WithIssues);

/// <summary>A page of the list: <see cref="Items"/>, or <see cref="Groups"/> with <c>groupBy</c>.</summary>
/// <param name="Total">Every match, not only this page's.</param>
public sealed record TrackingListView(IReadOnlyList<TrackingItemView> Items, IReadOnlyList<TrackingGroupView>? Groups, int Total, int Page, int PageSize);

/// <summary>What the hub's Service Type and Clinic filters offer: those of the requests the viewer can open, by name.</summary>
public sealed record TrackingFilterOptionsView(IReadOnlyList<NamedReference> ServiceTypes, IReadOnlyList<NamedReference> Clinics);

/// <param name="Name">The step's name in the request's own process.</param>
/// <param name="At">When it was reached; null until then.</param>
/// <param name="ExpectedOn">The appointment, for an examination that hasn't started.</param>
public sealed record TrackingStepView(string Key, string Name, MilestoneState State, DateTimeOffset? At, DateOnly? ExpectedOn);

/// <summary>What the search adds when it finds exactly one request.</summary>
public sealed record TrackingMatchView(string Position, string? VesselName, string RequestingUnit, IReadOnlyList<TrackingStepView> Steps);

public sealed record TrackingSearchView(IReadOnlyList<TrackingItemView> Items, int Total, int Page, int PageSize, TrackingMatchView? Match);

public sealed record QuickTrackPresetView(string Key, int Count);

public sealed record QuickTrackView(IReadOnlyList<QuickTrackPresetView> Presets, DateTimeOffset CalculatedAt);

/// <summary>A query's answer: the view, or why there is none.</summary>
/// <param name="MissingPermission">The scope needs it: 403, and a refusal in the access log.</param>
public sealed record TrackingAnswer<T>(T? View, IReadOnlyDictionary<string, string[]>? Errors = null, string? MissingPermission = null)
    where T : class
{
    public static readonly TrackingAnswer<T> SignedOut = new((T?)null);

    public static TrackingAnswer<T> Invalid(FieldErrors errors) => new(null, errors.ToDictionary());

    public static TrackingAnswer<T> Refused(string permission) => new(null, MissingPermission: permission);
}

// ---- The store ----

/// <summary>A row as the store reads it.</summary>
public sealed record TrackingRow(
    int Id,
    string RequestNumber,
    MedicalRequestStage Stage,
    int CrewMemberId,
    string CrewFamilyName,
    string CrewGivenName,
    string CrewEmployeeNumber,
    int PurposeId,
    string PurposeName,
    int? ClinicId,
    string? ClinicName,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    int? AssigneeUserId,
    string? AssigneeName,
    DateTimeOffset? RequestedAt);

public sealed record TrackingPage(IReadOnlyList<TrackingRow> Rows, int Total);

public sealed record TrackingGroupRow(int Key, string Name, string? Code, IReadOnlyDictionary<MedicalRequestStage, int> Stages);

public sealed record TrackingGroupPage(IReadOnlyList<TrackingGroupRow> Rows, int Total);

/// <summary>What the C# rules need about a request: its progress, and its issues.</summary>
public sealed record TrackingFacts(
    int RequestId, DateTimeOffset? RequestedAt, IReadOnlyList<StatusChangeView> History, RequestIssueFacts Issues);

/// <param name="Crew">Every recorded outcome of the same crew member in the company (<see cref="QuickTrackPresets.IsReadyForDeployment"/>).</param>
public sealed record ClearedRequest(RecordedOutcome Outcome, IReadOnlyList<RecordedOutcome> Crew);

public sealed record TrackingMatchData(string Position, string? VesselName, string RequestingUnit);

/// <summary>
/// The hub's reads (Infrastructure), limited to the session's company by the query filter. Every method that takes a filter
/// applies its scope to the viewer through <see cref="RequestScopeFilter"/> and completes the viewer's units; the others
/// take ids those methods returned.
/// </summary>
public interface IRequestTrackingStore
{
    Task<TrackingPage> ListAsync(
        TrackingFilter filter, RequestScopeViewer viewer, TrackingSort sort, bool descending, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>The groups by name. Requests without a clinic are in no clinic's group.</summary>
    Task<TrackingGroupPage> GroupsAsync(
        TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, int page, int pageSize, CancellationToken cancellationToken);

    /// <summary>Which matches belong to the given groups: request id to group key.</summary>
    Task<IReadOnlyDictionary<int, int>> GroupMembersAsync(
        TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, IReadOnlyCollection<int> keys, CancellationToken cancellationToken);

    Task<IReadOnlyList<int>> IdsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The service types and clinics of the matches, by name.</summary>
    Task<TrackingFilterOptionsView> FilterOptionsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken);

    Task<IReadOnlyDictionary<MedicalRequestStage, int>> StageCountsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The completed matches' stored <c>OverallDays</c>, where known.</summary>
    Task<IReadOnlyList<decimal>> TurnaroundDaysAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The completed matches recorded as Cleared.</summary>
    Task<IReadOnlyList<ClearedRequest>> ClearedAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>For requests already read through a scope.</summary>
    Task<IReadOnlyList<TrackingFacts>> FactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken);

    /// <summary>What an export adds, for requests already read through a scope.</summary>
    Task<IReadOnlyList<TrackingExportFacts>> ExportFactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken);

    /// <summary>For a request already read through a scope.</summary>
    Task<TrackingMatchData> MatchAsync(int requestId, CancellationToken cancellationToken);
}

/// <summary>Keeps the tiles and preset counts for a minute (decision 4), so a busy page doesn't recount for every visit.</summary>
public interface ITrackingCountCache
{
    /// <param name="key">Everything the counts depend on: company, user, permissions, scope and dates.</param>
    /// <param name="fresh">Counts again and keeps that, e.g. after the user's own decision.</param>
    Task<T> GetAsync<T>(object key, Func<Task<T>> count, bool fresh = false) where T : class;
}

// ---- The service ----

public interface IRequestTracking
{
    Task<TrackingAnswer<TrackingListView>> ListAsync(TrackingListInput input, CancellationToken cancellationToken);

    /// <summary>The filters' choices, from everything the viewer can open, so they serve every tab. Null when signed out.</summary>
    Task<TrackingFilterOptionsView?> FilterOptionsAsync(CancellationToken cancellationToken);

    Task<TrackingAnswer<RequestDashboardView>> DashboardAsync(string? scope, DateOnly? from, DateOnly? to, CancellationToken cancellationToken);

    Task<TrackingAnswer<QuickTrackView>> QuickTrackAsync(string? scope, CancellationToken cancellationToken);

    Task<TrackingAnswer<TrackingSearchView>> SearchAsync(TrackingSearchInput input, CancellationToken cancellationToken);

    /// <summary>The list as a CSV file (decision 9): every row of the filters, or the selected ones that are in the scope.</summary>
    /// <param name="ids"><c>1,2,3</c>, instead of the filters.</param>
    Task<TrackingExportAnswer> ExportAsync(TrackingListInput input, string? ids, CancellationToken cancellationToken);
}

public sealed class RequestTrackingService(
    IRequestTrackingStore store,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRequestTracking
{
    private sealed record DashboardKey(int ClientId, RequestScopeViewer Viewer, RequestScope Scope, DateOnly From, DateOnly To);

    private sealed record QuickTrackKey(int ClientId, RequestScopeViewer Viewer, RequestScope Scope, bool CanSeeOutcome, DateOnly Today);

    /// <summary>The viewer without units: the store reads those itself. One empty list, so two viewers alike are equal as cache keys.</summary>
    private static readonly IReadOnlyList<int> NoUnits = [];

    /// <summary>As <see cref="ClearanceAccess.CanSeeOutcome"/>.</summary>
    private bool CanSeeOutcome =>
        permissions.Has(Authorization.Permissions.MedicalRequestsViewClearance) || permissions.Has(Authorization.Permissions.MedicalRequestsViewClinicalDocuments);

    public async Task<TrackingAnswer<TrackingListView>> ListAsync(TrackingListInput input, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return TrackingAnswer<TrackingListView>.SignedOut;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var errors = new FieldErrors();
        if (TrackingListQuery.Create(input, CanSeeOutcome, calendar.DateOf(clock.GetUtcNow()), errors) is not { } query)
        {
            return TrackingAnswer<TrackingListView>.Invalid(errors);
        }

        if (RequestScopeFilter.MissingPermission(query.Filter.Scope, viewer) is { } missing)
        {
            return TrackingAnswer<TrackingListView>.Refused(missing);
        }

        var filter = await NarrowAsync(query, viewer, calendar, cancellationToken);
        if (query.GroupBy is { } group)
        {
            var groups = await store.GroupsAsync(filter, viewer, group, query.Page, query.PageSize, cancellationToken);
            var open = filter with { Stages = [.. (filter.Stages ?? RequestStatusGroups.Open).Intersect(RequestStatusGroups.Open)] };
            var members = await store.GroupMembersAsync(open, viewer, group, [.. groups.Rows.Select(g => g.Key)], cancellationToken);
            var withIssues = (await WithIssuesAsync([.. members.Keys], calendar, cancellationToken)).ToLookup(id => members[id]);
            return new TrackingAnswer<TrackingListView>(new TrackingListView(
                [],
                [.. groups.Rows.Select(g => new TrackingGroupView(
                    g.Key,
                    g.Name,
                    g.Code,
                    g.Stages.Values.Sum(),
                    RequestStatusGroups.InProgress.Sum(s => g.Stages.GetValueOrDefault(s)),
                    g.Stages.GetValueOrDefault(MedicalRequestStage.Completed),
                    withIssues[g.Key].Count()))],
                groups.Total,
                query.Page,
                query.PageSize));
        }

        var (items, total, _) = await ItemsAsync(query, filter, viewer, calendar, cancellationToken);
        return new TrackingAnswer<TrackingListView>(new TrackingListView(items, null, total, query.Page, query.PageSize));
    }

    public async Task<TrackingAnswer<TrackingSearchView>> SearchAsync(TrackingSearchInput input, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return TrackingAnswer<TrackingSearchView>.SignedOut;
        }

        var errors = new FieldErrors();
        if (TrackingListQuery.Create(input, errors) is not { } query)
        {
            return TrackingAnswer<TrackingSearchView>.Invalid(errors);
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var filter = await NarrowAsync(query, viewer, calendar, cancellationToken);
        var (items, total, facts) = await ItemsAsync(query, filter, viewer, calendar, cancellationToken);
        TrackingMatchView? match = null;
        if (total == 1 && items.Count == 1)
        {
            var found = facts.Single();
            var data = await store.MatchAsync(found.RequestId, cancellationToken);
            match = new TrackingMatchView(data.Position, data.VesselName, data.RequestingUnit, Steps(items[0].Status, found));
        }

        return new TrackingAnswer<TrackingSearchView>(new TrackingSearchView(items, total, query.Page, query.PageSize, match));
    }

    public async Task<TrackingExportAnswer> ExportAsync(TrackingListInput input, string? ids, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return TrackingExportAnswer.SignedOut;
        }

        if (!permissions.Has(Authorization.Permissions.MedicalRequestsExport))
        {
            return new TrackingExportAnswer(null, MissingPermission: Authorization.Permissions.MedicalRequestsExport);
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var errors = new FieldErrors();
        var selected = TrackingExport.ParseIds(ids, input, errors);
        var query = TrackingListQuery.Create(input with { GroupBy = null, Page = null, PageSize = null }, CanSeeOutcome, calendar.DateOf(now), errors);
        if (query?.ReadyForDeployment == true)
        {
            // The list itself would say who was cleared, in a file that leaves the app's control.
            errors.Add("preset", "This list can't be exported.");
        }

        if (query is null || !errors.IsEmpty)
        {
            return new TrackingExportAnswer(null, errors.ToDictionary());
        }

        if (RequestScopeFilter.MissingPermission(query.Filter.Scope, viewer) is { } missing)
        {
            return new TrackingExportAnswer(null, MissingPermission: missing);
        }

        var filter = selected is null ? await NarrowAsync(query, viewer, calendar, cancellationToken) : query.Filter with { Ids = selected };
        var page = await store.ListAsync(filter, viewer, query.Sort, query.Descending, 1, TrackingExport.MaxRows, cancellationToken);
        if (page.Total > TrackingExport.MaxRows)
        {
            return new TrackingExportAnswer(null, TooLarge: page.Total);
        }

        int[] found = [.. page.Rows.Select(r => r.Id)];
        var facts = found.Length == 0 ? [] : (await store.FactsAsync(found, cancellationToken)).ToDictionary(f => f.RequestId);
        var extras = found.Length == 0 ? [] : (await store.ExportFactsAsync(found, cancellationToken)).ToDictionary(e => e.RequestId);
        var content = CsvWriter.Write(TrackingExport.Columns, page.Rows.Select(r => TrackingExport.Row(r, facts[r.Id], extras[r.Id], calendar, now)));
        return new TrackingExportAnswer(new TrackingExportFile(
            string.Create(CultureInfo.InvariantCulture, $"medical-requests-{calendar.DateOf(now):yyyy-MM-dd}.csv"),
            content,
            [.. page.Rows.Select(r => r.CrewMemberId).Distinct().Order()],
            TrackingExport.Detail(query, input, selected?.Count, page.Rows.Count)));
    }

    public async Task<TrackingFilterOptionsView?> FilterOptionsAsync(CancellationToken cancellationToken) =>
        Viewer() is { } viewer ? await store.FilterOptionsAsync(new TrackingFilter(RequestScope.Accessible), viewer, cancellationToken) : null;

    public async Task<TrackingAnswer<RequestDashboardView>> DashboardAsync(string? scope, DateOnly? from, DateOnly? to, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return TrackingAnswer<RequestDashboardView>.SignedOut;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var errors = new FieldErrors();
        var parsed = TrackingListQuery.ParseScope(scope, RequestScope.My, errors);
        var range = DashboardRange.Create(from, to, calendar.DateOf(clock.GetUtcNow()), errors);
        if (range is null || !errors.IsEmpty)
        {
            return TrackingAnswer<RequestDashboardView>.Invalid(errors);
        }

        if (RequestScopeFilter.MissingPermission(parsed, viewer) is { } missing)
        {
            return TrackingAnswer<RequestDashboardView>.Refused(missing);
        }

        var view = await cache.GetAsync(new DashboardKey(currentClient.ClientId!.Value, viewer, parsed, range.From, range.To), async () =>
        {
            var filter = new TrackingFilter(parsed, From: range.From, To: range.To);
            var stages = await store.StageCountsAsync(filter, viewer, cancellationToken);
            var previous = await store.StageCountsAsync(filter with { From = range.Previous.From, To = range.Previous.To }, viewer, cancellationToken);
            var open = await store.IdsAsync(filter with { Stages = RequestStatusGroups.Open }, viewer, cancellationToken);
            var withIssues = await WithIssuesAsync(open, calendar, cancellationToken);
            var days = await store.TurnaroundDaysAsync(filter, viewer, cancellationToken);
            return RequestDashboardBuilder.Build(range, stages, previous.Values.Sum(), withIssues.Count, days, clock.GetUtcNow());
        });
        return new TrackingAnswer<RequestDashboardView>(view);
    }

    public async Task<TrackingAnswer<QuickTrackView>> QuickTrackAsync(string? scope, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return TrackingAnswer<QuickTrackView>.SignedOut;
        }

        var errors = new FieldErrors();
        var parsed = TrackingListQuery.ParseScope(scope, RequestScope.Accessible, errors);
        if (!errors.IsEmpty)
        {
            return TrackingAnswer<QuickTrackView>.Invalid(errors);
        }

        if (RequestScopeFilter.MissingPermission(parsed, viewer) is { } missing)
        {
            return TrackingAnswer<QuickTrackView>.Refused(missing);
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var today = calendar.DateOf(clock.GetUtcNow());
        var canSeeOutcome = CanSeeOutcome;
        var view = await cache.GetAsync(new QuickTrackKey(currentClient.ClientId!.Value, viewer, parsed, canSeeOutcome, today), async () =>
        {
            var stages = await store.StageCountsAsync(new TrackingFilter(parsed), viewer, cancellationToken);
            var presets = new List<QuickTrackPresetView>();
            foreach (var preset in QuickTrackPresets.Visible(canSeeOutcome))
            {
                var filter = new TrackingFilter(preset.Scope ?? parsed, Stages: preset.Stages, From: preset.SubmittedFrom(today));
                presets.Add(new QuickTrackPresetView(preset.Key, preset switch
                {
                    { ReadyForDeployment: true } => (await ReadyAsync(filter, viewer, today, cancellationToken)).Count,
                    { Scope: null, SubmittedWithinDays: null, Stages: { } of } => of.Sum(s => stages.GetValueOrDefault(s)),
                    _ => (await store.StageCountsAsync(filter, viewer, cancellationToken)).Values.Sum(),
                }));
            }

            return new QuickTrackView(presets, clock.GetUtcNow());
        });
        return new TrackingAnswer<QuickTrackView>(view);
    }

    private RequestScopeViewer? Viewer() =>
        currentClient.ClientId is null || currentUser.UserId is not { } userId
            ? null
            : RequestScopeViewer.From(userId, permissions) with { UnitIds = NoUnits };

    /// <summary>What the database can't decide, as ids: requests with an issue, and those ready for deployment.</summary>
    private async Task<TrackingFilter> NarrowAsync(TrackingListQuery query, RequestScopeViewer viewer, WorkingCalendar calendar, CancellationToken cancellationToken)
    {
        if (query.WithIssues)
        {
            var open = await store.IdsAsync(query.Filter, viewer, cancellationToken);
            return query.Filter with { Ids = await WithIssuesAsync(open, calendar, cancellationToken) };
        }

        return query.ReadyForDeployment
            ? query.Filter with { Ids = await ReadyAsync(query.Filter, viewer, calendar.DateOf(clock.GetUtcNow()), cancellationToken) }
            : query.Filter;
    }

    private async Task<IReadOnlyList<int>> WithIssuesAsync(IReadOnlyCollection<int> ids, WorkingCalendar calendar, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var now = clock.GetUtcNow();
        return [.. (await store.FactsAsync(ids, cancellationToken))
            .Where(f => RequestIssueRules.Evaluate(f.Issues, calendar, now).Count > 0)
            .Select(f => f.RequestId)];
    }

    private async Task<IReadOnlyList<int>> ReadyAsync(TrackingFilter filter, RequestScopeViewer viewer, DateOnly today, CancellationToken cancellationToken) =>
        [.. (await store.ClearedAsync(filter, viewer, cancellationToken))
            .Where(c => QuickTrackPresets.IsReadyForDeployment(c.Outcome, c.Crew, today))
            .Select(c => c.Outcome.RequestId)];

    private async Task<(IReadOnlyList<TrackingItemView> Items, int Total, IReadOnlyList<TrackingFacts> Facts)> ItemsAsync(
        TrackingListQuery query, TrackingFilter filter, RequestScopeViewer viewer, WorkingCalendar calendar, CancellationToken cancellationToken)
    {
        var page = await store.ListAsync(filter, viewer, query.Sort, query.Descending, query.Page, query.PageSize, cancellationToken);
        var facts = page.Rows.Count == 0 ? [] : await store.FactsAsync([.. page.Rows.Select(r => r.Id)], cancellationToken);
        var byId = facts.ToDictionary(f => f.RequestId);
        var now = clock.GetUtcNow();
        // A request that vanished between the two reads (none can be deleted today) would simply be left out.
        return ([.. page.Rows.Where(r => byId.ContainsKey(r.Id)).Select(r => Item(r, byId[r.Id], calendar, now))], page.Total, facts);
    }

    private static TrackingItemView Item(TrackingRow row, TrackingFacts facts, WorkingCalendar calendar, DateTimeOffset now)
    {
        var progress = RequestStepProgress.Of(row.Stage, facts.RequestedAt, facts.History, facts.Issues.Steps);
        return new TrackingItemView(
            row.Id,
            row.RequestNumber,
            new TrackingCrewView(row.CrewMemberId, $"{row.CrewFamilyName.Trim()}, {row.CrewGivenName.Trim()}", row.CrewEmployeeNumber),
            new NamedReference(row.PurposeId, row.PurposeName),
            row.ClinicId is null && row.AppointmentDate is null
                ? null
                : new TrackingClinicView(row.ClinicId, row.ClinicName, row.AppointmentDate, row.AppointmentStartTime?.ToString("HH:mm", CultureInfo.InvariantCulture)),
            row.Stage,
            new TrackingProgressView(progress.Completed, progress.Total, progress.Percent),
            row.AssigneeUserId is { } assignee ? new NamedReference(assignee, row.AssigneeName ?? "") : null,
            row.RequestedAt,
            RequestIssueRules.Evaluate(facts.Issues, calendar, now));
    }

    private static List<TrackingStepView> Steps(MedicalRequestStage stage, TrackingFacts facts)
    {
        var names = (facts.Issues.Steps ?? StandardProcessDefinition.Steps).ToDictionary(s => s.Key, s => s.Name, StringComparer.Ordinal);
        return [.. RequestWorkflow.Build(stage, facts.RequestedAt, facts.History, facts.Issues.AppointmentDate)
            .Select(m => new TrackingStepView(m.Key, names.GetValueOrDefault(m.Key, m.Key), m.State, m.ActualAt, m.ExpectedOn))];
    }
}
