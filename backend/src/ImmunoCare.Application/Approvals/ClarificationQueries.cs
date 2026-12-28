using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// What the clarification screens read (medical-request-actions.md, Part 3, decisions 6 to 10): the three tabs, the
// figures, a request's rounds with what changed, and the dialog's choices. Lists never carry the texts.

// ---- The tabs (decision 6) ----

public enum ClarificationsTab
{
    /// <summary>The user's drafts, and the open ones they asked for or can answer.</summary>
    Clarification,

    /// <summary>Every open one in the scope, overdue first.</summary>
    PendingResponse,

    /// <summary>Answered, waiting for a decision.</summary>
    Revised,
}

/// <param name="Filter">As in the queue; the dates are of the submission.</param>
public sealed record ClarificationsListQuery(ClarificationsTab Tab, ApprovalsFilter Filter, int Page, int PageSize)
{
    public const string TabMessage = "The tab must be clarification, pending-response or revised.";

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    public static ClarificationsListQuery? Create(ApprovalsListInput input, FieldErrors errors)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(errors);
        var tab = input.Tab?.Trim().ToLowerInvariant() switch
        {
            null or "" or "clarification" => ClarificationsTab.Clarification,
            "pending-response" => ClarificationsTab.PendingResponse,
            "revised" => ClarificationsTab.Revised,
            _ => (ClarificationsTab?)null,
        };
        if (tab is null)
        {
            errors.Add("tab", TabMessage);
        }

        var filter = ApprovalsListQuery.ReadFilter(input, errors);
        return errors.IsEmpty ? new ClarificationsListQuery(tab!.Value, filter, input.Page ?? 1, input.PageSize ?? ApprovalsListQuery.DefaultPageSize) : null;
    }
}

/// <summary>A clarification of a request that still waits for approval, as the tabs need it.</summary>
/// <param name="Requester">The request's submitter, or its creator.</param>
/// <param name="ReasonName">The reason's name, even if it was deactivated since; its code when it is gone.</param>
/// <param name="SavedAt">When it was last changed: a draft's date.</param>
public sealed record ClarificationFact(
    int Id,
    int RequestId,
    uint Version,
    ClarificationStatus Status,
    int Round,
    string? ReasonCode,
    string? ReasonName,
    int RequestedBy,
    string? RequestedByName,
    IReadOnlyList<int> RecipientUserIds,
    int? Requester,
    MedicalRequestPriority Priority,
    DateTimeOffset? SentAt,
    DateTimeOffset? DueAt,
    DateTimeOffset? AnsweredAt,
    string? AnsweredByName,
    DateTimeOffset SavedAt);

public static class ClarificationItemActions
{
    public const string Respond = "respond";
    public const string Withdraw = "withdraw";

    /// <summary>Continue one's own draft.</summary>
    public const string EditDraft = "edit-draft";
}

/// <summary>A row: the clarification beside its request's queue row. Never the question's or the answer's text.</summary>
/// <param name="Time">Left until the answer is due, in office hours; only while it is open.</param>
public sealed record ClarificationItemView(
    int ClarificationId,
    uint Version,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ClarificationStatus>))] ClarificationStatus Status,
    int Round,
    string? ReasonCode,
    string? ReasonName,
    string? RequestedByName,
    DateTimeOffset? SentAt,
    DateTimeOffset? DueAt,
    ApprovalTimeLeft? Time,
    DateTimeOffset? AnsweredAt,
    string? AnsweredByName,
    IReadOnlyList<string> AllowedActions,
    ApprovalItemView Request);

public sealed record ClarificationsCounts(int Clarification, int PendingResponse, int Revised);

public sealed record ClarificationsListView(IReadOnlyList<ClarificationItemView> Items, ClarificationsCounts Counts, int Total, int Page, int PageSize);

public static class ClarificationTabs
{
    public static bool In(ClarificationsTab tab, ClarificationFact fact, int userId) => tab switch
    {
        ClarificationsTab.Clarification => fact.Status switch
        {
            ClarificationStatus.Draft => fact.RequestedBy == userId,
            ClarificationStatus.Open => fact.RequestedBy == userId || ClarificationRules.MayAnswer(userId, fact.Requester, fact.RecipientUserIds),
            _ => false,
        },
        ClarificationsTab.PendingResponse => fact.Status == ClarificationStatus.Open,
        ClarificationsTab.Revised => fact.Status == ClarificationStatus.Answered,
        _ => throw new ArgumentOutOfRangeException(nameof(tab), tab, null),
    };

