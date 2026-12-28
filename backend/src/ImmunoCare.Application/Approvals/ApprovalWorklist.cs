using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// The Approvals queue (medical-request-actions.md, Part 3, decisions A, 1 and 2): new requests waiting for approval and
// the change steps of ApprovalQueue in one list, and the scoped tabs beside it. Rows never carry an outcome, a cost or
// written text.

// ---- What is asked ----

public enum ApprovalsTab
{
    /// <summary>What the user can decide now.</summary>
    Pending,

    /// <summary>New requests that were approved, whatever happened to them later.</summary>
    Approved,

    Rejected,

    /// <summary>With an open escalation.</summary>
    Escalated,

    /// <summary>Every submitted request in the scope.</summary>
    All,
}

public enum ApprovalsSort
{
    /// <summary>Critical, Urgent, Standard; then the earliest due (Pending) or the oldest submission.</summary>
    Priority,

    /// <summary>The earliest due first; Pending only.</summary>
    Due,

    /// <summary>The newest submission first.</summary>
    Submitted,

    /// <summary>The newest decision first; Approved and Rejected only.</summary>
    Decided,
}

/// <summary>The queue's parameters as they arrive; everything is optional.</summary>
public sealed record ApprovalsListInput
{
    public string? Tab { get; init; }

    public string? Q { get; init; }

    /// <summary>A requesting unit's id.</summary>
    public int? Department { get; init; }

    /// <summary>A purpose's id.</summary>
    public int? ServiceType { get; init; }

    /// <summary>A priority's name, or <c>urgent-or-critical</c> (the Urgent Requests tile).</summary>
    public string? Priority { get; init; }

    public int? ClinicId { get; init; }

    public DateOnly? From { get; init; }

    public DateOnly? To { get; init; }

    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

/// <param name="Priorities">Null for every priority.</param>
/// <param name="From">A day on the company's calendar: of the decision in Approved and Rejected, else of the submission.</param>
public sealed record ApprovalsFilter(
    string? Text = null,
    int? RequestingUnitId = null,
    int? ServiceTypeId = null,
    IReadOnlyList<MedicalRequestPriority>? Priorities = null,
    int? ClinicId = null,
    DateOnly? From = null,
    DateOnly? To = null);

public sealed record ApprovalsListQuery(ApprovalsTab Tab, ApprovalsFilter Filter, ApprovalsSort Sort, int Page, int PageSize)
{
    public const int DefaultPageSize = 10;
    public const string UrgentOrCritical = "urgent-or-critical";
    public const string TabMessage = "The tab must be pending, approved, rejected, escalated or all.";
    public const string PriorityMessage = "The priority must be standard, urgent, critical or urgent-or-critical.";
    public const string SortMessage = "This tab can't be sorted that way.";

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    public static ApprovalsListQuery? Create(ApprovalsListInput input, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(errors);
        var tab = ApprovalsTab.Pending;
        if (!string.IsNullOrWhiteSpace(input.Tab) && !TrackingListQuery.TryParse(input.Tab, out tab))
        {
            errors.Add("tab", TabMessage);
        }

        var sort = DefaultSort(tab);
        if (!string.IsNullOrWhiteSpace(input.Sort) && (!TrackingListQuery.TryParse(input.Sort, out sort) || !Allows(tab, sort)))
        {
            errors.Add("sort", SortMessage);
        }

        var filter = ReadFilter(input, errors);
        return errors.IsEmpty ? new ApprovalsListQuery(tab, filter, sort, input.Page ?? 1, input.PageSize ?? DefaultPageSize) : null;
    }

