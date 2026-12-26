using System.Globalization;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Auditing;

// The Audit Trail tab (medical-request-audit-communication.md, Part A; contract in medical-request-detail.md, section 18).

/// <summary>The app an action came through (A1.1), from the signed-in token's OIDC client.</summary>
public static class EventChannels
{
    /// <summary>
    /// The channel of the current call: System without a user; WebPortal for the frontend's client; Api for any other
    /// client (a clinic portal or mobile app gets its own value when it gets its own client).
    /// </summary>
    public static EventChannel Resolve(int? userId, string? oidcClientId, string webPortalClientId)
    {
        if (userId is null)
        {
            return EventChannel.System;
        }

        return string.Equals(oidcClientId, webPortalClientId, StringComparison.Ordinal) ? EventChannel.WebPortal : EventChannel.Api;
    }
}

/// <summary>
/// A journal row to write (A1). Parameters take only safe kinds of value: strings that are codes or keys, whole numbers,
/// booleans, dates, times, and lists of those. Anything else is refused, so nothing richer slips in by accident.
/// </summary>
/// <param name="Sensitivity">Overrides the catalog's default; document events pass the document's.</param>
/// <param name="ActorUserId">The user; defaults to the signed-in user, null for the system.</param>
public sealed record RequestEventDraft(
    int RequestId,
    string ActionCode,
    IReadOnlyDictionary<string, object?> Parameters,
    EventSensitivity? Sensitivity = null,
    ExternalContactKind? OnBehalfOfKind = null,
    int? OnBehalfOfId = null,
    MessageSource? Source = null)
{
    public static RequestEventDraft Of(int requestId, string actionCode, params (string Name, object? Value)[] parameters) =>
        new(requestId, actionCode, parameters.Where(p => p.Value is not null).ToDictionary(p => p.Name, p => p.Value, StringComparer.Ordinal));

    /// <summary>The parameters as the stored JSON object; throws for a value of a kind the journal doesn't take.</summary>
    public string ParametersJson()
    {
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            foreach (var (name, value) in Parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                if (value is null)
                {
                    continue;
                }

                writer.WritePropertyName(name);
                WriteValue(writer, name, value);
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(output.ToArray());
    }

    private static void WriteValue(Utf8JsonWriter writer, string name, object value)
    {
        switch (value)
        {
            case string text:
                writer.WriteStringValue(text);
                break;
            case int number:
                writer.WriteNumberValue(number);
                break;
            case long number:
                writer.WriteNumberValue(number);
                break;
            case bool flag:
                writer.WriteBooleanValue(flag);
                break;
            case DateOnly date:
                writer.WriteStringValue(date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
                break;
            case TimeOnly time:
                writer.WriteStringValue(time.ToString("HH:mm", CultureInfo.InvariantCulture));
                break;
            case Enum code:
                writer.WriteStringValue(code.ToString());
                break;
            case System.Collections.IEnumerable items:
                writer.WriteStartArray();
                foreach (var item in items)
                {
                    if (item is not null)
                    {
                        WriteValue(writer, name, item);
                    }
                }

                writer.WriteEndArray();
                break;
            default:
                throw new ArgumentException($"Journal parameter '{name}' has a {value.GetType().Name}; only codes, numbers, dates and lists are allowed.", name);
        }
    }
}

/// <summary>
/// Adds a row to the request journal inside the current unit of work (A1). The row is linked into the client's chain and
/// saved with the caller's other changes, so success is recorded atomically (Module 2).
/// </summary>
public interface IRequestJournal
{
    void Append(RequestEventDraft draft);
}

/// <summary>The change keys of request versions (A3); the browser's keys are <c>medicalRequests.detail.audit.versions.{key}</c>.</summary>
public static class RequestVersionChanges
{
    public const string Submitted = "submitted";
    public const string Edited = "edited";
    public const string ScheduleConfirmed = "schedule-confirmed";
    public const string Rescheduled = "rescheduled";

    /// <summary>An edit that changes the coverage, alone or with other fields (request actions, decision 6).</summary>
    public const string CoverageChanged = "coverage-changed";
}

/// <summary>The version rule (A3): v1.0 at submission, then +0.1 for each change to the request's data; the minor number keeps counting.</summary>
public static class RequestVersions
{
    /// <summary>The version after <paramref name="last"/>: 1.0 for the first.</summary>
    public static (int Major, int Minor) Next((int Major, int Minor)? last) => last is { } version ? (version.Major, version.Minor + 1) : (1, 0);

    /// <summary>"1.0", "1.9", "1.10".</summary>
    public static string Format(int major, int minor) => string.Create(CultureInfo.InvariantCulture, $"{major}.{minor}");

    /// <summary>The field keys a schedule change names (the browser labels them).</summary>
    public static IReadOnlyList<string> ScheduleFields(bool clinicChanged, bool appointmentChanged)
    {
        var fields = new List<string>();
        if (clinicChanged)
        {
            fields.Add("clinic");
        }

        if (appointmentChanged)
        {
            fields.Add("appointment");
        }

        return fields;
    }
}

/// <summary>One journal row as the access log rail groups it.</summary>
/// <param name="Roles">The row's role snapshot (<see cref="MedicalRequestEvent.ActorRoles"/>).</param>
public sealed record AccessLogRow(
    int UserId, DateTimeOffset OccurredAt, string ActionCode, RequestEventCategory Category, EventSensitivity Sensitivity, string? Roles = null);

/// <summary>One line of the access log rail: a user's actions of one kind on one day (A6).</summary>
/// <param name="Roles">The user's roles at the last of them.</param>
public sealed record AccessLogGroup(DateOnly Date, int UserId, AccessAction Action, int Count, DateTimeOffset LastAt, string? Roles = null);

/// <summary>The access log rail's grouping (A5, A6): per user, per day on the client's calendar and per action; newest first.</summary>
public static class AccessLogGrouping
{
    public static IReadOnlyList<AccessLogGroup> Group(IEnumerable<AccessLogRow> rows, AuditViewer viewer, TimeZoneInfo zone) =>
        rows
            .Where(row => RequestEventRenderer.IsVisible(row.Category, row.Sensitivity, viewer))
            .Select(row => (row, definition: RequestEventCatalog.Find(row.ActionCode)))
            .Where(item => item.definition is not null)
            .GroupBy(item => (
                Date: DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(item.row.OccurredAt, zone).DateTime),
                item.row.UserId,
                item.definition!.Action))
            .Select(group =>
            {
                var last = group.MaxBy(item => item.row.OccurredAt).row;
                return new AccessLogGroup(group.Key.Date, group.Key.UserId, group.Key.Action, group.Count(), last.OccurredAt, last.Roles);
            })
            .OrderByDescending(group => group.Date)
            .ThenByDescending(group => group.LastAt)
            .ThenBy(group => group.UserId)
            .ToList();
}

/// <summary>The audit list's filters, as the endpoint gets them (section 18.1).</summary>
/// <param name="From">First day, on the client's calendar.</param>
/// <param name="To">Last day, included.</param>
/// <param name="WithoutAccess">Leaves out who opened the request, whatever the viewer may see (View Tracking's activity log).</param>
public sealed record AuditListFilter(
    string? Category, DateOnly? From, DateOnly? To, string? Search, int Page = 1, int PageSize = AuditListQuery.DefaultPageSize, bool WithoutAccess = false);

/// <summary>The audit list's query for the store: times in UTC, and what the viewer may see decided already.</summary>
/// <param name="FromUtc">Inclusive.</param>
/// <param name="ToUtc">Exclusive.</param>
/// <param name="Search">Lower-case; matched against <see cref="MedicalRequestEvent.SearchText"/>.</param>
public sealed record AuditListQuery(
    RequestEventCategory? Category,
    DateTimeOffset? FromUtc,
    DateTimeOffset? ToUtc,
    string? Search,
    bool IncludeFinancial,
    bool IncludeAccess,
    int Page,
    int PageSize)
{
    public const int DefaultPageSize = 25;
    public const int MaxPageSize = 100;
    public const int MaxSearchLength = 100;

    /// <summary>
    /// The store query for a filter: null (the endpoint answers 400) for an unknown category, one this viewer may not filter
    /// by, or a start date after the end date.
    /// </summary>
    public static AuditListQuery? From(AuditListFilter filter, AuditViewer viewer, TimeZoneInfo zone)
    {
        RequestEventCategory? category = null;
        if (!string.IsNullOrWhiteSpace(filter.Category))
        {
            if (!Enum.TryParse<RequestEventCategory>(filter.Category, ignoreCase: true, out var parsed) || int.TryParse(filter.Category, out _))
            {
                return null;
            }

            // Only a category the answer lists for this viewer (section 18.2): Cost needs ViewCost, Access ViewAccessLog.
            if (!AuditCategories.For(viewer).Contains(parsed.ToString()))
            {
                return null;
            }

            category = parsed;
        }

        if (filter.From is { } first && filter.To is { } last && first > last)
        {
            return null;
        }

        var search = filter.Search?.Trim().ToLowerInvariant();
        if (search?.Length > MaxSearchLength)
        {
            search = search[..MaxSearchLength];
        }

        return new AuditListQuery(
            category,
            filter.From is { } from ? StartOfDay(from, zone) : null,
            filter.To is { } to ? StartOfDay(to.AddDays(1), zone) : null,
            string.IsNullOrEmpty(search) ? null : search,
            IncludeFinancial: viewer.CanViewCost,
            IncludeAccess: viewer.CanViewAccessLog && !filter.WithoutAccess,
            Page: Math.Max(1, filter.Page),
            PageSize: Math.Clamp(filter.PageSize, 1, MaxPageSize));
    }

    private static DateTimeOffset StartOfDay(DateOnly date, TimeZoneInfo zone)
    {
        var local = date.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToUniversalTime();
    }
}

/// <summary>The categories the viewer may filter by (section 18.2), in the filter's order.</summary>
public static class AuditCategories
{
    public static IReadOnlyList<string> For(AuditViewer viewer) =>
        Enum.GetValues<RequestEventCategory>()
            .Where(category => category switch
            {
                RequestEventCategory.Cost => viewer.CanViewCost,
                RequestEventCategory.Access => viewer.CanViewAccessLog,
                _ => true,
            })
            .Select(category => category.ToString())
            .ToList();
}

/// <summary>Reads the journal and versions of one request (Module 2). Call only for a request the viewer may open.</summary>
public interface IRequestAuditStore
{
    /// <summary>One page of the request's rows, newest first (time, then id), with the number of matching rows.</summary>
    Task<(IReadOnlyList<MedicalRequestEvent> Rows, int Total)> ListAsync(int requestId, AuditListQuery query, CancellationToken cancellationToken);

    /// <summary>Every version, newest first.</summary>
    Task<IReadOnlyList<MedicalRequestVersion>> VersionsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The rows with a user, for the access log rail.</summary>
    Task<IReadOnlyList<AccessLogRow>> ActorRowsAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>When the client's journal began recording live (its first row that wasn't backfilled); null before.</summary>
    Task<DateTimeOffset?> JournalStartedAsync(CancellationToken cancellationToken);

    /// <summary>The clinic, document type and reason names the rows refer to.</summary>
    Task<EventLookups> LookupsAsync(IReadOnlyCollection<MedicalRequestEvent> rows, CancellationToken cancellationToken);

    /// <summary>Display names of users (first and last name).</summary>
    Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken);

    /// <summary>
    /// The role snapshots of the versions' journal rows, by source key (a version and its journal row share one); a version
    /// without a journal row is left out.
    /// </summary>
    Task<IReadOnlyDictionary<string, string?>> VersionRolesAsync(int requestId, CancellationToken cancellationToken);

    /// <summary>The current role names of users, for what has no role snapshot.</summary>
    Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRolesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken);

    /// <summary>
    /// Names of the clinic contacts and crew members recorded messages were from (B1), for "on behalf of"; unknown ones are
    /// left out.
    /// </summary>
    Task<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>> ContactNamesAsync(
        IReadOnlyCollection<(ExternalContactKind Kind, int Id)> contacts, CancellationToken cancellationToken);

    /// <summary>Whether the user has a row with this code for the request since the given time.</summary>
    Task<bool> ViewLoggedSinceAsync(int requestId, int userId, string actionCode, DateTimeOffset since, CancellationToken cancellationToken);
}