    /// <summary>
    /// The tab's rows in order. Open ones by when the answer is due, which puts the overdue ones first; drafts after
    /// them, the newest first. Answered ones as the queue: by priority, then the longest waiting.
    /// </summary>
    public static IReadOnlyList<ClarificationFact> Of(ClarificationsTab tab, IEnumerable<ClarificationFact> facts, int userId)
    {
        var rows = facts.Where(f => In(tab, f, userId));
        return tab == ClarificationsTab.Revised
            ? [.. rows.OrderBy(f => ApprovalWorklist.Rank(f.Priority)).ThenBy(f => f.AnsweredAt).ThenBy(f => f.Id)]
            : [.. rows.OrderBy(f => f.Status == ClarificationStatus.Draft).ThenBy(f => f.DueAt).ThenByDescending(f => f.DueAt is null ? f.SavedAt : default).ThenBy(f => f.Id)];
    }

    public static ClarificationsCounts Counts(IReadOnlyCollection<ClarificationFact> facts, int userId) => new(
        facts.Count(f => In(ClarificationsTab.Clarification, f, userId)),
        facts.Count(f => In(ClarificationsTab.PendingResponse, f, userId)),
        facts.Count(f => In(ClarificationsTab.Revised, f, userId)));

    public static ClarificationItemView Item(
        ClarificationFact fact, ApprovalItemView request, RequestScopeViewer viewer, bool canRespond, WorkingCalendar calendar, DateTimeOffset now)
    {
        var actions = new List<string>();
        switch (fact.Status)
        {
            case ClarificationStatus.Draft when fact.RequestedBy == viewer.UserId:
                actions.Add(ClarificationItemActions.EditDraft);
                break;
            case ClarificationStatus.Open:
                if (canRespond && ClarificationRules.MayAnswer(viewer.UserId, fact.Requester, fact.RecipientUserIds))
                {
                    actions.Add(ClarificationItemActions.Respond);
                }

                if (ApprovalWorklist.CanDecide(MedicalRequestStage.PendingApproval, fact.Requester, viewer))
                {
                    actions.Add(ClarificationItemActions.Withdraw);
                }

                break;
        }

        return new ClarificationItemView(
            fact.Id,
            fact.Version,
            fact.Status,
            fact.Round,
            fact.ReasonCode,
            fact.ReasonName,
            fact.RequestedByName,
            fact.SentAt,
            fact.DueAt,
            fact is { Status: ClarificationStatus.Open, SentAt: { } sent, DueAt: { } due } ? ClarificationTimes.Left(sent, due, calendar, now) : null,
            fact.AnsweredAt,
            fact.AnsweredByName,
            actions,
            request);
    }

    /// <summary>For the access log: the tab and the count, never the search text.</summary>
    public static string Detail(ClarificationsListQuery query, int count)
    {
        var tab = query.Tab == ClarificationsTab.PendingResponse ? "pending response" : query.Tab.ToString().ToLowerInvariant();
        return $"clarifications, {tab}, page {query.Page}{(query.Filter.Text is null ? string.Empty : ", searched")}: {count} {(count == 1 ? "item" : "items")}";
    }
}

// ---- The figures (decision 10) ----

/// <summary>A sent clarification's times for the figures.</summary>
/// <param name="EndedAt">When it was withdrawn, or closed without an answer.</param>
public sealed record ClarificationResponseFact(DateTimeOffset SentAt, DateTimeOffset DueAt, DateTimeOffset? AnsweredAt, DateTimeOffset? EndedAt);

/// <param name="AverageMinutes">Office minutes from sending to the answer; null without an answer in the window.</param>
/// <param name="Answered">How many answers it is taken from.</param>
/// <param name="CompliancePercent">Answered in time ÷ <paramref name="Counted"/>; null when nothing counts yet.</param>
public sealed record ClarificationsDashboardView(
    int Open, int? AverageMinutes, int Answered, int MinutesPerDay, int? CompliancePercent, int Counted, DateTimeOffset CalculatedAt);

