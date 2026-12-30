using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.PemeCertificates;

/// <summary>What the module reads itself; crew, certificates and requirements come from <see cref="IWorkforceStore"/>. Limited to the session's company.</summary>
public interface IPemeStore
{
    /// <summary>The open PEMEs the viewer may open, whatever happened to the crew member since.</summary>
    /// <param name="completed">The completed ones too.</param>
    Task<IReadOnlyList<PemeRequestRow>> PemesAsync(RequestScopeViewer viewer, bool completed, CancellationToken cancellationToken);

    Task<IReadOnlyList<NamedReference>> ClinicsAsync(CancellationToken cancellationToken);

    Task<CertificateRulesView> RulesAsync(int clientId, CancellationToken cancellationToken);
}

/// <param name="View">Null with <paramref name="Errors"/>.</param>
public sealed record PemeCertificateAnswer<T>(T? View, IReadOnlyDictionary<string, string[]>? Errors = null)
    where T : class;

public interface IPemeCertificateQueries
{
    Task<PemeCertificateAnswer<CertificateListView>> CertificatesAsync(CertificateListInput input, CancellationToken cancellationToken);

    /// <summary>Kept for a minute per company.</summary>
    Task<CertificateSummaryView> SummaryAsync(CancellationToken cancellationToken);

    /// <summary>Null for a crew member the viewer's company doesn't have.</summary>
    Task<CertificatePanelView?> CrewAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>Both null for a crew member the viewer's company doesn't have.</summary>
    Task<PemeCertificateAnswer<WorkforceRequestStartView>> RequestStartAsync(int crewId, string? type, CancellationToken cancellationToken);

    Task<CrewRecordFileAnswer> ExportCertificatesAsync(CertificateListInput input, CancellationToken cancellationToken);

    Task<PemeCertificateAnswer<PemeListView>> PemesAsync(PemeListInput input, CancellationToken cancellationToken);

    Task<CrewRecordFileAnswer> ExportPemesAsync(PemeListInput input, CancellationToken cancellationToken);

    Task<PemeCertificateOptionsView> OptionsAsync(CancellationToken cancellationToken);

    Task<CertificateRulesView> RulesAsync(CancellationToken cancellationToken);
}