    /// <summary>The filter, with the page's checks: the same for the queue and the clarifications.</summary>
    internal static ApprovalsFilter ReadFilter(ApprovalsListInput input, FieldErrors errors)
    {
        IReadOnlyList<MedicalRequestPriority>? priorities = null;
        if (string.Equals(input.Priority?.Trim(), UrgentOrCritical, StringComparison.OrdinalIgnoreCase))
        {
            priorities = ApprovalWorklist.UrgentOnes;
        }
        else if (!string.IsNullOrWhiteSpace(input.Priority))
        {
            if (TrackingListQuery.TryParse(input.Priority, out MedicalRequestPriority priority))
            {
                priorities = [priority];
            }
            else
            {
                errors.Add("priority", PriorityMessage);
            }
        }

        var text = TrackingListQuery.Text(input.Q, "q", errors);
        TrackingListQuery.CheckDates(input.From, input.To, errors);
        TrackingListQuery.CheckPage(input.Page, errors);
        if (input.PageSize is < 1 or > TrackingListQuery.MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {TrackingListQuery.MaxPageSize}.");
        }

        return new ApprovalsFilter(text, input.Department, input.ServiceType, priorities, input.ClinicId, input.From, input.To);
    }

    public static ApprovalsSort DefaultSort(ApprovalsTab tab) => tab switch
    {
        ApprovalsTab.Approved or ApprovalsTab.Rejected => ApprovalsSort.Decided,
        ApprovalsTab.All => ApprovalsSort.Submitted,
        _ => ApprovalsSort.Priority,
    };

    private static bool Allows(ApprovalsTab tab, ApprovalsSort sort) => sort switch
    {
        ApprovalsSort.Due => tab == ApprovalsTab.Pending,
        ApprovalsSort.Decided => tab is ApprovalsTab.Approved or ApprovalsTab.Rejected,
        _ => true,
    };
}

// ---- What the store reads ----

/// <summary>What ordering the user's new requests needs, and nothing else: there can be many.</summary>
/// <param name="Submitter">Its submitter, or its creator.</param>
/// <param name="Steps">The process snapshot; null uses the standard steps.</param>
/// <param name="Paused">Its clarifications' waiting times; none before Module C2.</param>
public sealed record PendingRequestFact(
    int RequestId,
    MedicalRequestStage Stage,
    MedicalRequestPriority Priority,
    int? Submitter,
    DateTimeOffset SubmittedAt,
    IReadOnlyList<ProcessStep>? Steps,
    IReadOnlyList<PausedInterval> Paused);

/// <summary>The latest clarification of a request still pending; null without one (Part C).</summary>
public enum ClarificationState
{
    Open,
    Answered,
}

/// <param name="DecidedByName">Null when the account no longer exists.</param>
public sealed record RequestDecisionFact(bool Approved, DateTimeOffset At, int? DecidedBy, string? DecidedByName);

/// <summary>A request as the queue shows it.</summary>
/// <param name="Decision">The decision on the new request; null while pending, and for one cancelled before it.</param>
/// <param name="Access">What the viewer may do with it (<see cref="RequestAccessRules"/>).</param>
public sealed record ApprovalRequestRow(
    int RequestId,
    string RequestNumber,
    uint Version,
    MedicalRequestStage Stage,
    MedicalRequestPriority Priority,
    int CrewMemberId,
    string CrewName,
    string CrewCode,
    NamedReference ServiceType,
    NamedReference Department,
    string? VesselName,
    TrackingClinicView? Clinic,
    DateOnly TargetDate,
    int? Submitter,
    string? SubmittedByName,
    DateTimeOffset? SubmittedAt,
    IReadOnlyList<ProcessStep>? Steps,
    IReadOnlyList<PausedInterval> Paused,
    ClarificationState? Clarification,
    RequestDecisionFact? Decision,
    bool EscalationOpen,
    RequestAccess Access);

// ---- What is answered ----

public enum ApprovalItemKind
{
    NewRequest,
    Edit,
    Reschedule,
    Cancellation,
    Reopen,
}

public enum ApprovalItemStatus
{
    Pending,
    ClarificationRequested,
    Revised,
    Approved,
    Rejected,

    /// <summary>Cancelled before a decision; in All only.</summary>
    Cancelled,
}

public static class ApprovalItemActions
{
    public const string Approve = "approve";
    public const string Reject = "reject";
    public const string Escalate = "escalate";