public static class ClarificationsDashboardBuilder
{
    public const int WindowDays = 30;

    /// <summary>The start of the last 30 days, today included.</summary>
    public static DateTimeOffset From(WorkingCalendar calendar, DateTimeOffset now) => calendar.StartOf(calendar.DateOf(now).AddDays(1 - WindowDays));

    public static ClarificationsDashboardView Build(IReadOnlyCollection<ClarificationResponseFact> facts, WorkingCalendar calendar, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(calendar);
        var from = From(calendar, now);
        var answered = facts.Where(f => f.AnsweredAt >= from && f.AnsweredAt <= now).ToList();

        // Late without an answer: due in the window, and still waiting then. One withdrawn before it was due is no answer missed.
        var missed = facts.Count(f => f.AnsweredAt is null && f.DueAt >= from && f.DueAt < (f.EndedAt ?? now));
        var counted = answered.Count + missed;
        return new ClarificationsDashboardView(
            facts.Count(f => f.AnsweredAt is null && f.EndedAt is null),
            answered.Count == 0 ? null : (int)Math.Round(answered.Average(f => WorkingHours.Between(calendar, f.SentAt, f.AnsweredAt!.Value).TotalMinutes), MidpointRounding.AwayFromZero),
            answered.Count,
            ApprovalTiming.StepMinutesPerDay,
            counted == 0 ? null : (int)Math.Round(100m * answered.Count(f => f.AnsweredAt <= f.DueAt) / counted, MidpointRounding.AwayFromZero),
            counted,
            now);
    }
}

// ---- One request ----

/// <summary>A request's clarifications, for someone who can open it.</summary>
/// <param name="Sent">With their recipients, oldest first, without drafts.</param>
/// <param name="Draft">The viewer's own.</param>
/// <param name="UserNames">Of everyone the clarifications name.</param>
/// <param name="ReasonNames">By code, deactivated ones included.</param>
/// <param name="OnlyThroughClarification">See <see cref="RequestAccessRules.OnlyThroughClarification"/>.</param>
public sealed record RequestClarificationsData(
    ClarifiableRequest Request,
    IReadOnlyList<RequestClarification> Sent,
    RequestClarification? Draft,
    IReadOnlyDictionary<int, string> UserNames,
    IReadOnlyDictionary<string, string> ReasonNames,
    IReadOnlyList<RevisedFieldFact> FieldChanges,
    IReadOnlyList<RevisedDocumentFact> DocumentChanges,
    bool OnlyThroughClarification);

/// <param name="ThreadId">Its conversation.</param>
/// <param name="Changes">What changed between sending and the answer; null before the answer, and when nothing did.</param>
public sealed record ClarificationRoundView(
    int Id,
    uint Version,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ClarificationStatus>))] ClarificationStatus Status,
    int Round,
    string? ReasonCode,
    string? ReasonName,
    string? RequestedByName,
    IReadOnlyList<string> RecipientNames,
    int ThreadId,
    DateTimeOffset SentAt,
    DateTimeOffset DueAt,
    ApprovalTimeLeft? Time,
    DateTimeOffset? AnsweredAt,
    string? AnsweredByName,
    DateTimeOffset? EndedAt,
    RevisionView? Changes,
    IReadOnlyList<string> AllowedActions);

/// <param name="RoundsLeft">0 suggests an escalation.</param>
/// <param name="CanAsk">The viewer could send one now.</param>
/// <param name="CannotAskCode">Why not, for someone who may approve; null for others.</param>
public sealed record RequestClarificationsView(
    int RequestId, IReadOnlyList<ClarificationRoundView> Rounds, int RoundsLeft, bool CanAsk, string? CannotAskCode, bool SuggestEscalation, [property: JsonIgnore] int CrewMemberId);

