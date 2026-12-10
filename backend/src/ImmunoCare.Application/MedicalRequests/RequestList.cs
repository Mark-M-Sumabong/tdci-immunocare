using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.MedicalRequests;

// The request lists: GET /api/medical-requests?scope=mine|approvals&status=&priority=&search=&sort=&page=&pageSize=.
// My Requests (medical-request-list.md) and the Approvals queue (medical-request-approvals.md). The lists show the stage
// only, never the outcome (L4), so they carry no health data.

/// <summary>Whose requests the list shows (L9). Team follows.</summary>
public enum RequestListScope
{
    /// <summary>The requests the signed-in user created, drafts included (L1).</summary>
    Mine,

    /// <summary>The company's Pending Approval requests the user didn't submit (A1); needs <c>medical-requests.approve</c>.</summary>
    Approvals,
}

/// <summary>The Approvals queue's tabs (A2).</summary>
public enum RequestListPriority
{
    All,
    Critical,
    Urgent,
    Standard,
}

/// <summary>The status tabs (L5), each a group of stages.</summary>
public enum RequestListStatus
{
    All,
    Drafts,

    /// <summary>Pending Approval to Results &amp; Clearance.</summary>
    Active,

    Completed,

    /// <summary>Rejected and Cancelled.</summary>
    Closed,
}

/// <summary>The list's order (L5, A3). Each scope allows its own; Target is shared.</summary>
public enum RequestListSort
{
    /// <summary>My Requests: last changed first (its default).</summary>
    Updated,

    /// <summary>My Requests: most recently submitted first; drafts, which have no submission time, last.</summary>
    Requested,

    /// <summary>Both: soonest target completion date first.</summary>
    Target,

    /// <summary>Approvals: Critical, Urgent, Standard, then the oldest submission first (its default).</summary>
    Priority,

    /// <summary>Approvals: the oldest submission first.</summary>
    Waiting,
}

/// <summary>The query parameter names of the list, for field errors. Search and paging use <see cref="MedicalRequestFields"/>.</summary>
public static class RequestListFields
{
    public const string Scope = "scope";
    public const string Status = "status";
    public const string Sort = "sort";
    public const string Priority = "priority";
}

/// <summary>Which stages each status tab holds.</summary>
public static class RequestListStatuses
{
    private static readonly MedicalRequestStage[] ActiveStages =
    [
        MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, MedicalRequestStage.Scheduled,
        MedicalRequestStage.InProgress, MedicalRequestStage.ForReview,
    ];

    /// <summary>The tab a stage belongs to (never <see cref="RequestListStatus.All"/>).</summary>
    public static RequestListStatus Of(MedicalRequestStage stage) => stage switch
    {
        MedicalRequestStage.Draft => RequestListStatus.Drafts,
        MedicalRequestStage.Completed => RequestListStatus.Completed,
        MedicalRequestStage.Rejected or MedicalRequestStage.Cancelled => RequestListStatus.Closed,
        _ => RequestListStatus.Active,
    };

    /// <summary>The stages of a tab; null for <see cref="RequestListStatus.All"/> (no filter).</summary>
    public static IReadOnlyList<MedicalRequestStage>? Stages(RequestListStatus status) => status switch
    {
        RequestListStatus.All => null,
        RequestListStatus.Active => ActiveStages,
        _ => Enum.GetValues<MedicalRequestStage>().Where(s => Of(s) == status).ToArray(),
    };

    /// <summary>The priority of an Approvals tab; null for <see cref="RequestListPriority.All"/> (no filter).</summary>
    public static MedicalRequestPriority? PriorityOf(RequestListPriority tab) => tab switch
    {
        RequestListPriority.Critical => MedicalRequestPriority.Critical,
        RequestListPriority.Urgent => MedicalRequestPriority.Urgent,
        RequestListPriority.Standard => MedicalRequestPriority.Standard,
        _ => null,
    };
}