/// <summary>The client's integrity checks (A4).</summary>
public interface IAuditIntegrityStore
{
    Task<AuditIntegrityCheck?> LatestAsync(CancellationToken cancellationToken);

    /// <summary>The client's last chain sequence number; 0 for an empty journal.</summary>
    Task<long> HeadSeqAsync(CancellationToken cancellationToken);
}

/// <summary>Walks the client's chain in batches and stores the result (A4, Module 2).</summary>
public interface IAuditIntegrityVerifier
{
    /// <summary>Null when a check is already running for the client (409 <c>check-running</c>).</summary>
    Task<AuditIntegrityCheck?> VerifyAsync(int? runBy, CancellationToken cancellationToken);
}

public sealed record PerformerView(string Kind, string? Name, IReadOnlyList<string> Roles)
{
    public static readonly PerformerView System = new("System", null, []);
}

public sealed record OnBehalfOfView(string Kind, string Name, string? Source);

public sealed record AuditEventView(
    long Id,
    DateTimeOffset OccurredAt,
    string Category,
    string ActionCode,
    string LabelKey,
    string DetailKey,
    IReadOnlyDictionary<string, string> Params,
    PerformerView PerformedBy,
    string Channel,
    OnBehalfOfView? OnBehalfOf,
    bool Backfilled);