/// <summary>What the dialog needs besides <see cref="RequestClarificationsData"/>.</summary>
/// <param name="Responsible">The request's responsible person now.</param>
/// <param name="People">Everyone active who reads communication; <see cref="ClarificationRules.MayReceive"/> chooses.</param>
/// <param name="Requirements">Its requirements and documents, for the missing documents' names.</param>
public sealed record ClarificationOptionsData(
    ClarifiableRequest Request,
    IReadOnlyList<RequestClarification> Sent,
    RequestClarification? Draft,
    IReadOnlyList<NamedCode> Reasons,
    IReadOnlyList<ClarificationPerson> People,
    int? Responsible,
    CoverageType? Coverage,
    string? ClinicName,
    DateOnly? JoiningDate,
    DateOnly TargetCompletion,
    IReadOnlyList<RequirementData> Requirements,
    IReadOnlyList<ReviewDocumentData> Documents,
    IReadOnlyList<ClarificationDraftFileView> DraftFiles);

/// <summary>A file kept with the viewer's own draft.</summary>
public sealed record ClarificationDraftFileView(int Id, string FileName, string DocumentType, long SizeBytes);

public sealed record NamedCode(string Code, string Name);

/// <summary>Where Send To lists a person; each is listed once.</summary>
public enum ClarificationRecipientGroup
{
    Requester,

    /// <summary>A Crewing Officer.</summary>
    DeploymentOfficer,
    ClinicCoordinator,
    Other,
}

public sealed record ClarificationRecipientView(
    int UserId,
    string Name,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ClarificationRecipientGroup>))] ClarificationRecipientGroup Group,
    bool Preselected,
    bool CanRespond);

public sealed record ClarificationDraftView(
    string? ReasonCode, string? Message, IReadOnlyList<int> RecipientUserIds, IReadOnlyList<ClarificationDraftFileView> Files, bool CrewUpdate);

/// <param name="DueAt">When an answer would be due if it were sent now.</param>
/// <param name="TargetWorkingDays">Whole working days from now to the target completion date; 0 once it has passed.</param>
public sealed record ClarificationOptionsView(
    int RequestId,
    uint RequestVersion,
    IReadOnlyList<NamedCode> Reasons,
    IReadOnlyList<ClarificationRecipientView> Recipients,
    int MessageMaxLength,
    int MaxAttachments,
    int ResponseWorkingHours,
    int HoursPerWorkingDay,
    DateTimeOffset DueAt,
    DateOnly TargetCompletion,
    int TargetWorkingDays,
    int Round,
    int RoundsLeft,
    string? CannotAskCode,
    bool CrewUpdateAllowed,
    ClarificationDraftView? Draft,
    [property: JsonIgnore] int CrewMemberId);

public sealed record ClarificationTemplateView(string Text);

public static class ClarificationViews
{
    public static RequestClarificationsView Rounds(
        RequestClarificationsData data,
        RequestScopeViewer viewer,
        bool canRespond,
        Func<DocumentSensitivity, bool> maySee,
        ClarificationSettings settings,
        WorkingCalendar calendar,
        DateTimeOffset now)
    {
        var request = data.Request;
        string? Name(int? userId) => userId is { } id ? data.UserNames.GetValueOrDefault(id) : null;
        var rounds = data.Sent.Select(c =>
        {
            var open = c.Status == ClarificationStatus.Open;
            var actions = new List<string>();
            if (open && canRespond && ClarificationRules.MayAnswer(viewer.UserId, request.Submitter, c.Recipients.Select(r => r.UserId)))
            {
                actions.Add(ClarificationItemActions.Respond);
            }

            if (open && ApprovalWorklist.CanDecide(request.Stage, request.Submitter, viewer))
            {
                actions.Add(ClarificationItemActions.Withdraw);
            }

            var changes = c.AnsweredAt is { } answered
                ? ClarificationRevision.Between(c.SentAt!.Value, answered, data.FieldChanges, data.DocumentChanges, maySee)
                : null;
            return new ClarificationRoundView(
                c.Id,
                c.Version,
                c.Status,
                c.Round,
                c.ReasonCode,
                c.ReasonCode is { } code ? data.ReasonNames.GetValueOrDefault(code, code) : null,
                Name(c.RequestedBy),
                [.. c.Recipients.Select(r => Name(r.UserId)).OfType<string>().Order(StringComparer.CurrentCulture)],
                c.ThreadId!.Value,
                c.SentAt!.Value,
                c.DueAt!.Value,
                open ? ClarificationTimes.Left(c.SentAt.Value, c.DueAt.Value, calendar, now) : null,
                c.AnsweredAt,
                Name(c.AnsweredBy),
                c.EndedAt,
                changes is { Fields.Count: 0, Documents.Count: 0 } ? null : changes,
                actions);
        }).ToList();

        var left = ClarificationRules.RoundsLeft(data.Sent, settings);
        var whyNot = viewer.CanApprove ? ClarificationRules.WhyNot(request, viewer.UserId, data.Sent, settings) : null;
        return new RequestClarificationsView(
            request.Id, rounds, left, viewer.CanApprove && whyNot is null, whyNot, whyNot == ClarificationCodes.Limit, request.CrewMemberId);
    }