/// <summary>A validated list query.</summary>
/// <param name="Status">My Requests' tab; always <see cref="RequestListStatus.All"/> for Approvals.</param>
/// <param name="Search">Request number, crew name or crew code; at least <see cref="MinSearchLength"/> characters, or null.</param>
/// <param name="Priority">The Approvals queue's tab; always <see cref="RequestListPriority.All"/> for My Requests.</param>
public sealed record RequestListQuery(
    RequestListScope Scope,
    RequestListStatus Status,
    string? Search,
    RequestListSort Sort,
    int Page,
    int PageSize,
    RequestListPriority Priority = RequestListPriority.All)
{
    public const int MinSearchLength = 2;
    public const int MaxSearchLength = 100;
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 50;

    /// <summary>Scopes named in the contract that aren't built yet (L9): refused with their own message.</summary>
    private static readonly string[] PlannedScopes = ["team"];

    private static readonly RequestListSort[] MineSorts = [RequestListSort.Updated, RequestListSort.Requested, RequestListSort.Target];
    private static readonly RequestListSort[] ApprovalSorts = [RequestListSort.Priority, RequestListSort.Waiting, RequestListSort.Target];

    /// <summary>
    /// Checks the query parameters; returns the query when they are valid, else null. Values are case-insensitive. Each
    /// scope has its own tabs and sorts (A2, A3): <paramref name="status"/> and updated/requested for My Requests,
    /// <paramref name="priority"/> and priority/waiting for Approvals.
    /// </summary>
    public static RequestListQuery? Create(
        string? scope, string? status, string? search, string? sort, int? page, int? pageSize, FieldErrors errors, string? priority = null)
    {
        var parsedScope = RequestListScope.Mine;
        if (!string.IsNullOrWhiteSpace(scope) && !TryParse(scope, out parsedScope))
        {
            errors.Add(
                RequestListFields.Scope,
                PlannedScopes.Contains(scope.Trim(), StringComparer.OrdinalIgnoreCase)
                    ? "This list isn't available yet."
                    : "The scope must be mine or approvals.");
        }

        var approvals = parsedScope == RequestListScope.Approvals;
        var parsedStatus = RequestListStatus.All;
        if (!string.IsNullOrWhiteSpace(status) && !TryParse(status, out parsedStatus))
        {
            errors.Add(RequestListFields.Status, "The status must be all, drafts, active, completed or closed.");
        }
        else if (approvals && parsedStatus != RequestListStatus.All)
        {
            errors.Add(RequestListFields.Status, "The approvals list has no status filter; use the priority.");
        }

        var parsedPriority = RequestListPriority.All;
        if (!string.IsNullOrWhiteSpace(priority) && !TryParse(priority, out parsedPriority))
        {
            errors.Add(RequestListFields.Priority, "The priority must be all, critical, urgent or standard.");
        }
        else if (!approvals && parsedPriority != RequestListPriority.All)
        {
            errors.Add(RequestListFields.Priority, "Only the approvals list has a priority filter.");
        }

        var allowedSorts = approvals ? ApprovalSorts : MineSorts;
        var parsedSort = allowedSorts[0];
        if (!string.IsNullOrWhiteSpace(sort) && (!TryParse(sort, out parsedSort) || !allowedSorts.Contains(parsedSort)))
        {
            errors.Add(
                RequestListFields.Sort,
                approvals ? "The sort must be priority, waiting or target." : "The sort must be updated, requested or target.");
        }

        var text = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (text?.Length < MinSearchLength)
        {
            errors.Add(MedicalRequestFields.Search, $"Enter at least {MinSearchLength} characters.");
        }
        else if (text?.Length > MaxSearchLength)
        {
            errors.Add(MedicalRequestFields.Search, MedicalRequestDraftValidator.TooLong(MaxSearchLength));
        }

        if (page is < 1)
        {
            errors.Add(MedicalRequestFields.Page, "The page must be 1 or more.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {MaxPageSize}.");
        }

        return errors.IsEmpty
            ? new RequestListQuery(parsedScope, parsedStatus, text, parsedSort, page ?? 1, pageSize ?? DefaultPageSize, parsedPriority)
            : null;
    }

    // Names only: Enum.TryParse would also accept numbers ("1").
    private static bool TryParse<T>(string value, out T result) where T : struct, Enum
    {
        var name = Enum.GetNames<T>().FirstOrDefault(n => string.Equals(n, value.Trim(), StringComparison.OrdinalIgnoreCase));
        result = name is null ? default : Enum.Parse<T>(name);
        return name is not null;
    }
}

