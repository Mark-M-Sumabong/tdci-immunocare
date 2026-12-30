using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Workforce;

/// <summary>The list's parameters as they arrive; everything is optional.</summary>
public sealed record WorkforceListInput
{
    /// <summary>Crew ID, name, position or vessel.</summary>
    public string? Q { get; init; }

    public int? Vessel { get; init; }

    public int? JoiningVessel { get; init; }

    public string? Position { get; init; }

    public string? Readiness { get; init; }

    public string? OnJoining { get; init; }

    public string? Blocker { get; init; }

    public string? Progress { get; init; }

    public DateOnly? JoiningFrom { get; init; }

    public DateOnly? JoiningTo { get; init; }

    public string? Preset { get; init; }

    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public sealed record WorkforceListQuery(WorkforceFilter Filter, WorkforceSort Sort, bool Descending, int Page, int PageSize)
{
    public const int PositionMaxLength = 100;

    private static Dictionary<string, T> Names<T>(Func<T, string> code)
        where T : struct, Enum => Enum.GetValues<T>().ToDictionary(code, v => v, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, ClearanceReadiness> Readinesses = Names<ClearanceReadiness>(CrewRecordCodes.Of);
    private static readonly Dictionary<string, JoiningReadiness> OnJoinings = Names<JoiningReadiness>(WorkforceCodes.Of);
    private static readonly Dictionary<string, WorkforceBlockerKind> Blockers = Names<WorkforceBlockerKind>(WorkforceCodes.Of);
    private static readonly Dictionary<string, WorkforceProgress> Progresses = Names<WorkforceProgress>(WorkforceCodes.Of);

    private static readonly Dictionary<string, WorkforcePreset> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ready-now"] = WorkforcePreset.ReadyNow,
        ["joining-soon"] = WorkforcePreset.JoiningSoon,
        ["ready-to-join"] = WorkforcePreset.ReadyToJoin,
        ["needs-attention"] = WorkforcePreset.NeedsAttention,
        ["expiring-soon"] = WorkforcePreset.ExpiringSoon,
    };

    private static readonly Dictionary<string, WorkforceSort> Sorts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["attention"] = WorkforceSort.Attention,
        ["joining"] = WorkforceSort.Joining,
        ["name"] = WorkforceSort.Name,
        ["crewId"] = WorkforceSort.CrewId,
        ["position"] = WorkforceSort.Position,
        ["vessel"] = WorkforceSort.Vessel,
        ["readiness"] = WorkforceSort.Readiness,
        ["onJoining"] = WorkforceSort.OnJoining,
        ["blocker"] = WorkforceSort.Blocker,
    };

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    public static WorkforceListQuery? Create(WorkforceListInput input, FieldErrors errors)
    {
        var text = TrackingListQuery.Text(input.Q, "q", errors);
        var position = string.IsNullOrWhiteSpace(input.Position) ? null : input.Position.Trim();
        if (position?.Length > PositionMaxLength)
        {
            errors.Add("position", "This position isn't known.");
        }

        if (input.JoiningFrom > input.JoiningTo)
        {
            errors.Add("joiningTo", "The last day must be on or after the first.");
        }

        var filter = new WorkforceFilter(
            text,
            input.Vessel,
            input.JoiningVessel,
            position,
            CrewRecordListQuery.Known(input.Readiness, "readiness", Readinesses, errors),
            CrewRecordListQuery.Known(input.OnJoining, "onJoining", OnJoinings, errors),
            CrewRecordListQuery.Known(input.Blocker, "blocker", Blockers, errors),
            CrewRecordListQuery.Known(input.Progress, "progress", Progresses, errors),
            input.JoiningFrom,
            input.JoiningTo,
            CrewRecordListQuery.Known(input.Preset, "preset", Presets, errors));
        var sortName = input.Sort?.Trim() ?? "";
        var descending = sortName.StartsWith('-');
        var sort = CrewRecordListQuery.Known(descending ? sortName[1..] : sortName, "sort", Sorts, errors) ?? WorkforceSort.Attention;
        TrackingListQuery.CheckPage(input.Page, errors);
        if (input.PageSize is < 1 or > CrewRecordListQuery.MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {CrewRecordListQuery.MaxPageSize}.");
        }

        return errors.IsEmpty
            ? new WorkforceListQuery(filter, sort, descending, input.Page ?? 1, input.PageSize ?? CrewRecordListQuery.DefaultPageSize)
            : null;
    }
}