    public static ClarificationOptionsView Options(
        ClarificationOptionsData data, int userId, bool crewUpdateAllowed, ClarificationSettings settings, WorkingCalendar calendar, DateTimeOffset now)
    {
        var target = calendar.WorkingTimeInDays(now, calendar.StartOf(data.TargetCompletion.AddDays(1)));
        return new ClarificationOptionsView(
            data.Request.Id,
            data.Request.Version,
            data.Reasons,
            Recipients(data, userId),
            RequestClarification.MessageMaxLength,
            Domain.Communication.CommunicationMessageAttachment.MaxPerMessage,
            settings.ResponseWorkingHours,
            WorkingHours.PerDay,
            WorkingHours.Add(calendar, now, settings.ResponseWorkingHours),
            data.TargetCompletion,
            (int)Math.Max(0, Math.Floor(target)),
            ClarificationRules.RoundsUsed(data.Sent) + 1,
            ClarificationRules.RoundsLeft(data.Sent, settings),
            ClarificationRules.WhyNot(data.Request, userId, data.Sent, settings),
            crewUpdateAllowed,
            data.Draft is { } draft
                ? new ClarificationDraftView(draft.ReasonCode, draft.DraftMessage, [.. draft.Recipients.Select(r => r.UserId)], data.DraftFiles, draft.DraftCrewUpdate)
                : null,
            data.Request.CrewMemberId);
    }

    /// <summary>Everyone it may be sent to, by group and name. The requester is preselected, and the responsible person when a Crewing Officer.</summary>
    public static IReadOnlyList<ClarificationRecipientView> Recipients(ClarificationOptionsData data, int askedBy) =>
    [
        .. data.People
            .Where(p => ClarificationRules.MayReceive(p, data.Request, askedBy))
            .Select(p =>
            {
                var group = p.UserId == data.Request.Submitter ? ClarificationRecipientGroup.Requester
                    : p.RoleCodes.Contains(SystemRoles.CrewingOfficer) ? ClarificationRecipientGroup.DeploymentOfficer
                    : p.RoleCodes.Contains(SystemRoles.ClinicCoordinator) ? ClarificationRecipientGroup.ClinicCoordinator
                    : ClarificationRecipientGroup.Other;
                var preselected = group == ClarificationRecipientGroup.Requester
                    || (group == ClarificationRecipientGroup.DeploymentOfficer && p.UserId == data.Responsible);
                return new ClarificationRecipientView(p.UserId, p.Name, group, preselected, p.CanRespond);
            })
            .OrderBy(p => p.Group).ThenBy(p => p.Name, StringComparer.CurrentCulture).ThenBy(p => p.UserId),
    ];

    public static string Template(ClarificationOptionsData data, string reasonCode) => ClarificationTemplates.Text(
        reasonCode,
        new ClarificationTemplateFacts(
            data.Request.RequestNumber,
            data.Coverage,
            data.ClinicName,
            data.JoiningDate,
            data.TargetCompletion,
            ClarificationTemplates.DocumentsToName(data.Requirements, data.Documents)));
}

// ---- The store and the service ----