    /// <summary>A change step: decided on its own page (decision 4).</summary>
    public const string OpenChange = "open-change";
}

/// <param name="ItemKey"><c>request-{id}</c> or <c>instance-{id}</c>; the browser doesn't read it.</param>
/// <param name="ChangeRequestId">For a change step.</param>
/// <param name="Level">For a change step.</param>
/// <param name="Time">Null once decided.</param>
public sealed record ApprovalItemView(
    string ItemKey,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalItemKind>))] ApprovalItemKind Kind,
    int? ChangeRequestId,
    int? Level,
    int RequestId,
    string RequestNumber,
    uint Version,
    TrackingCrewView Crew,
    NamedReference ServiceType,
    NamedReference Department,
    string? VesselName,
    TrackingClinicView? Clinic,
    DateOnly TargetDate,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestPriority>))] MedicalRequestPriority Priority,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalItemStatus>))] ApprovalItemStatus Status,
    bool Escalated,
    string? SubmittedByName,
    DateTimeOffset? SubmittedAt,
    string? DecidedByName,
    DateTimeOffset? DecidedAt,
    ApprovalTimeLeft? Time,
    IReadOnlyList<string> AllowedActions);

public sealed record ApprovalsCounts(int Pending, int Approved, int Rejected, int Escalated, int All);

public sealed record ApprovalsListView(IReadOnlyList<ApprovalItemView> Items, ApprovalsCounts Counts, int Total, int Page, int PageSize);

/// <summary>The filters' choices: the units, purposes and clinics of the requests the user can open.</summary>
public sealed record ApprovalsFilterOptionsView(
    IReadOnlyList<NamedReference> Departments, IReadOnlyList<NamedReference> ServiceTypes, IReadOnlyList<NamedReference> Clinics);

// ---- The rules ----

/// <summary>One thing the user can decide now, before its row is read.</summary>
/// <param name="Change">For a change step; null for a new request.</param>
public sealed record WorklistEntry(int RequestId, MedicalRequestPriority Priority, DateTimeOffset SubmittedAt, ApprovalTimeLeft? Time, ApprovalQueueItem? Change);

public static class ApprovalWorklist
{
    public static readonly IReadOnlyList<MedicalRequestPriority> UrgentOnes = [MedicalRequestPriority.Urgent, MedicalRequestPriority.Critical];

    /// <summary>Critical first (decision 2).</summary>
    public static int Rank(MedicalRequestPriority priority) => priority switch
    {
        MedicalRequestPriority.Critical => 0,
        MedicalRequestPriority.Urgent => 1,
        _ => 2,
    };

    /// <summary>As the decision itself checks: pending, the permission, and never one's own.</summary>
    public static bool CanDecide(MedicalRequestStage stage, int? submitter, RequestScopeViewer viewer) =>
        viewer.CanApprove && stage == MedicalRequestStage.PendingApproval && submitter != viewer.UserId;

    /// <summary>
    /// Everything the user can decide now, in order. <paramref name="changes"/> comes from <see cref="ApprovalQueue.Pending"/>,
    /// which already keeps only the user's own steps; escalations in it are left to the Escalated tab.
    /// </summary>
    /// <param name="changePriorities">The priority of each change's request; a change whose request isn't there was filtered out.</param>
    public static IReadOnlyList<WorklistEntry> Pending(
        RequestScopeViewer viewer,
        IEnumerable<PendingRequestFact> requests,
        IEnumerable<ApprovalQueueItem> changes,
        IReadOnlyDictionary<int, MedicalRequestPriority> changePriorities,
        ApprovalsSort sort,
        WorkingCalendar calendar,
        DateTimeOffset now)
    {
        var news = requests
            .Where(r => CanDecide(r.Stage, r.Submitter, viewer))
            .Select(r => new WorklistEntry(
                r.RequestId, r.Priority, r.SubmittedAt, ApprovalTiming.OfRequest(r.SubmittedAt, r.Steps, r.Paused, calendar, now), null));
        var steps = changes
            .Where(c => c is { InstanceId: not null, DueWorkingHours: not null } && changePriorities.ContainsKey(c.RequestId))
            .Select(c => new WorklistEntry(
                c.RequestId,
                changePriorities[c.RequestId],
                c.SubmittedAt ?? DateTimeOffset.MinValue,
                ApprovalTiming.OfStep(c.DueAt, c.DueWorkingHours!.Value, calendar, now),
                c));

        var all = news.Concat(steps);
        IOrderedEnumerable<WorklistEntry> ordered = sort switch
        {
            ApprovalsSort.Submitted => all.OrderByDescending(a => a.SubmittedAt),
            ApprovalsSort.Due => all.OrderBy(Due),
            _ => all.OrderBy(a => Rank(a.Priority)).ThenBy(Due),
        };
        return [.. ordered.ThenBy(a => a.RequestId).ThenBy(a => a.Change?.InstanceId ?? 0)];

        // Paused ones wait for someone else, so they come after those that need the approver.
        static DateTimeOffset Due(WorklistEntry a) => a.Time?.DueAt ?? DateTimeOffset.MaxValue;
    }