public sealed record AuditPageView(IReadOnlyList<AuditEventView> Items, int Page, int PageSize, int Total, IReadOnlyList<string> Categories);

public sealed record VersionView(string Version, string ChangeKey, IReadOnlyList<string> Fields, PerformerView By, DateTimeOffset At, bool Backfilled);

public sealed record VersionsView(IReadOnlyList<VersionView> Items);

public sealed record AccessLogGroupView(DateOnly Date, PerformerView User, string Action, int Count, DateTimeOffset LastAt);

public sealed record AccessLogView(IReadOnlyList<AccessLogGroupView> Items, int Page, int Total, DateOnly? RecordedFrom);

public sealed record IntegrityCheckView(string Outcome, DateTimeOffset CheckedAt, long RecordsChecked, long HeadSeq, long? FailedSeq, string? FailureKind);

public sealed record IntegrityView(bool Enabled, IntegrityCheckView? Latest, long NewerRecords);

/// <summary>
/// What an Audit Trail read found. A null outcome is not found (404); a refusal (a missing permission) also answers 404
/// but is written to the access log, as for the Cost tab.
/// </summary>
/// <param name="MissingPermission">For a refusal: the permission the caller lacks, for the access log's detail.</param>
public sealed record AuditOutcome<T>(T? Value, bool Refused, bool BadRequest = false, string? MissingPermission = null)
    where T : class
{
    public static readonly AuditOutcome<T> Invalid = new(null, Refused: false, BadRequest: true);

    public static AuditOutcome<T> RefusedFor(string permission) => new(null, Refused: true, MissingPermission: permission);
}