/// <summary>A request as the list store reads it: the row's columns and the SLA's facts.</summary>
/// <param name="DraftNumber">The request number given at creation (<c>MR-…</c>).</param>
/// <param name="SubmissionNumber">The number given at submission; null for a draft.</param>
/// <param name="ApprovedAt">The first move to Approved in the status history; null if none.</param>
/// <param name="ResultsRecordedAt">When the results were recorded (R6), where the SLA clock stops; null without results.</param>
/// <param name="UpdatedAt">When the request last changed (modified, else created).</param>
/// <param name="SubmitterName">The submitter's display name (A4); null for a draft or when the account is gone.</param>
/// <param name="RequestingUnitName">The requesting unit's name.</param>
public sealed record RequestListRow(
    int Id,
    MedicalRequestStage Stage,
    string DraftNumber,
    string? SubmissionNumber,
    MedicalRequestKind RequestType,
    string? RequestTypeOtherText,
    int CrewMemberId,
    string CrewFamilyName,
    string CrewGivenName,
    string CrewEmployeeNumber,
    string PurposeName,
    int? PurposeSlaTargetWorkingDays,
    string? VesselName,
    string? ClinicName,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    DateTimeOffset? RequestedAt,
    DateTimeOffset? ApprovedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? ResultsRecordedAt,
    DateOnly TargetCompletionDate,
    DateTimeOffset UpdatedAt,
    MedicalRequestPriority Priority = MedicalRequestPriority.Standard,
    string? SubmitterName = null,
    string? RequestingUnitName = null);

/// <summary>
/// One page from the store, with the tab counts (search applied, tab not): per stage for My Requests, per priority for
/// Approvals (<see cref="PriorityCounts"/>; empty stage counts then).
/// </summary>
public sealed record RequestListPage(
    IReadOnlyList<RequestListRow> Rows,
    bool HasMore,
    IReadOnlyDictionary<MedicalRequestStage, int> StageCounts,
    IReadOnlyDictionary<MedicalRequestPriority, int>? PriorityCounts = null,
    int OwnPending = 0);

/// <summary>Reads the list. Everything is scoped to the current client by the query filter. Implemented in Infrastructure (Module 2).</summary>
public interface IRequestListStore
{
    /// <summary>
    /// One page of the query's scope in its tab, matching its search, in its order; and the counts over all tabs.
    /// <see cref="RequestListScope.Mine"/>: created by <paramref name="userId"/>, counted per stage.
    /// <see cref="RequestListScope.Approvals"/>: Pending Approval and not submitted by <paramref name="userId"/> (the
    /// creator when no submitter is recorded), counted per priority. The search matches the request or submission
    /// number, the crew member's family or given name, or their employee number (contains, case ignored; % and _ are
    /// literal).
    /// </summary>
    Task<RequestListPage> ListAsync(RequestListQuery query, int userId, CancellationToken cancellationToken);
}

// ---- The response ----

public sealed record RequestListCrewView(int Id, string Name, string Code);

public sealed record RequestListClinicView(string Name, DateOnly? AppointmentDate, TimeOnly? AppointmentTime);

/// <param name="RemainingDays">Working days left, or overdue when <paramref name="Overdue"/>; null once the clock stopped.</param>
public sealed record RequestListSlaView(SlaStatus Status, decimal? RemainingDays, bool Overdue);

/// <param name="Name">Null for a draft or when the submitter's account is gone.</param>
public sealed record RequestListRequesterView(string? Name, string? Unit);

/// <param name="Number">The submission number, or the draft's request number.</param>
/// <param name="Sla">Null before approval (the clock hasn't started) and for rejected or cancelled requests.</param>
/// <param name="Clinic">Null until a clinic is chosen.</param>
/// <param name="WaitingWorkingDays">Working days since submission, one decimal, rounded down (A4); null unless Pending Approval.</param>
public sealed record RequestListItemView(
    int Id,
    bool IsDraft,
    string Number,
    RequestTypeView RequestType,
    RequestListCrewView Crew,
    string Purpose,
    string? VesselName,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Status,
    RequestListClinicView? Clinic,
    RequestListSlaView? Sla,
    DateTimeOffset? RequestedAt,
    DateOnly TargetDate,
    DateTimeOffset UpdatedAt,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestPriority>))] MedicalRequestPriority Priority,
    RequestListRequesterView RequestedBy,
    decimal? WaitingWorkingDays);

/// <summary>The number of requests in each of My Requests' tabs (search applied).</summary>
public sealed record RequestListCounts(int All, int Drafts, int Active, int Completed, int Closed);

/// <summary>The number of requests in each of the Approvals queue's tabs (search applied).</summary>
/// <param name="OwnPending">
/// The caller's own requests waiting for approval, which never appear in their queue (A8). Not searched; a number only.
/// </param>
public sealed record RequestListPriorityCounts(int All, int Critical, int Urgent, int Standard, int OwnPending = 0);

/// <param name="Counts">
/// <see cref="RequestListCounts"/> for My Requests, <see cref="RequestListPriorityCounts"/> for Approvals. Declared as
/// object so each is written with its own fields.
/// </param>
public sealed record RequestListView(
    IReadOnlyList<RequestListItemView> Items,
    int Page,
    int PageSize,
    bool HasMore,
    object Counts);