    public static ApprovalItemStatus StatusOf(ApprovalRequestRow row) => row switch
    {
        { Decision.Approved: true } => ApprovalItemStatus.Approved,
        { Decision.Approved: false } => ApprovalItemStatus.Rejected,
        { Stage: MedicalRequestStage.Cancelled } => ApprovalItemStatus.Cancelled,
        { Stage: MedicalRequestStage.Rejected } => ApprovalItemStatus.Rejected,
        { Clarification: ClarificationState.Open } => ApprovalItemStatus.ClarificationRequested,
        { Clarification: ClarificationState.Answered } => ApprovalItemStatus.Revised,

        // Past approval without a recorded decision: older requests, from before the history existed.
        { Stage: not MedicalRequestStage.PendingApproval } => ApprovalItemStatus.Approved,
        _ => ApprovalItemStatus.Pending,
    };

    /// <summary>A new request's row, in any tab.</summary>
    public static ApprovalItemView Request(ApprovalRequestRow row, RequestScopeViewer viewer, bool canEscalate, WorkingCalendar calendar, DateTimeOffset now)
    {
        var status = StatusOf(row);
        var pending = row.Stage == MedicalRequestStage.PendingApproval;
        var actions = new List<string>();
        if (CanDecide(row.Stage, row.Submitter, viewer) && status != ApprovalItemStatus.ClarificationRequested)
        {
            actions.Add(ApprovalItemActions.Approve);
            actions.Add(ApprovalItemActions.Reject);
        }

        if (MayEscalate(row, canEscalate))
        {
            actions.Add(ApprovalItemActions.Escalate);
        }

        var time = pending && row.SubmittedAt is { } submitted ? ApprovalTiming.OfRequest(submitted, row.Steps, row.Paused, calendar, now) : null;
        return View(row, $"request-{row.RequestId}", ApprovalItemKind.NewRequest, null, status, row.SubmittedByName, row.SubmittedAt, time, actions) with
        {
            DecidedByName = row.Decision?.DecidedByName,
            DecidedAt = row.Decision?.At,
        };
    }

    /// <summary>A change step's row. Its "submitted" is the change's own.</summary>
    public static ApprovalItemView Change(ApprovalRequestRow row, WorklistEntry approval, bool canEscalate)
    {
        var change = approval.Change ?? throw new ArgumentException("Not a change step.", nameof(approval));
        var actions = new List<string> { ApprovalItemActions.OpenChange };
        if (MayEscalate(row, canEscalate))
        {
            actions.Add(ApprovalItemActions.Escalate);
        }

        return View(
            row, $"instance-{change.InstanceId}", KindOf(change.Kind), change, ApprovalItemStatus.Pending, change.SubmittedByName, change.SubmittedAt, approval.Time, actions);
    }

    /// <summary>The tab's name in the access log, with the count and never the search text.</summary>
    public static string Detail(ApprovalsListQuery query, int count) =>
        $"approvals queue, {query.Tab.ToString().ToLowerInvariant()}, page {query.Page}{(query.Filter.Text is null ? string.Empty : ", searched")}: {count} {(count == 1 ? "item" : "items")}";

    private static bool MayEscalate(ApprovalRequestRow row, bool canEscalate) =>
        canEscalate && !row.EscalationOpen && row.Access == RequestAccess.Act && RequestActionPolicy.IsOpen(row.Stage);

