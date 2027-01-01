using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// Record Requests (record-requests.md): the update requests and the record updates in one list. It only reads them, and
// never holds a value of a record.

// ---- What is asked ----

/// <summary>The list's parameters as they arrive; everything is optional.</summary>
public sealed record RecordRequestInput
{
    /// <summary><c>mine</c> (the default), <c>open</c> or <c>closed</c>.</summary>
    public string? View { get; init; }

    /// <summary><c>request</c> or <c>update</c>.</summary>
    public string? Kind { get; init; }

    /// <summary>A reason's code.</summary>
    public string? Reason { get; init; }

    /// <summary>A user's id. Only update requests are assigned to somebody, so record updates are left out.</summary>
    public int? Assignee { get; init; }

    /// <summary>The id of the crew member's current vessel, or <c>none</c>.</summary>
    public string? Vessel { get; init; }

    /// <summary>Only those whose date has passed.</summary>
    public bool? Overdue { get; init; }

    /// <summary>Crew ID or name.</summary>
    public string? Q { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public enum RecordRequestView
{
    Mine,
    Open,
    Closed,
}

public enum RecordRequestKind
{
    Request,
    Update,
}

/// <summary>A checked question.</summary>
public sealed record RecordRequestQuery(
    RecordRequestView View,
    RecordRequestKind? Kind = null,
    string? Reason = null,
    int? AssigneeId = null,
    int? VesselId = null,
    bool NoVessel = false,
    bool Overdue = false,
    string? Text = null,
    int Page = 1,
    int PageSize = RecordRequestQuery.DefaultPageSize)
{
    public const int DefaultPageSize = 20;
    public const int MaxPageSize = 100;
    public const string WithoutVessel = "none";

    private static readonly IReadOnlyDictionary<string, RecordRequestView> Views =
        Enum.GetValues<RecordRequestView>().ToDictionary(v => v.ToString().ToLowerInvariant(), v => v, StringComparer.OrdinalIgnoreCase);

    private static readonly IReadOnlyDictionary<string, RecordRequestKind> Kinds =
        Enum.GetValues<RecordRequestKind>().ToDictionary(k => k.ToString().ToLowerInvariant(), k => k, StringComparer.OrdinalIgnoreCase);

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    public static RecordRequestQuery? Create(RecordRequestInput input, FieldErrors errors)
    {
        var view = CrewRecordListQuery.Known(input.View, "view", Views, errors) ?? RecordRequestView.Mine;
        var kind = CrewRecordListQuery.Known(input.Kind, "kind", Kinds, errors);
        var text = TrackingListQuery.Text(input.Q, "q", errors);
        var reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim();
        if (reason?.Length > RecordUpdateReason.CodeMaxLength)
        {
            errors.Add("reason", "This reason isn't known.");
        }

        var vessel = input.Vessel?.Trim();
        var (none, vesselId) = (string.Equals(vessel, WithoutVessel, StringComparison.OrdinalIgnoreCase), 0);
        if (!string.IsNullOrEmpty(vessel) && !none && !(int.TryParse(vessel, NumberStyles.None, CultureInfo.InvariantCulture, out vesselId) && vesselId > 0))
        {
            errors.Add("vessel", "Use a vessel's id, or none.");
        }

        TrackingListQuery.CheckPage(input.Page, errors);
        if (input.PageSize is < 1 or > MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {MaxPageSize}.");
        }

        return errors.IsEmpty
            ? new RecordRequestQuery(
                view, kind, reason, input.Assignee, vesselId > 0 ? vesselId : null, none, input.Overdue == true, text, input.Page ?? 1, input.PageSize ?? DefaultPageSize)
            : null;
    }
}

/// <summary>Who looks, and when.</summary>
/// <param name="Clinical">Without it, record updates are left out of everything (D2).</param>
/// <param name="Today">On the company's calendar.</param>
/// <param name="RejectedSince">An own update that was rejected after this is still "for me" (D4).</param>
public sealed record RecordRequestViewer(int UserId, bool Clinical, DateOnly Today, DateTimeOffset RejectedSince);

// ---- What the store answers ----

/// <summary>One row, of either kind. Exactly one of the two statuses is set.</summary>
/// <param name="Subject">The certificate's type. Null for an update request, an examination, or a draft that hasn't chosen one yet.</param>
/// <param name="AboutExamination">A record update of an examination.</param>
/// <param name="RequestedBy">Who asked, or who prepared the update.</param>
public sealed record RecordRequestFact(
    int Id,
    int CrewId,
    string EmployeeNumber,
    string CrewName,
    bool CrewActive,
    string? VesselName,
    string ReasonName,
    DateOnly? DueOn,
    int? RequestedBy,
    string? RequestedByName,
    DateTimeOffset RequestedAt,
    string? ClosedByName,
    DateTimeOffset? ClosedAt,
    uint Version,
    RecordUpdateStatus? RequestStatus = null,
    string? AssigneeName = null,
    int? AssigneeId = null,
    RecordChangeStatus? UpdateStatus = null,
    string? Number = null,
    RecordChangeType? ChangeType = null,
    RecordChangePriority? Priority = null,
    string? Subject = null,
    bool AboutExamination = false);

public sealed record RecordRequestPage(IReadOnlyList<RecordRequestFact> Rows, int Total);

/// <summary>The reads (Infrastructure), limited to the session's company by the query filter.</summary>
public interface IRecordRequestStore
{
    Task<RecordRequestPage> ListAsync(RecordRequestQuery query, RecordRequestViewer viewer, CancellationToken cancellationToken);

    /// <summary>The same rows <see cref="ListAsync"/> would list, counted, so a tile can't disagree with its list.</summary>
    Task<int> CountAsync(RecordRequestQuery query, RecordRequestViewer viewer, CancellationToken cancellationToken);

    /// <summary>Every user who can be asked now, or was asked before.</summary>
    Task<IReadOnlyList<NamedReference>> AssigneesAsync(CancellationToken cancellationToken);
}

// ---- Views ----

/// <param name="Kind"><c>request</c> or <c>update</c>.</param>
/// <param name="Number">A record update's, once it is submitted.</param>
/// <param name="CrewActive">False when the crew member has left: their record can't be opened from here.</param>
/// <param name="About">A record update's: <c>examination</c> or <c>certificate</c>.</param>
/// <param name="ChangeType">A record update's: <c>update</c>, <c>add</c>, <c>correct</c> or <c>end-use</c>.</param>
/// <param name="Status"><c>draft</c>, <c>open</c>, <c>waiting</c>, <c>done</c>, <c>rejected</c> or <c>cancelled</c>.</param>
/// <param name="Overdue">Not finished, and its date has passed. On the day itself it isn't.</param>
/// <param name="Version">An update request's: send it with a change.</param>
/// <param name="CanStart">Start the record update that was asked for.</param>
/// <param name="CanOpen">Open or continue the record update.</param>
public sealed record RecordRequestRowView(
    string Kind,
    int Id,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Number,
    int CrewId,
    string EmployeeNumber,
    string CrewName,
    bool CrewActive,
    string? VesselName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? About,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Subject,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ChangeType,
    string ReasonName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Priority,
    string Status,
    bool Overdue,
    DateOnly? DueOn,
    string? RequestedByName,
    DateTimeOffset RequestedAt,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NamedReference? Assignee,
    string? ClosedByName,
    DateTimeOffset? ClosedAt,
    uint Version,
    bool CanStart,
    bool CanOpen,
    bool CanComplete,
    bool CanCancel,
    bool CanReassign);

public sealed record RecordRequestListView(IReadOnlyList<RecordRequestRowView> Items, int Total, int Page, int PageSize);

/// <param name="Overdue">Of the open ones.</param>
public sealed record RecordRequestCountsView(int Mine, int Open, int Overdue);

/// <param name="Assignees">The filter's: also people who can no longer be asked.</param>
/// <param name="Assignable">Who a request can be given to now.</param>
/// <param name="Kinds">The kinds this user gets to see.</param>
/// <param name="WaitingForMyApproval">Record updates in Approvals that wait for this user's decision.</param>
public sealed record RecordRequestOptionsView(
    RecordRequestCountsView Counts,
    int WaitingForMyApproval,
    IReadOnlyList<string> Kinds,
    IReadOnlyList<RecordUpdateReasonView> Reasons,
    IReadOnlyList<NamedReference> Assignees,
    IReadOnlyList<NamedReference> Assignable,
    IReadOnlyList<NamedReference> Vessels);

/// <param name="View">Null with <paramref name="Errors"/> or <paramref name="MissingPermission"/>.</param>
/// <param name="Used">For the access log: the view, and whether something was searched. Never the text.</param>
public sealed record RecordRequestAnswer(
    RecordRequestListView? View, IReadOnlyDictionary<string, string[]>? Errors = null, string? MissingPermission = null, string Used = "");

public static class RecordRequestRules
{
    public const string RequestKind = "request";
    public const string UpdateKind = "update";

    /// <summary>How long an own rejected update stays in "For me".</summary>
    public const int RejectedDays = 30;

    /// <summary>One wording for both kinds (D3).</summary>
    public static string StatusOf(RecordRequestFact fact) => fact switch
    {
        { RequestStatus: RecordUpdateStatus.Open } => "open",
        { RequestStatus: RecordUpdateStatus.Fulfilled } => "done",
        { RequestStatus: RecordUpdateStatus.Cancelled } => "cancelled",
        { UpdateStatus: RecordChangeStatus.Draft } => "draft",
        { UpdateStatus: RecordChangeStatus.PendingApproval } => "waiting",
        { UpdateStatus: RecordChangeStatus.Applied } => "done",
        { UpdateStatus: RecordChangeStatus.Rejected } => "rejected",
        { UpdateStatus: RecordChangeStatus.Withdrawn } => "cancelled",
        _ => throw new InvalidOperationException("A row needs exactly one status."),
    };

    public static RecordRequestRowView Row(RecordRequestFact fact, int userId, DateOnly today, ICurrentPermissions permissions)
    {
        var status = StatusOf(fact);
        var request = fact.RequestStatus is not null;
        var (open, own) = (status == "open", fact.RequestedBy == userId);
        var edits = permissions.Has(Permissions.CrewRecordsEdit);
        var updates = permissions.Has(Permissions.CrewRecordsRequestUpdate) && permissions.Has(Permissions.CrewRecordsViewClinical);
        return new RecordRequestRowView(
            request ? RequestKind : UpdateKind,
            fact.Id,
            fact.Number,
            fact.CrewId,
            fact.EmployeeNumber,
            fact.CrewName,
            fact.CrewActive,
            fact.VesselName,
            request ? null : fact.AboutExamination ? "examination" : "certificate",
            fact.Subject,
            fact.ChangeType is { } type ? RecordChangeNames.Of(type) : null,
            fact.ReasonName,
            fact.Priority is { } priority ? RecordChangeNames.Of(priority) : null,
            status,
            status is "open" or "draft" or "waiting" && fact.DueOn < today,
            fact.DueOn,
            fact.RequestedByName,
            fact.RequestedAt,
            fact.AssigneeId is { } assignee ? new NamedReference(assignee, fact.AssigneeName ?? "") : null,
            fact.ClosedByName,
            fact.ClosedAt,
            fact.Version,
            CanStart: open && fact.CrewActive && updates,
            // The update's own page decides. A draft is only its author's.
            CanOpen: !request && (own || (edits && status != "draft")),
            CanComplete: open && edits,
            CanCancel: open && (edits || own),
            CanReassign: open && (edits || own));
    }
}

public interface IRecordRequestQueries
{
    Task<RecordRequestAnswer> ListAsync(RecordRequestInput input, CancellationToken cancellationToken);

    Task<RecordRequestOptionsView> OptionsAsync(CancellationToken cancellationToken);
}

public sealed class RecordRequestQueryService(
    IRecordRequestStore store,
    ICrewRecordStore records,
    IRecordChanges changes,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRecordRequestQueries
{
    public async Task<RecordRequestAnswer> ListAsync(RecordRequestInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (RecordRequestQuery.Create(input, errors) is not { } query)
        {
            return new RecordRequestAnswer(null, errors.ToDictionary());
        }

        var viewer = await ViewerAsync(cancellationToken);
        if (query.Kind == RecordRequestKind.Update && !viewer.Clinical)
        {
            return new RecordRequestAnswer(null, MissingPermission: Permissions.CrewRecordsViewClinical);
        }

        var page = await store.ListAsync(query, viewer, cancellationToken);
        return new RecordRequestAnswer(
            new RecordRequestListView([.. page.Rows.Select(r => RecordRequestRules.Row(r, viewer.UserId, viewer.Today, permissions))], page.Total, query.Page, query.PageSize),
            Used: $"{query.View.ToString().ToLowerInvariant()}{(query.Text is null ? "" : ", searched")}");
    }

    public async Task<RecordRequestOptionsView> OptionsAsync(CancellationToken cancellationToken)
    {
        var viewer = await ViewerAsync(cancellationToken);
        Task<int> Count(RecordRequestView view, bool overdue = false) => store.CountAsync(new RecordRequestQuery(view, Overdue: overdue), viewer, cancellationToken);
        var counts = new RecordRequestCountsView(
            await Count(RecordRequestView.Mine), await Count(RecordRequestView.Open), await Count(RecordRequestView.Open, overdue: true));
        var update = await records.UpdateOptionsAsync(cancellationToken);
        return new RecordRequestOptionsView(
            counts,
            viewer.Clinical ? (await changes.ApprovalsAsync(decided: false, cancellationToken))?.Pending ?? 0 : 0,
            viewer.Clinical ? [RecordRequestRules.RequestKind, RecordRequestRules.UpdateKind] : [RecordRequestRules.RequestKind],
            update.Reasons,
            await store.AssigneesAsync(cancellationToken),
            update.Assignees,
            (await records.FilterOptionsAsync(cancellationToken)).Vessels);
    }

    private async Task<RecordRequestViewer> ViewerAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return new RecordRequestViewer(
            currentUser.UserId ?? throw new InvalidOperationException("Record requests need a signed-in user."),
            permissions.Has(Permissions.CrewRecordsViewClinical),
            (await calendars.GetAsync(cancellationToken)).DateOf(now),
            now.AddDays(-RecordRequestRules.RejectedDays));
    }
}