public sealed class PemeCertificateQueryService(
    IWorkforceStore workforce,
    IPemeStore store,
    IRecordRenewals renewals,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IPemeCertificateQueries
{
    private sealed record SummaryKey(int ClientId, DateOnly Today);

    private sealed record Board(WorkforceData Data, IReadOnlyList<CertificateEntry> Entries, DateOnly Today);

    private int ClientId => currentClient.ClientId ?? throw new InvalidOperationException("PEME & Certificates needs a client.");

    private bool CanViewRecords => permissions.Has(Permissions.CrewRecordsView);

    private bool CanSeeOutcome => permissions.Has(Permissions.MedicalRequestsViewClearance) || permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments);

    // ---- Certificates ----

    public async Task<PemeCertificateAnswer<CertificateListView>> CertificatesAsync(CertificateListInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (CertificateListQuery.Create(input, errors) is not { } query)
        {
            return new(null, errors.ToDictionary());
        }

        var board = await BoardAsync(null, CanViewRecords, cancellationToken);
        var matches = Matching(board, query);
        var page = PemeCertificateCodes.PageOf(matches, query.Page, query.PageSize);
        return new(new CertificateListView(await ItemsAsync(page, board.Today, cancellationToken), matches.Count, query.Page, query.PageSize));
    }

    public async Task<CertificateSummaryView> SummaryAsync(CancellationToken cancellationToken) =>
        await cache.GetAsync(new SummaryKey(ClientId, await TodayAsync(cancellationToken)), async () =>
        {
            // One answer for the whole company: it only counts required certificates, which everyone here may see.
            var board = await BoardAsync(null, canViewRecords: false, cancellationToken);
            return CertificateBoard.Summary(board.Entries, board.Data.Crew.Count, board.Data.Types, board.Today);
        });

    public async Task<CertificatePanelView?> CrewAsync(int crewId, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(crewId, CanViewRecords, cancellationToken);
        if (board.Data.Crew.SingleOrDefault() is not { } crew)
        {
            return null;
        }

        var entries = board.Entries.OrderBy(e => e.Certificate.Type.SortOrder).ThenBy(e => e.Certificate.ExpiresOn).ToList();
        return new CertificatePanelView(
            View(WorkforcePerson.Of(crew, board.Data.MarginDays, board.Today), board.Today),
            [.. (await ItemsAsync(entries, board.Today, cancellationToken)).Select(i => i.Certificate)]);
    }

    public async Task<PemeCertificateAnswer<WorkforceRequestStartView>> RequestStartAsync(int crewId, string? type, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        var code = CertificateListQuery.KnownType(type, errors);
        if (code is null && errors.IsEmpty)
        {
            errors.Add("type", "Choose a certificate.");
        }

        return !errors.IsEmpty
            ? new(null, errors.ToDictionary())
            : new(await renewals.PrefillAsync(crewId, code, cancellationToken) is { } start ? new WorkforceRequestStartView(start.Crew, start.PurposeId) : null);
    }

    public async Task<CrewRecordFileAnswer> ExportCertificatesAsync(CertificateListInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (CertificateListQuery.Create(input with { Page = null, PageSize = null }, errors) is not { } query)
        {
            return new CrewRecordFileAnswer(null, errors.ToDictionary());
        }

        var board = await BoardAsync(null, CanViewRecords, cancellationToken);
        var matches = Matching(board, query);
        return matches.Count > TrackingExport.MaxRows
            ? new CrewRecordFileAnswer(null, TooLarge: matches.Count)
            : new CrewRecordFileAnswer(new CrewRecordFile(
                string.Create(CultureInfo.InvariantCulture, $"certificates-{board.Today:yyyy-MM-dd}.csv"),
                PemeCertificateExport.Certificates(await ItemsAsync(matches, board.Today, cancellationToken)),
                [.. matches.Select(e => e.Person.Row.CrewId).Distinct().Order()],
                PemeCertificateExport.Detail(query.Filter, matches.Count)));
    }

    // ---- PEME ----

    public async Task<PemeCertificateAnswer<PemeListView>> PemesAsync(PemeListInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (PemeListQuery.Create(input, CanSeeOutcome, errors) is not { } query)
        {
            return new(null, errors.ToDictionary());
        }

        var (entries, today) = await PemeEntriesAsync(query.Filter.Completed, cancellationToken);
        var matches = PemeBoard.Ordered(entries.Where(query.Filter.Matches), query.Sort, query.Descending).ToList();
        return new(new PemeListView(
            [.. PemeCertificateCodes.PageOf(matches, query.Page, query.PageSize).Select(e => View(e, today))],
            matches.Count, query.Page, query.PageSize,
            PemeBoard.Counts(entries),
            [.. PemeRules.Visible(CanSeeOutcome).Select(PemeCertificateCodes.Of)]));
    }

    public async Task<CrewRecordFileAnswer> ExportPemesAsync(PemeListInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (PemeListQuery.Create(input with { Page = null, PageSize = null }, CanSeeOutcome, errors) is not { } query)
        {
            return new CrewRecordFileAnswer(null, errors.ToDictionary());
        }

        var (entries, today) = await PemeEntriesAsync(query.Filter.Completed, cancellationToken);
        var matches = PemeBoard.Ordered(entries.Where(query.Filter.Matches), query.Sort, query.Descending).ToList();
        return matches.Count > TrackingExport.MaxRows
            ? new CrewRecordFileAnswer(null, TooLarge: matches.Count)
            : new CrewRecordFileAnswer(new CrewRecordFile(
                string.Create(CultureInfo.InvariantCulture, $"peme-{today:yyyy-MM-dd}.csv"),
                PemeCertificateExport.Pemes(matches.Select(e => View(e, today)), CanSeeOutcome),
                [.. matches.Select(e => e.Row.CrewId).Distinct().Order()],
                PemeCertificateExport.Detail(query.Filter, matches.Count)));
    }

    // ---- Filters and rules ----

    public async Task<PemeCertificateOptionsView> OptionsAsync(CancellationToken cancellationToken)
    {
        var crew = await workforce.FilterOptionsAsync(cancellationToken);
        var rules = await store.RulesAsync(ClientId, cancellationToken);
        return new PemeCertificateOptionsView(
            crew.Vessels,
            crew.Positions,
            [.. rules.Types.Where(t => CanViewRecords || t.Requirements.Count > 0).Select(t => new CertificateTypeOptionView(t.Type, t.Name))],
            await store.ClinicsAsync(cancellationToken));
    }

    public Task<CertificateRulesView> RulesAsync(CancellationToken cancellationToken) => store.RulesAsync(ClientId, cancellationToken);

    // ---- The boards ----

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) =>
        (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());

    /// <summary>The certificates this viewer may see: of everyone, those that are listed; of one crew member, all of them.</summary>
    private async Task<Board> BoardAsync(int? crewId, bool canViewRecords, CancellationToken cancellationToken)
    {
        var today = await TodayAsync(cancellationToken);
        var data = await workforce.LoadAsync(ClientId, crewId, cancellationToken);
        var records = await workforce.RecordsAsync(ClientId, [.. data.Crew.Select(c => c.CrewId)], cancellationToken);
        var types = data.Types.ToDictionary(t => t.Id);
        return new Board(
            data,
            [.. data.Crew.SelectMany(crew =>
            {
                var person = WorkforcePerson.Of(crew, data.MarginDays, today);
                var held = records[crew.CrewId];
                return CertificateRenewalRules.RowsFor(
                        CrewCompliance.Lines(held.Certificates, held.Requirements, today), [.. data.Requests[crew.CrewId]], types, canViewRecords, today)
                    .Where(row => crewId is not null || row.IsListed)
                    .Select(row => new CertificateEntry(person, row));
            })],
            today);
    }

    private static List<CertificateEntry> Matching(Board board, CertificateListQuery query) =>
        [.. CertificateBoard.Ordered(board.Entries.Where(e => query.Filter.Matches(e, board.Today)), query.Sort, query.Descending)];

    private async Task<(IReadOnlyList<PemeEntry> Entries, DateOnly Today)> PemeEntriesAsync(bool completed, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId ?? throw new InvalidOperationException("The PEME list needs a signed-in user.");
        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var rows = await store.PemesAsync(RequestScopeViewer.From(userId, permissions), completed, cancellationToken);
        return ([.. rows.Select(r => PemeEntry.Of(r, CanSeeOutcome, calendar, now))], calendar.DateOf(now));
    }

    // ---- Views ----

    private async Task<IReadOnlyList<CertificateListItemView>> ItemsAsync(
        IReadOnlyList<CertificateEntry> entries, DateOnly today, CancellationToken cancellationToken)
    {
        var requests = entries.Select(e => e.Certificate.Renewal?.Request?.Id).OfType<int>().Distinct().ToList();
        var numbers = requests.Count > 0 && currentUser.UserId is { } userId && permissions.Has(Permissions.MedicalRequestsView)
            ? await workforce.OpenableAsync(requests, RequestScopeViewer.From(userId, permissions), cancellationToken)
            : new Dictionary<int, string>();
        return [.. entries.Select(e => new CertificateListItemView(View(e.Person, today), View(e.Certificate, numbers, today)))];
    }

    private static CertificateCrewView View(WorkforcePerson person, DateOnly today) => new(
        person.Row.CrewId, person.Row.EmployeeNumber, person.Name, person.Row.Position, person.Row.Onboard, NextJoiningView.Of(person.Next, today));

    private static CertificateView View(CrewCertificateRow row, IReadOnlyDictionary<int, string> numbers, DateOnly today) => new(
        row.Type.Code,
        row.Type.Name,
        CrewRecordCodes.Of(row.Status),
        row.IssuedOn,
        row.ExpiresOn,
        row.ExpiresOn is { } expiry ? expiry.DayNumber - today.DayNumber : null,
        row.Required,
        row.Critical,
        row.ToBeConfirmed,
        row.Renewal is { } renewal ? PemeCertificateCodes.Of(renewal.Renewal) : null,
        row.Renewal?.Request is { } request && numbers.TryGetValue(request.Id, out var number)
            ? new WorkforceRequestView(request.Id, number, request.Stage, request.TargetDate)
            : null,
        CertificateRenewalRules.CanRequest(row));

    private PemeView View(PemeEntry entry, DateOnly today)
    {
        var (row, facts) = (entry.Row, entry.Row.Facts);
        var outcome = CanSeeOutcome && facts.Stage == MedicalRequestStage.Completed;
        return new PemeView(
            row.RequestId, row.RequestNumber, row.CrewId, row.EmployeeNumber, entry.Name, row.Position, row.Clinic,
            facts.AppointmentDate, row.AppointmentTime,
            facts.Tests == 0 ? null : facts.Tests, facts.Tests == 0 ? null : facts.TestsFinished,
            facts.Stage,
            entry.Waiting is { } waiting ? PemeCertificateCodes.Of(waiting.For) : null,
            entry.Waiting?.Since,
            entry.Waiting is { } since ? today.DayNumber - since.Since.DayNumber : null,
            facts.TargetDate, entry.Late, NextJoiningView.Of(entry.Next, today), entry.CompletedOn,
            outcome && facts.Clearance is { } clearance ? PemeCertificateCodes.Of(clearance) : null,
            outcome ? row.ValidUntil : null);
    }
}