    private static ApprovalItemKind KindOf(ChangeRequestKind kind) => kind switch
    {
        ChangeRequestKind.Edit => ApprovalItemKind.Edit,
        ChangeRequestKind.Reschedule => ApprovalItemKind.Reschedule,
        ChangeRequestKind.Cancellation => ApprovalItemKind.Cancellation,
        ChangeRequestKind.Reopen => ApprovalItemKind.Reopen,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "An escalation has no approval step."),
    };

    private static ApprovalItemView View(
        ApprovalRequestRow row,
        string key,
        ApprovalItemKind kind,
        ApprovalQueueItem? change,
        ApprovalItemStatus status,
        string? submittedBy,
        DateTimeOffset? submittedAt,
        ApprovalTimeLeft? time,
        IReadOnlyList<string> actions) => new(
            key,
            kind,
            change?.ChangeRequestId,
            change?.Level,
            row.RequestId,
            row.RequestNumber,
            row.Version,
            new TrackingCrewView(row.CrewMemberId, row.CrewName, row.CrewCode),
            row.ServiceType,
            row.Department,
            row.VesselName,
            row.Clinic,
            row.TargetDate,
            row.Priority,
            status,
            row.EscalationOpen,
            submittedBy,
            submittedAt,
            null,
            null,
            time,
            actions);
}

// ---- The store and the service ----

/// <summary>The queue's reads (Infrastructure, Module A2), always for the session's client.</summary>
public interface IApprovalWorklistStore
{
    /// <summary>The pending requests the filter leaves, except the viewer's own; empty without the approve permission.</summary>
    Task<IReadOnlyList<PendingRequestFact>> PendingAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The priority of each of <paramref name="requestIds"/> the filter leaves (the dates by the change's own submission are the caller's).</summary>
    Task<IReadOnlyDictionary<int, MedicalRequestPriority>> PrioritiesAsync(
        IReadOnlyCollection<int> requestIds, ApprovalsFilter filter, CancellationToken cancellationToken);

    /// <summary>One page of a scoped tab in <see cref="RequestScope.Accessible"/>, sorted, with every match counted.</summary>
    Task<(IReadOnlyList<int> Ids, int Total)> PageAsync(ApprovalsListQuery query, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The scoped tabs' counts with the filter applied. Pending is not counted here.</summary>
    Task<ApprovalsCounts> CountsAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>The rows, in any order. Requests outside <see cref="RequestScope.Accessible"/> are left out.</summary>
    Task<IReadOnlyList<ApprovalRequestRow>> RowsAsync(IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken);

    Task<ApprovalsFilterOptionsView> FilterOptionsAsync(RequestScopeViewer viewer, CancellationToken cancellationToken);
}

/// <param name="View">Null with field errors, or when nobody is signed in.</param>
/// <param name="CrewMemberIds">For the access log.</param>
public sealed record ApprovalsListAnswer(
    ApprovalsListView? View, IReadOnlyDictionary<string, string[]>? Errors = null, IReadOnlyList<int>? CrewMemberIds = null, string? Detail = null);

public interface IApprovalWorklistQueries
{
    /// <summary><c>GET approvals/queue</c>.</summary>
    Task<ApprovalsListAnswer> ListAsync(ApprovalsListInput input, CancellationToken cancellationToken);

    /// <summary><c>GET approvals/queue/filters</c>; null when nobody is signed in.</summary>
    Task<ApprovalsFilterOptionsView?> FilterOptionsAsync(CancellationToken cancellationToken);