/// <summary>The clarifications' reads (Infrastructure), always for the session's client.</summary>
public interface IClarificationReadStore
{
    /// <summary>
    /// The open and answered clarifications of pending requests in <see cref="RequestScope.Accessible"/> that the filter
    /// leaves, and the viewer's own drafts on them.
    /// </summary>
    Task<IReadOnlyList<ClarificationFact>> ActiveAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>In the same scope, whatever became of the request: those still open, and those answered or due since <paramref name="from"/>.</summary>
    Task<IReadOnlyList<ClarificationResponseFact>> ResponsesAsync(RequestScopeViewer viewer, DateTimeOffset from, CancellationToken cancellationToken);

    /// <summary>Null when the viewer can't open the request, or it is a draft.</summary>
    Task<RequestClarificationsData?> OfRequestAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken);

    /// <summary>Null when the viewer can't open the request, or it is a draft.</summary>
    Task<ClarificationOptionsData?> OptionsAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken);
}

/// <param name="View">Null with field errors, or when nobody is signed in.</param>
/// <param name="CrewMemberIds">For the access log.</param>
public sealed record ClarificationsListAnswer(
    ClarificationsListView? View, IReadOnlyDictionary<string, string[]>? Errors = null, IReadOnlyList<int>? CrewMemberIds = null, string? Detail = null);

/// <param name="MissingPermission">For the 403 and the access log; otherwise a null value is a 404.</param>
public sealed record ClarificationAnswer<T>(T? Value, string? MissingPermission = null, IReadOnlyDictionary<string, string[]>? Errors = null)
    where T : class;

public interface IClarificationQueries
{
    /// <summary><c>GET approvals/clarifications</c>.</summary>
    Task<ClarificationsListAnswer> ListAsync(ApprovalsListInput input, CancellationToken cancellationToken);

    /// <summary><c>GET approvals/clarifications/dashboard</c>, kept for a minute per user; null when nobody is signed in.</summary>
    Task<ClarificationsDashboardView?> DashboardAsync(bool fresh, CancellationToken cancellationToken);

    /// <summary><c>GET medical-requests/{id}/clarifications</c>, for anyone who can open the request.</summary>
    Task<RequestClarificationsView?> OfRequestAsync(int requestId, CancellationToken cancellationToken);

    /// <summary><c>GET …/clarifications/options</c>; needs what asking needs.</summary>
    Task<ClarificationAnswer<ClarificationOptionsView>> OptionsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary><c>GET …/clarifications/template</c>; needs what asking needs.</summary>
    Task<ClarificationAnswer<ClarificationTemplateView>> TemplateAsync(int requestId, string? reasonCode, CancellationToken cancellationToken);
}