public interface IRequestAuditTrail
{
    Task<AuditOutcome<AuditPageView>?> GetEventsAsync(int requestId, AuditListFilter filter, CancellationToken cancellationToken);

    Task<AuditOutcome<VersionsView>?> GetVersionsAsync(int requestId, CancellationToken cancellationToken);

    Task<AuditOutcome<AccessLogView>?> GetAccessLogAsync(int requestId, int page, CancellationToken cancellationToken);

    Task<AuditOutcome<IntegrityView>> GetIntegrityAsync(CancellationToken cancellationToken);

    /// <summary>Runs a check; a null value with no refusal means one is already running.</summary>
    Task<AuditOutcome<IntegrityView>> VerifyAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The journal row for having opened the audit list or the access log (A5), or null when this user already has one
    /// for the request within <see cref="RequestAuditTrailService.ViewJournalWindow"/>: one row per visit, decided here,
    /// not by the browser. The access log entry itself is written for every read.
    /// </summary>
    Task<RequestEventDraft?> ViewEventAsync(int requestId, string actionCode, CancellationToken cancellationToken);
}

/// <summary>
/// The Audit Trail's reads (section 18). Every read checks the permission first, without reading the request, then the
/// usual request access (decision 8); every row goes through <see cref="RequestEventRenderer"/>.
/// </summary>
public sealed class RequestAuditTrailService(
    IRequestDetailStore requests,
    IRequestAuditStore store,
    IAuditIntegrityStore integrity,
    IAuditIntegrityVerifier verifier,
    IWorkingCalendars calendars,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IRequestAuditTrail
{
    public const int AccessLogPageSize = 10;

    /// <summary>A visit's audit view is journalled once in this window, as the other tabs' views are logged (decision 7).</summary>
    public static readonly TimeSpan ViewJournalWindow = TimeSpan.FromMinutes(30);

    public async Task<AuditOutcome<AuditPageView>?> GetEventsAsync(int requestId, AuditListFilter filter, CancellationToken cancellationToken)
    {
        if (await OpenAsync<AuditPageView>(requestId, Permissions.MedicalRequestsViewAuditTrail, cancellationToken) is not var (refusal, viewer))
        {
            return null;
        }

        if (refusal is not null)
        {
            return refusal;
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        if (AuditListQuery.From(filter, viewer, calendar.Zone) is not { } query)
        {
            return AuditOutcome<AuditPageView>.Invalid;
        }

        var (rows, total) = await store.ListAsync(requestId, query, cancellationToken);
        var lookups = await store.LookupsAsync(rows, cancellationToken);
        var names = await store.UserNamesAsync(rows.Where(r => r.ActorUserId is not null).Select(r => r.ActorUserId!.Value).Distinct().ToList(), cancellationToken);
        var contacts = rows.Where(r => r.OnBehalfOfKind is not null && r.OnBehalfOfId is not null)
            .Select(r => (r.OnBehalfOfKind!.Value, r.OnBehalfOfId!.Value))
            .Distinct()
            .ToList();
        var contactNames = contacts.Count == 0
            ? new Dictionary<(ExternalContactKind, int), string>()
            : await store.ContactNamesAsync(contacts, cancellationToken);
        var items = rows
            .Where(row => RequestEventRenderer.IsVisible(row.Category, row.Sensitivity, viewer))
            .Select(row =>
            {
                var rendered = RequestEventRenderer.Render(row.ActionCode, row.Sensitivity, row.Parameters, viewer, lookups);
                return new AuditEventView(
                    row.Id,
                    row.OccurredAt,
                    row.Category.ToString(),
                    row.ActionCode,
                    rendered.LabelKey,
                    rendered.DetailKey,
                    rendered.Params,
                    Performer(row.ActorUserId, row.ActorRoles, names),
                    row.Channel.ToString(),
                    OnBehalfOf(row, rendered, contactNames),
                    row.Backfilled);
            })
            .ToList();
        return new AuditOutcome<AuditPageView>(
            new AuditPageView(items, query.Page, query.PageSize, total, AuditCategories.For(viewer)), Refused: false);
    }

    public async Task<AuditOutcome<VersionsView>?> GetVersionsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (await OpenAsync<VersionsView>(requestId, Permissions.MedicalRequestsViewAuditTrail, cancellationToken) is not var (refusal, _))
        {
            return null;
        }

        if (refusal is not null)
        {
            return refusal;
        }

        var versions = await store.VersionsAsync(requestId, cancellationToken);
        var userIds = versions.Where(v => v.ActorUserId is not null).Select(v => v.ActorUserId!.Value).Distinct().ToList();
        var names = await store.UserNamesAsync(userIds, cancellationToken);
        var then = await store.VersionRolesAsync(requestId, cancellationToken);
        var now = await store.UserRolesAsync(
            versions.Where(v => v.ActorUserId is not null && !then.ContainsKey(v.SourceKey)).Select(v => v.ActorUserId!.Value).Distinct().ToList(),
            cancellationToken);
        var items = versions
            .Select(v => new VersionView(
                RequestVersions.Format(v.Major, v.Minor),
                v.ChangeKey,
                v.Fields.Split(',', StringSplitOptions.RemoveEmptyEntries),
                v.ActorUserId is { } id
                    ? new PerformerView(
                        "User", names.GetValueOrDefault(id),
                        then.TryGetValue(v.SourceKey, out var snapshot) ? SplitRoles(snapshot) : now.GetValueOrDefault(id) ?? [])
                    : PerformerView.System,
                v.OccurredAt,
                v.Backfilled))
            .ToList();
        return new AuditOutcome<VersionsView>(new VersionsView(items), Refused: false);
    }

    public async Task<AuditOutcome<AccessLogView>?> GetAccessLogAsync(int requestId, int page, CancellationToken cancellationToken)
    {
        if (await OpenAsync<AccessLogView>(requestId, Permissions.MedicalRequestsViewAuditTrail, cancellationToken) is not var (refusal, viewer))
        {
            return null;
        }

        if (refusal is not null)
        {
            return refusal;
        }

        if (!viewer.CanViewAccessLog)
        {
            return AuditOutcome<AccessLogView>.RefusedFor(Permissions.MedicalRequestsViewAccessLog);
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var groups = AccessLogGrouping.Group(await store.ActorRowsAsync(requestId, cancellationToken), viewer, calendar.Zone);
        page = Math.Max(1, page);
        var pageGroups = groups.Skip((page - 1) * AccessLogPageSize).Take(AccessLogPageSize).ToList();
        var userIds = pageGroups.Select(g => g.UserId).Distinct().ToList();
        var names = await store.UserNamesAsync(userIds, cancellationToken);
        var started = await store.JournalStartedAsync(cancellationToken);
        var items = pageGroups
            .Select(g => new AccessLogGroupView(
                g.Date,
                new PerformerView("User", names.GetValueOrDefault(g.UserId), SplitRoles(g.Roles)),
                g.Action.ToString(),
                g.Count,
                g.LastAt))
            .ToList();
        return new AuditOutcome<AccessLogView>(
            new AccessLogView(items, page, groups.Count, started is { } at ? calendar.DateOf(at) : null), Refused: false);
    }

    public async Task<AuditOutcome<IntegrityView>> GetIntegrityAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is null || !permissions.Has(Permissions.MedicalRequestsViewAuditTrail))
        {
            return AuditOutcome<IntegrityView>.RefusedFor(Permissions.MedicalRequestsViewAuditTrail);
        }

        return new AuditOutcome<IntegrityView>(await IntegrityViewAsync(await integrity.LatestAsync(cancellationToken), cancellationToken), Refused: false);
    }

    public async Task<AuditOutcome<IntegrityView>> VerifyAsync(CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || !permissions.Has(Permissions.AuditVerifyIntegrity))
        {
            return AuditOutcome<IntegrityView>.RefusedFor(Permissions.AuditVerifyIntegrity);
        }

        var check = await verifier.VerifyAsync(userId, cancellationToken);
        return check is null
            ? new AuditOutcome<IntegrityView>(null, Refused: false)
            : new AuditOutcome<IntegrityView>(await IntegrityViewAsync(check, cancellationToken), Refused: false);
    }

    public async Task<RequestEventDraft?> ViewEventAsync(int requestId, string actionCode, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId)
        {
            return null;
        }

        var since = clock.GetUtcNow() - ViewJournalWindow;
        return await store.ViewLoggedSinceAsync(requestId, userId, actionCode, since, cancellationToken)
            ? null
            : RequestEventDraft.Of(requestId, actionCode);
    }

    /// <summary>The integrity view (A4): never "verified" without a stored passing check.</summary>
    public static IntegrityView IntegrityView(AuditIntegrityCheck? latest, long headSeq) =>
        new(
            Enabled: true,
            latest is null
                ? null
                : new IntegrityCheckView(latest.Outcome.ToString(), latest.FinishedAt, latest.RecordsChecked, latest.HeadSeq, latest.FailedSeq, latest.FailureKind?.ToString()),
            NewerRecords: Math.Max(0, headSeq - (latest?.HeadSeq ?? 0)));

    private async Task<IntegrityView> IntegrityViewAsync(AuditIntegrityCheck? latest, CancellationToken cancellationToken) =>
        IntegrityView(latest, await integrity.HeadSeqAsync(cancellationToken));

    /// <summary>
    /// The permission (refused without reading anything), then the request (null when the viewer can't open it, it is
    /// a draft, or the tab isn't visible to them).
    /// </summary>
    private async Task<(AuditOutcome<T>? Refusal, AuditViewer Viewer)?> OpenAsync<T>(int requestId, string permission, CancellationToken cancellationToken)
        where T : class
    {
        if (currentUser.UserId is not { } userId)
        {
            return null;
        }

        if (!permissions.Has(permission))
        {
            return (AuditOutcome<T>.RefusedFor(permission), ViewerOf(null));
        }

        var data = await requests.FindAsync(requestId, Tracking.RequestScopeViewer.From(userId, permissions), cancellationToken);
        if (data is null || data.Stage == MedicalRequestStage.Draft)
        {
            return null;
        }

        var viewer = RequestDetailService.ViewerFor(data, userId, permissions);
        return RequestDetailTabs.Visible(viewer).Contains(RequestDetailTabs.AuditTrail) ? (null, ViewerOf(viewer)) : null;
    }

    /// <summary>The journal view of a request viewer.</summary>
    public static AuditViewer ViewerOf(RequestViewerContext? viewer) =>
        viewer is null
            ? new AuditViewer(false, false, false, false)
            : new AuditViewer(ClearanceAccess.CanSeeOutcome(viewer), viewer.CanViewClinicalDocuments, viewer.CanViewCost, viewer.CanViewAccessLog);

    private static PerformerView Performer(int? userId, string? roles, IReadOnlyDictionary<int, string> names) =>
        userId is { } id
            ? new PerformerView("User", names.GetValueOrDefault(id), SplitRoles(roles))
            : PerformerView.System;

    /// <summary>
    /// A recorded message's contact and source (B1), for a row the viewer may read; a generic (Clinical) row names no one.
    /// A contact whose record is gone keeps its kind, without a name.
    /// </summary>
    public static OnBehalfOfView? OnBehalfOf(
        MedicalRequestEvent row, RenderedEvent rendered, IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string> contactNames) =>
        row is { OnBehalfOfKind: { } kind, OnBehalfOfId: { } id } && rendered.DetailKey == row.ActionCode
            ? new OnBehalfOfView(kind.ToString(), contactNames.GetValueOrDefault((kind, id)) ?? string.Empty, row.Source?.ToString())
            : null;

    /// <summary>The stored role snapshot (<see cref="MedicalRequestEvent.ActorRoles"/>), joined with <see cref="RoleSeparator"/>.</summary>
    public static IReadOnlyList<string> SplitRoles(string? roles) =>
        string.IsNullOrEmpty(roles) ? [] : roles.Split(RoleSeparator, StringSplitOptions.RemoveEmptyEntries);

    public const string RoleSeparator = ", ";
}

/// <summary>What one run of the journal backfill added.</summary>
public sealed record JournalBackfillResult(int Events, int Versions);

/// <summary>
/// Records the history kept before the request journal existed (A1.3, A3): every history row without its journal row, in
/// a fixed order per client, linked into the client's chain and marked backfilled; then the missing versions. Only adds
/// what is missing, so it runs at every start and changes nothing the second time.
/// </summary>
public interface IRequestJournalBackfill
{
    Task<JournalBackfillResult> RunAsync(CancellationToken cancellationToken);
}

/// <summary>The <c>code</c> of the integrity endpoints' problems (section 18.1).</summary>
public static class IntegrityCodes
{
    public const string CheckRunning = "check-running";
}