/// <summary>The module's reads (Infrastructure). Every query is limited to the session's company and its active crew.</summary>
public interface IWorkforceStore
{
    /// <param name="crewId">One crew member only; null for everyone.</param>
    Task<WorkforceData> LoadAsync(int clientId, int? crewId, CancellationToken cancellationToken);

    /// <summary>The certificates in use and the requirements of these crew members.</summary>
    Task<IReadOnlyDictionary<int, WorkforceRecords>> RecordsAsync(int clientId, IReadOnlyCollection<int> crewIds, CancellationToken cancellationToken);

    /// <summary>The numbers, as on the other pages, of those requests the viewer may open.</summary>
    Task<IReadOnlyDictionary<int, string>> OpenableAsync(IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken);

    Task<WorkforceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken);
}

/// <param name="View">Null with <paramref name="Errors"/>.</param>
public sealed record WorkforceListAnswer(WorkforceListView? View, IReadOnlyDictionary<string, string[]>? Errors = null);

/// <param name="Rows">The first in the page's order; null when the viewer may not see who they are.</param>
public sealed record WorkforceAttention(int Total, IReadOnlyList<WorkforceRowView>? Rows);

public interface IWorkforceQueries
{
    /// <summary>
    /// The Needs Attention tile for the dashboard, which more roles see than this page: without <c>workforce.view</c> only the number.
    /// </summary>
    Task<WorkforceAttention> AttentionAsync(int rows, CancellationToken cancellationToken);

    Task<WorkforceListAnswer> ListAsync(WorkforceListInput input, CancellationToken cancellationToken);

    /// <summary>Kept for a minute per company.</summary>
    Task<WorkforceSummaryView> SummaryAsync(CancellationToken cancellationToken);

    Task<WorkforceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken);

    /// <summary>Null for a crew member the viewer's company doesn't have.</summary>
    Task<WorkforceCrewView?> CrewAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>Null for a crew member the viewer's company doesn't have.</summary>
    Task<WorkforceRequestStartView?> RequestStartAsync(int crewId, CancellationToken cancellationToken);

    Task<CrewRecordFileAnswer> ExportAsync(WorkforceListInput input, CancellationToken cancellationToken);
}