    /// <summary>Everything the user can decide now, without a filter, so a tile and the Pending tab always agree; empty when nobody is signed in.</summary>
    Task<IReadOnlyList<WorklistEntry>> PendingAsync(CancellationToken cancellationToken);
}

public sealed class ApprovalWorklistService(
    IApprovalWorklistStore store,
    IApprovalQueueStore changes,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IApprovalWorklistQueries
{
    public async Task<ApprovalsListAnswer> ListAsync(ApprovalsListInput input, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId)
        {
            return new ApprovalsListAnswer(null);
        }

        var errors = new FieldErrors();
        if (ApprovalsListQuery.Create(input, errors) is not { } query)
        {
            return new ApprovalsListAnswer(null, errors.ToDictionary());
        }

        var viewer = RequestScopeViewer.From(userId, permissions);
        var canEscalate = permissions.Has(Permissions.MedicalRequestsEscalate);
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var pending = await PendingAsync(query, viewer, calendar, now, cancellationToken);
        var counts = await store.CountsAsync(query.Filter, viewer, cancellationToken) with { Pending = pending.Count };

        IReadOnlyList<ApprovalItemView> items;
        int total;
        if (query.Tab == ApprovalsTab.Pending)
        {
            var page = pending.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList();
            var rows = await RowsAsync([.. page.Select(p => p.RequestId).Distinct()], viewer, cancellationToken);

            // One decided or withdrawn between the two reads has no row to show any more.
            items = [.. page.Where(p => rows.ContainsKey(p.RequestId)).Select(p => p.Change is null
                ? ApprovalWorklist.Request(rows[p.RequestId], viewer, canEscalate, calendar, now)
                : ApprovalWorklist.Change(rows[p.RequestId], p, canEscalate))];
            total = pending.Count;
        }
        else
        {
            (var ids, total) = await store.PageAsync(query, viewer, cancellationToken);
            var rows = await RowsAsync(ids, viewer, cancellationToken);
            items = [.. ids.Where(rows.ContainsKey).Select(id => ApprovalWorklist.Request(rows[id], viewer, canEscalate, calendar, now))];
        }

        return new ApprovalsListAnswer(
            new ApprovalsListView(items, counts, total, query.Page, query.PageSize),
            CrewMemberIds: [.. items.Select(i => i.Crew.Id).Distinct().Order()],
            Detail: ApprovalWorklist.Detail(query, items.Count));
    }

    public async Task<ApprovalsFilterOptionsView?> FilterOptionsAsync(CancellationToken cancellationToken) =>
        currentClient.ClientId is null || currentUser.UserId is not { } userId
            ? null
            : await store.FilterOptionsAsync(RequestScopeViewer.From(userId, permissions), cancellationToken);

    public async Task<IReadOnlyList<WorklistEntry>> PendingAsync(CancellationToken cancellationToken) =>
        currentClient.ClientId is null || currentUser.UserId is not { } userId
            ? []
            : await PendingAsync(
                new ApprovalsListQuery(ApprovalsTab.Pending, new ApprovalsFilter(), ApprovalsSort.Priority, 1, ApprovalsListQuery.DefaultPageSize),
                RequestScopeViewer.From(userId, permissions),
                await calendars.GetAsync(cancellationToken),
                clock.GetUtcNow(),
                cancellationToken);

    private async Task<IReadOnlyList<WorklistEntry>> PendingAsync(
        ApprovalsListQuery query, RequestScopeViewer viewer, WorkingCalendar calendar, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var requests = await store.PendingAsync(query.Filter, viewer, cancellationToken);
        var approver = new Approver(viewer.UserId, await changes.RoleCodesAsync(viewer.UserId, cancellationToken));
        var steps = ApprovalQueue.Pending(approver, await changes.PendingAsync(approver, cancellationToken), [], calendar, now)
            .Where(s => InRange(s.SubmittedAt, query.Filter, calendar))
            .ToList();
        IReadOnlyDictionary<int, MedicalRequestPriority> priorities = steps.Count == 0
            ? new Dictionary<int, MedicalRequestPriority>()
            : await store.PrioritiesAsync([.. steps.Select(s => s.RequestId).Distinct()], query.Filter with { From = null, To = null }, cancellationToken);
        var sort = query.Tab == ApprovalsTab.Pending ? query.Sort : ApprovalsSort.Priority;
        return ApprovalWorklist.Pending(viewer, requests, steps, priorities, sort, calendar, now);
    }

    private static bool InRange(DateTimeOffset? at, ApprovalsFilter filter, WorkingCalendar calendar)
    {
        if (filter is { From: null, To: null })
        {
            return true;
        }

        return at is { } instant && calendar.DateOf(instant) is var day && !(day < filter.From) && !(day > filter.To);
    }

    private async Task<Dictionary<int, ApprovalRequestRow>> RowsAsync(
        IReadOnlyCollection<int> ids, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        ids.Count == 0 ? [] : (await store.RowsAsync(ids, viewer, cancellationToken)).ToDictionary(r => r.RequestId);
}