public sealed class ClarificationQueryService(
    IClarificationReadStore store,
    IApprovalWorklistStore requests,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    ClarificationSettings settings,
    TimeProvider clock) : IClarificationQueries
{
    private sealed record Key(int ClientId, int UserId, bool CanApprove, bool CanViewTeam, bool CanViewAll, DateOnly Today);

    public async Task<ClarificationsListAnswer> ListAsync(ApprovalsListInput input, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return new ClarificationsListAnswer(null);
        }

        var errors = new FieldErrors();
        if (ClarificationsListQuery.Create(input, errors) is not { } query)
        {
            return new ClarificationsListAnswer(null, errors.ToDictionary());
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();

        // Few wait at once, so the tabs are sorted and counted here; only one page's requests are read.
        var facts = await store.ActiveAsync(query.Filter, viewer, cancellationToken);
        var ordered = ClarificationTabs.Of(query.Tab, facts, viewer.UserId);
        var page = ordered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToList();
        var rows = page.Count == 0
            ? []
            : (await requests.RowsAsync([.. page.Select(f => f.RequestId).Distinct()], viewer, cancellationToken)).ToDictionary(r => r.RequestId);
        var canEscalate = permissions.Has(Permissions.MedicalRequestsEscalate);
        List<ClarificationItemView> items =
        [
            .. page.Where(f => rows.ContainsKey(f.RequestId)).Select(f => ClarificationTabs.Item(
                f, ApprovalWorklist.Request(rows[f.RequestId], viewer, canEscalate, calendar, now), viewer, CanRespond, calendar, now)),
        ];
        return new ClarificationsListAnswer(
            new ClarificationsListView(items, ClarificationTabs.Counts(facts, viewer.UserId), ordered.Count, query.Page, query.PageSize),
            CrewMemberIds: [.. items.Select(i => i.Request.Crew.Id).Distinct().Order()],
            Detail: ClarificationTabs.Detail(query, items.Count));
    }

    public async Task<ClarificationsDashboardView?> DashboardAsync(bool fresh, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return null;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        return await cache.GetAsync(
            new Key(currentClient.ClientId!.Value, viewer.UserId, viewer.CanApprove, viewer.CanViewTeam, viewer.CanViewAll, calendar.DateOf(now)),
            async () => ClarificationsDashboardBuilder.Build(
                await store.ResponsesAsync(viewer, ClarificationsDashboardBuilder.From(calendar, now), cancellationToken), calendar, now),
            fresh);
    }

    public async Task<RequestClarificationsView?> OfRequestAsync(int requestId, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer || await store.OfRequestAsync(requestId, viewer, cancellationToken) is not { } data)
        {
            return null;
        }

        return ClarificationViews.Rounds(
            data, viewer, CanRespond, sensitivity => MaySee(sensitivity, data.OnlyThroughClarification), settings, await calendars.GetAsync(cancellationToken), clock.GetUtcNow());
    }

    public async Task<ClarificationAnswer<ClarificationOptionsView>> OptionsAsync(int requestId, CancellationToken cancellationToken)
    {
        var (missing, viewer, data) = await OpenAsync(requestId, cancellationToken);
        return data is null
            ? new ClarificationAnswer<ClarificationOptionsView>(null, missing)
            : new ClarificationAnswer<ClarificationOptionsView>(ClarificationViews.Options(
                data,
                viewer!.UserId,
                permissions.Has(Permissions.MedicalRequestsSendExternalUpdate),
                settings,
                await calendars.GetAsync(cancellationToken),
                clock.GetUtcNow()));
    }

    public async Task<ClarificationAnswer<ClarificationTemplateView>> TemplateAsync(int requestId, string? reasonCode, CancellationToken cancellationToken)
    {
        var (missing, _, data) = await OpenAsync(requestId, cancellationToken);
        if (data is null)
        {
            return new ClarificationAnswer<ClarificationTemplateView>(null, missing);
        }

        if (data.Reasons.FirstOrDefault(r => string.Equals(r.Code, reasonCode, StringComparison.Ordinal)) is not { } reason)
        {
            var errors = new FieldErrors();
            errors.Add("reason", ClarificationCommandService.ReasonRequired);
            return new ClarificationAnswer<ClarificationTemplateView>(null, Errors: errors.ToDictionary());
        }

        return new ClarificationAnswer<ClarificationTemplateView>(new ClarificationTemplateView(ClarificationViews.Template(data, reason.Code)));
    }

    private bool CanRespond => permissions.Has(Permissions.MedicalRequestsRespondClarification) && permissions.Has(Permissions.MedicalRequestsViewCommunication);

    private RequestScopeViewer? Viewer() =>
        currentClient.ClientId is null || currentUser.UserId is not { } userId ? null : RequestScopeViewer.From(userId, permissions);

    private async Task<(string? Missing, RequestScopeViewer? Viewer, ClarificationOptionsData? Data)> OpenAsync(int requestId, CancellationToken cancellationToken)
    {
        if (Viewer() is not { } viewer)
        {
            return (null, null, null);
        }

        foreach (var needed in new[] { Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewCommunication })
        {
            if (!permissions.Has(needed))
            {
                return (needed, viewer, null);
            }
        }

        return (null, viewer, await store.OptionsAsync(requestId, viewer, cancellationToken));
    }

    /// <summary>As <see cref="ClinicalAccess.CanRead"/>; nothing clinical for someone who sees the request only because they were asked (X-20).</summary>
    private bool MaySee(DocumentSensitivity sensitivity, bool onlyThroughClarification) => sensitivity switch
    {
        DocumentSensitivity.Standard => true,
        _ when onlyThroughClarification => false,
        DocumentSensitivity.Clinical => permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments),
        _ => permissions.Has(Permissions.MedicalRequestsViewClearance) || permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments),
    };
}