public sealed class WorkforceQueryService(
    IWorkforceStore store,
    IRecordRenewals renewals,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IWorkforceQueries
{
    private sealed record SummaryKey(int ClientId, DateOnly Today);

    /// <param name="Records">Of the crew members loaded so far.</param>
    private sealed record Board(WorkforceData Data, IReadOnlyList<WorkforcePerson> People, Dictionary<int, WorkforceRecords> Records, DateOnly Today);

    public async Task<WorkforceListAnswer> ListAsync(WorkforceListInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (WorkforceListQuery.Create(input, errors) is not { } query)
        {
            return new WorkforceListAnswer(null, errors.ToDictionary());
        }

        var board = await BoardAsync(null, cancellationToken);
        var matches = Matching(board, query);
        var page = matches.Skip((int)Math.Min((query.Page - 1L) * query.PageSize, int.MaxValue)).Take(query.PageSize).ToList();
        return new WorkforceListAnswer(new WorkforceListView(await RowsAsync(board, page, cancellationToken), matches.Count, query.Page, query.PageSize));
    }

    public async Task<WorkforceAttention> AttentionAsync(int rows, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(null, cancellationToken);
        var filter = new WorkforceFilter(Preset: WorkforcePreset.NeedsAttention);
        var people = WorkforceBoard.Ordered(board.People.Where(p => filter.Matches(p, board.Today)), WorkforceSort.Attention, descending: false, board.Today).ToList();
        return new WorkforceAttention(
            people.Count,
            permissions.Has(Permissions.WorkforceView) ? await RowsAsync(board, [.. people.Take(rows)], cancellationToken) : null);
    }

    public async Task<WorkforceSummaryView> SummaryAsync(CancellationToken cancellationToken) =>
        await cache.GetAsync(new SummaryKey(ClientId, await TodayAsync(cancellationToken)), async () =>
        {
            var board = await BoardAsync(null, cancellationToken);
            return WorkforceBoard.Summary(board.People, board.Data.TargetPercent, board.Data.MarginDays, board.Today);
        });

    public Task<WorkforceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken) => store.FilterOptionsAsync(cancellationToken);

    public async Task<WorkforceCrewView?> CrewAsync(int crewId, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(crewId, cancellationToken);
        if (board.People.SingleOrDefault() is not { } person)
        {
            return null;
        }

        await LoadRecordsAsync(board, [crewId], cancellationToken);
        var records = board.Records[crewId];
        var certificates = CertificateLineView.For(
            CrewCompliance.Lines(records.Certificates, records.Requirements, board.Today), board.Data.Types, new CrewRecordAccess(Clinical: false));
        var openable = await OpenableAsync([person], cancellationToken);
        return new WorkforceCrewView(
            (await RowsAsync(board, [person], cancellationToken)).Single(),
            person.Joining is { } joining && !joining.IsOverdue(board.Today) ? joining.CoverUntil : null,
            [.. person.Blockers(records, board.Today).Select(b => View(b, board.Data.Types))],
            [.. certificates.Where(c => c.Required || c.ToBeConfirmed)
                .Select(c => new WorkforceCertificateView(c.TypeName, c.Status, c.IssuedOn, c.ExpiresOn, c.Critical, c.ToBeConfirmed))],
            [.. person.Progress.Requests.Where(r => openable.ContainsKey(r.Id)).Select(r => View(r, openable))]);
    }

    public async Task<WorkforceRequestStartView?> RequestStartAsync(int crewId, CancellationToken cancellationToken) =>
        await renewals.PrefillAsync(crewId, null, cancellationToken) is { } start ? new WorkforceRequestStartView(start.Crew, start.PurposeId) : null;

    public async Task<CrewRecordFileAnswer> ExportAsync(WorkforceListInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (WorkforceListQuery.Create(input with { Page = null, PageSize = null }, errors) is not { } query)
        {
            return new CrewRecordFileAnswer(null, errors.ToDictionary());
        }

        var board = await BoardAsync(null, cancellationToken);
        var matches = Matching(board, query);
        if (matches.Count > TrackingExport.MaxRows)
        {
            return new CrewRecordFileAnswer(null, TooLarge: matches.Count);
        }

        return new CrewRecordFileAnswer(new CrewRecordFile(
            string.Create(CultureInfo.InvariantCulture, $"workforce-readiness-{board.Today:yyyy-MM-dd}.csv"),
            WorkforceExport.Write(await RowsAsync(board, matches, cancellationToken)),
            [.. matches.Select(p => p.Row.CrewId).Order()],
            WorkforceExport.Detail(query.Filter, matches.Count)));
    }

    // ---- The board ----

    private int ClientId => currentClient.ClientId ?? throw new InvalidOperationException("Workforce readiness needs a client.");

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());

    private async Task<Board> BoardAsync(int? crewId, CancellationToken cancellationToken)
    {
        var today = await TodayAsync(cancellationToken);
        var data = await store.LoadAsync(ClientId, crewId, cancellationToken);
        var board = new Board(data, [.. data.Crew.Select(c => WorkforcePerson.Of(c, data.MarginDays, today))], [], today);

        // Only someone who is blocked and has an open request can be in progress: their certificates tell whether it helps.
        var waiting = board.People.Where(p => p.MainBlocker is not null && data.Requests.Contains(p.Row.CrewId)).ToList();
        await LoadRecordsAsync(board, [.. waiting.Select(p => p.Row.CrewId)], cancellationToken);
        foreach (var person in waiting)
        {
            person.SetProgress(WorkforceProgressRules.Of(
                person.Blockers(board.Records[person.Row.CrewId], today), data.Requests[person.Row.CrewId], data.Types, person.Joining, today));
        }

        return board;
    }

    private static List<WorkforcePerson> Matching(Board board, WorkforceListQuery query) =>
        [.. WorkforceBoard.Ordered(board.People.Where(p => query.Filter.Matches(p, board.Today)), query.Sort, query.Descending, board.Today)];

    private async Task LoadRecordsAsync(Board board, IEnumerable<int> crewIds, CancellationToken cancellationToken)
    {
        var missing = crewIds.Where(id => !board.Records.ContainsKey(id)).ToList();
        if (missing.Count == 0)
        {
            return;
        }

        foreach (var (id, records) in await store.RecordsAsync(ClientId, missing, cancellationToken))
        {
            board.Records[id] = records;
        }
    }

    private async Task<IReadOnlyDictionary<int, string>> OpenableAsync(IEnumerable<WorkforcePerson> people, CancellationToken cancellationToken)
    {
        var ids = people.SelectMany(p => p.Progress.Requests).Select(r => r.Id).ToList();
        return ids.Count > 0 && currentUser.UserId is { } userId && permissions.Has(Permissions.MedicalRequestsView)
            ? await store.OpenableAsync(ids, RequestScopeViewer.From(userId, permissions), cancellationToken)
            : new Dictionary<int, string>();
    }

    private async Task<IReadOnlyList<WorkforceRowView>> RowsAsync(Board board, IReadOnlyList<WorkforcePerson> people, CancellationToken cancellationToken)
    {
        // The certificate a blocker is about; the profile only knows that there is one.
        await LoadRecordsAsync(board, people.Where(p => p.MainBlocker is not null).Select(p => p.Row.CrewId), cancellationToken);
        var openable = await OpenableAsync(people, cancellationToken);
        return [.. people.Select(p =>
        {
            var main = p.MainBlocker is { } kind
                ? p.Blockers(board.Records[p.Row.CrewId], board.Today).FirstOrDefault(b => b.Kind == kind) ?? new WorkforceBlocker(kind)
                : null;
            var requests = p.Progress.Progress == WorkforceProgress.None ? [] : p.Progress.Requests.Where(r => openable.ContainsKey(r.Id)).ToList();
            // The one that explains the progress: a late one when it is late, otherwise one in time.
            var request = requests.FirstOrDefault(r => r.IsInTimeFor(p.Joining, board.Today) != (p.Progress.Progress == WorkforceProgress.Late))
                ?? requests.FirstOrDefault();
            return new WorkforceRowView(
                p.Row.CrewId,
                p.Row.EmployeeNumber,
                p.Name,
                p.Row.Position,
                p.Row.Onboard,
                p.Next is { } next
                    ? new WorkforceJoiningView(
                        next.Vessel, next.Position, next.JoiningDate, next.JoiningDate.DayNumber - board.Today.DayNumber, WorkforceCodes.Of(p.OnJoining!.Value))
                    : null,
                CrewRecordCodes.Of(p.Readiness),
                main is null ? null : View(main, board.Data.Types),
                WorkforceCodes.Of(p.Progress.Progress),
                request is null ? null : View(request, openable),
                p.NeedsAttention(board.Today));
        })];
    }

    private static WorkforceBlockerView View(WorkforceBlocker blocker, IReadOnlyList<CrewCertificateType> types) => new(
        WorkforceCodes.Of(blocker.Kind),
        blocker.CertificateTypeId is { } type ? types.FirstOrDefault(t => t.Id == type)?.Name : null,
        blocker.ExpiresOn,
        WorkforceCodes.Of(blocker.Actor));

    private static WorkforceRequestView View(WorkforceRequest request, IReadOnlyDictionary<int, string> numbers) =>
        new(request.Id, numbers[request.Id], request.Stage, request.TargetDate);
}