/// <summary>Builds the list's rows and counts. Pure: the calendar and the current time are passed in.</summary>
public static class RequestListBuilder
{
    public static RequestListItemView Item(RequestListRow row, WorkingCalendar calendar, DateTimeOffset now)
    {
        var isDraft = row.Stage == MedicalRequestStage.Draft;
        return new RequestListItemView(
            row.Id,
            isDraft,
            isDraft ? row.DraftNumber : row.SubmissionNumber ?? row.DraftNumber,
            new RequestTypeView(row.RequestType, row.RequestTypeOtherText),
            new RequestListCrewView(row.CrewMemberId, $"{row.CrewFamilyName.Trim()}, {row.CrewGivenName.Trim()}", row.CrewEmployeeNumber),
            row.PurposeName,
            row.VesselName,
            row.Stage,
            row.ClinicName is null ? null : new RequestListClinicView(row.ClinicName, row.AppointmentDate, row.AppointmentStartTime),
            Sla(row, calendar, now),
            row.RequestedAt,
            row.TargetCompletionDate,
            row.UpdatedAt,
            row.Priority,
            new RequestListRequesterView(isDraft ? null : row.SubmitterName, row.RequestingUnitName),
            Waiting(row, calendar, now));
    }

    /// <summary>Working days since submission (A4), on the client's calendar; null unless the request is Pending Approval.</summary>
    public static decimal? Waiting(RequestListRow row, WorkingCalendar calendar, DateTimeOffset now)
    {
        if (row.Stage != MedicalRequestStage.PendingApproval || row.RequestedAt is not { } submitted)
        {
            return null;
        }

        return now <= submitted ? 0m : Math.Floor(calendar.WorkingTimeInDays(submitted, now) * 10m) / 10m;
    }

    /// <summary>The same calculation as the detail page (<see cref="RequestDetailBuilder.Sla"/>); null when no clock applies.</summary>
    public static RequestListSlaView? Sla(RequestListRow row, WorkingCalendar calendar, DateTimeOffset now)
    {
        var facts = new SlaFacts(
            row.Stage,
            row.ApprovedAt,
            row.RequestedAt,
            row.CompletedAt,
            row.PurposeSlaTargetWorkingDays ?? SlaCalculator.DefaultTargetWorkingDays,
            row.ResultsRecordedAt);
        var sla = SlaCalculator.Calculate(facts, calendar, now);
        return sla.Status is SlaStatus.NotStarted or SlaStatus.NotApplicable
            ? null
            : new RequestListSlaView(sla.Status, sla.Remaining?.Days, sla.Remaining?.Overdue ?? false);
    }

    public static RequestListCounts Counts(IReadOnlyDictionary<MedicalRequestStage, int> stageCounts)
    {
        int Sum(RequestListStatus status) => stageCounts.Where(c => RequestListStatuses.Of(c.Key) == status).Sum(c => c.Value);
        return new RequestListCounts(
            stageCounts.Values.Sum(),
            Sum(RequestListStatus.Drafts),
            Sum(RequestListStatus.Active),
            Sum(RequestListStatus.Completed),
            Sum(RequestListStatus.Closed));
    }

    public static RequestListPriorityCounts PriorityCounts(IReadOnlyDictionary<MedicalRequestPriority, int> counts, int ownPending = 0)
    {
        int Of(MedicalRequestPriority priority) => counts.TryGetValue(priority, out var count) ? count : 0;
        return new RequestListPriorityCounts(
            counts.Values.Sum(), Of(MedicalRequestPriority.Critical), Of(MedicalRequestPriority.Urgent), Of(MedicalRequestPriority.Standard), ownPending);
    }
}

/// <summary>The list's query. A pure read: the API writes the access log (L8).</summary>
public interface IRequestLists
{
    /// <summary>One page of the list; null without a signed-in user.</summary>
    Task<RequestListView?> ListAsync(RequestListQuery query, CancellationToken cancellationToken);
}

public sealed class RequestListService(
    IRequestListStore store,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    TimeProvider clock) : IRequestLists
{
    public async Task<RequestListView?> ListAsync(RequestListQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return null;
        }

        var page = await store.ListAsync(query, userId, cancellationToken);
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        return new RequestListView(
            page.Rows.Select(row => RequestListBuilder.Item(row, calendar, now)).ToList(),
            query.Page,
            query.PageSize,
            page.HasMore,
            query.Scope == RequestListScope.Approvals
                ? RequestListBuilder.PriorityCounts(page.PriorityCounts ?? new Dictionary<MedicalRequestPriority, int>(), page.OwnPending)
                : RequestListBuilder.Counts(page.StageCounts));
    }
}
