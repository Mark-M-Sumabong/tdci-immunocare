using System.Globalization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Clinics;

// Reading clinics (docs/architecture/clinic-management.md, section 6).

/// <summary>The list's parameters as sent.</summary>
public sealed record ClinicListInput
{
    /// <summary>Name, city or accreditation.</summary>
    public string? Q { get; init; }

    public string? City { get; init; }

    public int? Service { get; init; }

    public string? Accreditation { get; init; }

    public string? Status { get; init; }

    public string? Attention { get; init; }

    public string? Preset { get; init; }

    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public sealed record ClinicListQuery(ClinicFilter Filter, ClinicSort Sort, bool Descending, int Page, int PageSize)
{
    private static readonly Dictionary<string, ClinicStatus> Statuses = Enum.GetValues<ClinicStatus>().ToDictionary(ClinicStatuses.Name, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, ClinicPreset> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["active"] = ClinicPreset.Active,
        ["booked"] = ClinicPreset.Booked,
        ["needs-attention"] = ClinicPreset.NeedsAttention,
        ["contract-expiring"] = ClinicPreset.ContractExpiring,
    };

    private static readonly Dictionary<string, ClinicSort> Sorts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["name"] = ClinicSort.Name,
        ["city"] = ClinicSort.City,
        ["status"] = ClinicSort.Status,
        ["nextOpen"] = ClinicSort.NextOpen,
        ["booked"] = ClinicSort.Booked,
        ["attention"] = ClinicSort.Attention,
    };

    /// <summary>The attention codes a viewer can get: without costs, <c>no-prices</c> isn't one.</summary>
    public static IReadOnlyList<string> AttentionCodes(bool canSeeCosts) =>
        [.. ClinicAttentionCodes.All.Where(code => canSeeCosts || code != ClinicAttentionCodes.NoPrices)];

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    public static ClinicListQuery? Create(ClinicListInput input, bool canSeeCosts, FieldErrors errors)
    {
        var codes = AttentionCodes(canSeeCosts);
        var attention = CrewRecordListQuery.Known(input.Attention, "attention", codes.Select((code, i) => (code, i)).ToDictionary(c => c.code, c => c.i, StringComparer.OrdinalIgnoreCase), errors);
        var filter = new ClinicFilter(
            TrackingListQuery.Text(input.Q, "q", errors),
            Short(input.City, "city", Clinic.CityMaxLength, errors),
            input.Service,
            Short(input.Accreditation, "accreditation", ClinicAccreditation.CodeMaxLength, errors),
            CrewRecordListQuery.Known(input.Status, "status", Statuses, errors),
            attention is { } index ? codes[index] : null,
            CrewRecordListQuery.Known(input.Preset, "preset", Presets, errors));
        var sortName = input.Sort?.Trim() ?? "";
        var descending = sortName.StartsWith('-');
        var sort = CrewRecordListQuery.Known(descending ? sortName[1..] : sortName, "sort", Sorts, errors) ?? ClinicSort.Name;
        CheckPaging(input.Page, input.PageSize, errors);
        return errors.IsEmpty
            ? new ClinicListQuery(filter, sort, descending, input.Page ?? 1, input.PageSize ?? CrewRecordListQuery.DefaultPageSize)
            : null;
    }

    internal static void CheckPaging(int? page, int? pageSize, FieldErrors errors)
    {
        TrackingListQuery.CheckPage(page, errors);
        if (pageSize is < 1 or > CrewRecordListQuery.MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {CrewRecordListQuery.MaxPageSize}.");
        }
    }

    private static string? Short(string? value, string field, int maxLength, FieldErrors errors)
    {
        var text = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        if (text?.Length > maxLength)
        {
            errors.Add(field, MedicalRequestDraftValidator.TooLong(maxLength));
        }

        return text;
    }
}

/// <summary>What only the page of one clinic shows.</summary>
/// <param name="Closures">Of the days asked for.</param>
public sealed record ClinicExtras(uint Version, IReadOnlyList<ClinicContact> Contacts, IReadOnlyList<ClinicClosure> Closures, IReadOnlyList<ClinicStatusChangeView> StatusChanges);

/// <summary>What an openable request tells beside its appointment.</summary>
public sealed record ClinicAppointmentRequest(string RequestNumber, int CrewId, string EmployeeNumber, string FamilyName, string GivenName);

/// <param name="Items">Every version, with what each covers.</param>
/// <param name="Packages">All of them: an item can belong to one that is no longer active.</param>
public sealed record ClinicPriceList(IReadOnlyList<ClinicPriceListItem> Items, IReadOnlyList<MedicalPackage> Packages);

/// <summary>The module's reads (Infrastructure). Every query is limited to the session's company.</summary>
public interface IClinicDirectoryStore
{
    /// <param name="clinicId">One clinic only; null for all.</param>
    /// <param name="appointmentsFrom">Appointments on this day and later; <see cref="DateOnly.MaxValue"/> loads none.</param>
    /// <param name="pricesOn">Loads the prices of this day; null for a viewer who may not see costs.</param>
    Task<ClinicDirectoryData> LoadAsync(int? clinicId, DateOnly appointmentsFrom, DateOnly? pricesOn, CancellationToken cancellationToken);

    /// <summary>The company's active service types, in their order.</summary>
    Task<IReadOnlyList<NamedReference>> ActiveServicesAsync(CancellationToken cancellationToken);

    /// <summary>Null for a clinic the company doesn't have.</summary>
    Task<ClinicExtras?> ExtrasAsync(int clinicId, DateOnly closuresFrom, DateOnly? closuresTo, CancellationToken cancellationToken);

    /// <summary>The clinic's requests with an appointment on this day or later that the viewer may open, by id.</summary>
    Task<IReadOnlyDictionary<int, ClinicAppointmentRequest>> OpenableAsync(int clinicId, DateOnly firstDay, RequestScopeViewer viewer, CancellationToken cancellationToken);

    Task<ClinicPriceList> PricesAsync(int clinicId, CancellationToken cancellationToken);

    /// <summary>Submitted requests at the clinic that aren't finished.</summary>
    Task<int> OpenRequestsAsync(int clinicId, CancellationToken cancellationToken);
}

/// <param name="View">Null with <paramref name="Errors"/>, and null alone for a clinic the company doesn't have.</param>
public sealed record ClinicAnswer<T>(T? View, IReadOnlyDictionary<string, string[]>? Errors = null)
    where T : class;

public interface IClinicDirectory
{
    Task<ClinicAnswer<ClinicListView>> ListAsync(ClinicListInput input, CancellationToken cancellationToken);

    /// <summary>Kept for a minute per company.</summary>
    Task<ClinicTilesView> SummaryAsync(CancellationToken cancellationToken);

    Task<ClinicFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken);

    Task<CrewRecordFileAnswer> ExportAsync(ClinicListInput input, CancellationToken cancellationToken);

    Task<ClinicDetailView?> GetAsync(int clinicId, CancellationToken cancellationToken);

    /// <param name="month"><c>yyyy-MM</c>; this month on the clinic's clock when left out.</param>
    Task<ClinicAnswer<ClinicCalendarView>> CalendarAsync(int clinicId, string? month, CancellationToken cancellationToken);

    /// <param name="affected">Only those that don't fit.</param>
    Task<ClinicAnswer<ClinicAppointmentsView>> AppointmentsAsync(int clinicId, bool affected, int? page, int? pageSize, CancellationToken cancellationToken);

    /// <summary>What a change would do. Saves nothing. The caller checks <c>clinics.manage</c>.</summary>
    Task<ClinicAnswer<ClinicImpactView>> ImpactAsync(int clinicId, ClinicImpactInput input, CancellationToken cancellationToken);

    /// <summary>The caller checks <c>medical-requests.view-cost</c>.</summary>
    Task<ClinicPricesView?> PricesAsync(int clinicId, CancellationToken cancellationToken);

    Task<ClinicContractsView?> ContractsAsync(int clinicId, CancellationToken cancellationToken);
}

public sealed class ClinicDirectoryService(
    IClinicDirectoryStore store,
    ITrackingCountCache cache,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IClinicDirectory
{
    private const int MinYear = 2000;
    private const int MaxYear = 2100;

    /// <summary>How many affected appointments a look at a change lists; the number counts them all.</summary>
    public const int MaxImpactItems = 50;

    public const string ChooseChange = "Send the change to look at.";

    private sealed record SummaryKey(int ClientId, DateOnly Today, bool CanSeeCosts);

    private sealed record Board(ClinicDirectoryData Data, IReadOnlyList<ClinicOverview> Clinics, DateOnly Today, DateTimeOffset Now);

    private bool CanSeeCosts => permissions.Has(Permissions.MedicalRequestsViewCost);

    public async Task<ClinicAnswer<ClinicListView>> ListAsync(ClinicListInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (ClinicListQuery.Create(input, CanSeeCosts, errors) is not { } query)
        {
            return new(null, errors.ToDictionary());
        }

        var board = await BoardAsync(null, cancellationToken);
        var matches = Matching(board, query);
        return new(new ClinicListView([.. PageOf(matches, query.Page, query.PageSize).Select(c => View(c, board))], matches.Count, query.Page, query.PageSize));
    }

    public async Task<ClinicTilesView> SummaryAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Clinics need a client.");
        return await cache.GetAsync(
            new SummaryKey(clientId, await TodayAsync(cancellationToken), CanSeeCosts),
            async () => ClinicBoard.Summary((await BoardAsync(null, cancellationToken)).Clinics));
    }

    public async Task<ClinicFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken)
    {
        var data = await store.LoadAsync(null, DateOnly.MaxValue, null, cancellationToken);
        var offered = data.Clinics.SelectMany(c => c.Facts.ServiceTypeIds).ToHashSet();
        return new ClinicFilterOptionsView(
            [.. data.Clinics.Select(c => c.Facts.City).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase)],
            [.. data.Services.Where(s => offered.Contains(s.Id))],
            [.. data.Clinics.SelectMany(c => c.Accreditations)
                .GroupBy(a => a.Code)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new ClinicTag(g.Key, g.Select(a => a.Name).Min(StringComparer.Ordinal)!))],
            ClinicListQuery.AttentionCodes(CanSeeCosts),
            await store.ActiveServicesAsync(cancellationToken));
    }

    public async Task<CrewRecordFileAnswer> ExportAsync(ClinicListInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (ClinicListQuery.Create(input with { Page = null, PageSize = null }, CanSeeCosts, errors) is not { } query)
        {
            return new CrewRecordFileAnswer(null, errors.ToDictionary());
        }

        var board = await BoardAsync(null, cancellationToken);
        var matches = Matching(board, query);
        return matches.Count > TrackingExport.MaxRows
            ? new CrewRecordFileAnswer(null, TooLarge: matches.Count)
            : new CrewRecordFileAnswer(new CrewRecordFile(
                string.Create(CultureInfo.InvariantCulture, $"clinics-{board.Today:yyyy-MM-dd}.csv"),
                ClinicExport.Write(matches.Select(c => (View(c, board), c.Row))),
                [],
                ClinicExport.Detail(query.Filter, matches.Count)));
    }

    public async Task<ClinicDetailView?> GetAsync(int clinicId, CancellationToken cancellationToken)
    {
        var board = await BoardAsync(clinicId, cancellationToken);
        if (board.Clinics.SingleOrDefault() is not { } clinic)
        {
            return null;
        }

        var facts = clinic.Row.Facts;
        var today = LocalNow.In(facts.Calendar.TimeZoneId, board.Now).Today;
        if (await store.ExtrasAsync(clinicId, today, null, cancellationToken) is not { } extras)
        {
            return null;
        }

        return new ClinicDetailView(
            View(clinic, board),
            extras.Version,
            clinic.Row.Address,
            clinic.Row.Phone,
            clinic.Row.Email,
            facts.Calendar.TimeZoneId,
            today,
            facts.Calendar.SlotLengthMinutes,
            facts.Calendar.CapacityPerSlot,
            [.. facts.Calendar.Hours
                .OrderBy(h => ((int)h.Key + 6) % 7)
                .SelectMany(h => h.Value.Select(i => new ClinicHoursView(
                    h.Key.ToString().ToLowerInvariant(), ClinicScheduleFormats.FormatTime(i.OpensAt), ClinicScheduleFormats.FormatTime(i.ClosesAt))))],
            [.. extras.Closures.Select(c => new ClinicClosureView(c.Id, c.Date, c.Reason))],
            [.. extras.Contacts.Select(c => new ClinicPersonView(c.Id, c.Name, c.Title, c.Email, c.Phone, c.IsActive))],
            clinic.Upcoming,
            clinic.Affected,
            extras.StatusChanges);
    }

    public async Task<ClinicAnswer<ClinicCalendarView>> CalendarAsync(int clinicId, string? month, CancellationToken cancellationToken)
    {
        DateOnly? asked = null;
        if (!string.IsNullOrWhiteSpace(month))
        {
            asked = ClinicScheduleFormats.ParseMonth(month);
            if (asked is not { Year: >= MinYear and <= MaxYear })
            {
                var errors = new FieldErrors();
                errors.Add("month", "Enter a month as YYYY-MM.");
                return new(null, errors.ToDictionary());
            }
        }

        var now = clock.GetUtcNow();
        // Without a month, the clinic's own clock decides which one it is, so the clinic is needed first.
        var first = asked ?? new DateOnly(now.Year, now.Month, 1).AddMonths(-1);
        var data = await store.LoadAsync(clinicId, first, null, cancellationToken);
        if (data.Clinics.SingleOrDefault() is not { } clinic)
        {
            return new(null);
        }

        var calendar = clinic.Facts.Calendar;
        var local = LocalNow.In(calendar.TimeZoneId, now);
        first = asked ?? new DateOnly(local.Today.Year, local.Today.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);
        if (await store.ExtrasAsync(clinicId, first, last, cancellationToken) is not { } extras)
        {
            return new(null);
        }

        var appointments = data.Appointments[clinicId].Where(a => a.Date >= first && a.Date <= last).ToList();
        var bookings = ClinicOverview.Bookings(clinicId, appointments);
        var affected = ClinicImpact.Misfits(clinic.Facts, appointments, now).ToLookup(a => a.Date);
        var byDay = appointments.ToLookup(a => a.Date);
        var reasons = extras.Closures.ToDictionary(c => c.Date, c => c.Reason);
        var days = ClinicAvailabilityCalculator.Month(clinicId, calendar, first, bookings, local, joiningDate: null).Select(day =>
        {
            var slots = ClinicAvailabilityCalculator.Slots(clinicId, calendar, day.Date, bookings, local);
            return new ClinicDayView(
                day.Date,
                ClinicAvailabilityCalculator.Name(day.Status),
                reasons.ContainsKey(day.Date),
                reasons.GetValueOrDefault(day.Date),
                byDay[day.Date].Count(),
                slots.Count * calendar.CapacityPerSlot,
                affected[day.Date].Count(),
                [.. slots.Select(s => new ClinicSlotView(
                    ClinicScheduleFormats.FormatTime(s.StartTime), ClinicAvailabilityCalculator.Name(s.Status), bookings.Count(clinicId, day.Date, s.StartTime)))]);
        });
        return new(new ClinicCalendarView(
            first.ToString(ClinicScheduleFormats.Month, CultureInfo.InvariantCulture), ClinicOverview.CanBeBooked(clinic.Facts), calendar.CapacityPerSlot, [.. days]));
    }

    public async Task<ClinicAnswer<ClinicAppointmentsView>> AppointmentsAsync(
        int clinicId, bool affected, int? page, int? pageSize, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        ClinicListQuery.CheckPaging(page, pageSize, errors);
        if (!errors.IsEmpty)
        {
            return new(null, errors.ToDictionary());
        }

        var now = clock.GetUtcNow();
        var from = Yesterday(now);
        var data = await store.LoadAsync(clinicId, from, null, cancellationToken);
        if (data.Clinics.SingleOrDefault() is not { } clinic)
        {
            return new(null);
        }

        var openable = await OpenableAsync(clinicId, from, cancellationToken);
        var all = data.Appointments[clinicId]
            .Where(a => ClinicImpact.IsUpcoming(a, now))
            .Select(a => (Appointment: a, Misfit: ClinicImpact.MisfitOf(a, clinic.Facts)))
            .Where(a => !affected || a.Misfit is not null)
            .ToList();
        var shown = all.Where(a => openable.ContainsKey(a.Appointment.RequestId))
            .OrderBy(a => a.Misfit is null)
            .ThenBy(a => a.Appointment.Date).ThenBy(a => a.Appointment.StartTime).ThenBy(a => a.Appointment.RequestId)
            .ToList();
        var (number, size) = (page ?? 1, pageSize ?? CrewRecordListQuery.DefaultPageSize);
        return new(new ClinicAppointmentsView(
            [.. PageOf(shown, number, size).Select(a => View(a.Appointment, openable[a.Appointment.RequestId], a.Misfit))],
            shown.Count,
            all.Count - shown.Count,
            number,
            size));
    }

    /// <summary>Those the viewer may open.</summary>
    private async Task<IReadOnlyDictionary<int, ClinicAppointmentRequest>> OpenableAsync(int clinicId, DateOnly from, CancellationToken cancellationToken) =>
        currentUser.UserId is { } userId && permissions.Has(Permissions.MedicalRequestsView)
            ? await store.OpenableAsync(clinicId, from, RequestScopeViewer.From(userId, permissions), cancellationToken)
            : new Dictionary<int, ClinicAppointmentRequest>();

    private static ClinicAppointmentView View(ClinicAppointment appointment, ClinicAppointmentRequest request, AppointmentMisfit? misfit) => new(
        appointment.RequestId, request.RequestNumber, request.CrewId, request.EmployeeNumber, $"{request.FamilyName}, {request.GivenName}",
        appointment.Stage, appointment.Date, ClinicScheduleFormats.FormatTime(appointment.StartTime), appointment.TimeZoneId, Name(misfit));

    public async Task<ClinicAnswer<ClinicImpactView>> ImpactAsync(int clinicId, ClinicImpactInput input, CancellationToken cancellationToken)
    {
        var errors = new FieldErrors();
        if (input is { Schedule: null, ServiceTypeIds: null, Closure: null, Status: null })
        {
            errors.Add("change", ChooseChange);
            return new(null, errors.ToDictionary());
        }

        var now = clock.GetUtcNow();
        var from = Yesterday(now);
        var data = await store.LoadAsync(clinicId, from, null, cancellationToken);
        if (data.Clinics.SingleOrDefault() is not { Facts: var before })
        {
            return new(null);
        }

        var after = before;
        if (input.Schedule is { } schedule)
        {
            after = ClinicProposals.WithSchedule(after, schedule.Hours, schedule.SlotLengthMinutes, schedule.CapacityPerSlot, errors);
        }

        if (input.ServiceTypeIds is { } services)
        {
            after = ClinicProposals.WithServices(after, services, data.Services.Select(s => s.Id).ToHashSet(), errors);
        }

        if (input.Closure is { } closure)
        {
            after = ClinicProposals.WithClosure(after, closure.From, closure.To, LocalNow.In(before.Calendar.TimeZoneId, now).Today, errors).Clinic;
        }

        if (!errors.IsEmpty)
        {
            return new(null, errors.ToDictionary());
        }

        var impact = ClinicImpact.Of(before, after, data.Appointments[clinicId], now);
        var openable = impact.Affected.Count == 0 ? new Dictionary<int, ClinicAppointmentRequest>() : await OpenableAsync(clinicId, from, cancellationToken);
        var shown = impact.Affected.Where(a => openable.ContainsKey(a.RequestId)).ToList();
        return new(new ClinicImpactView(
            impact.Affected.Count,
            [.. shown.Take(MaxImpactItems).Select(a => View(a, openable[a.RequestId], ClinicImpact.MisfitOf(a, after)))],
            impact.Affected.Count - shown.Count,
            impact.OverbookedSlots,
            input.Status is null ? null : await store.OpenRequestsAsync(clinicId, cancellationToken)));
    }

    public async Task<ClinicPricesView?> PricesAsync(int clinicId, CancellationToken cancellationToken)
    {
        var today = await TodayAsync(cancellationToken);
        var data = await store.LoadAsync(clinicId, DateOnly.MaxValue, today, cancellationToken);
        if (data.Clinics.SingleOrDefault() is not { } clinic)
        {
            return null;
        }

        var list = await store.PricesAsync(clinicId, cancellationToken);
        var packages = list.Packages.ToDictionary(p => p.Id);
        var items = list.Items
            .GroupBy(i => i.ItemCode)
            .Select(g => g.OrderByDescending(i => i.EffectiveFrom).ToList())
            .OrderBy(g => g[0].SortOrder).ThenBy(g => g[0].ItemCode, StringComparer.Ordinal)
            .Select(versions =>
            {
                var newest = versions[0];
                var package = packages[newest.PackageId];
                var covered = newest.Kind == PriceListItemKind.Bundle ? newest.CoveredInclusions.Select(c => c.InclusionId).ToHashSet() : [newest.InclusionId ?? 0];
                var views = versions.Select(v => new ClinicPriceVersionView(
                    v.Id, v.Version, MoneyRules.Text(v.Price), v.Currency, v.EffectiveFrom, v.EffectiveTo?.AddDays(-1),
                    Period(v.EffectiveFrom, v.EffectiveTo?.AddDays(-1), today))).ToList();
                return new ClinicPriceItemView(
                    newest.ItemCode,
                    newest.ItemName,
                    newest.Kind == PriceListItemKind.Bundle ? "bundle" : "inclusion",
                    new NamedReference(package.Id, package.Name),
                    [.. package.Inclusions.Where(i => covered.Contains(i.Id)).OrderBy(i => i.SortOrder).Select(i => new NamedReference(i.Id, i.Name))],
                    views.Any(v => v.Status == "current") ? "current" : views.Any(v => v.Status == "upcoming") ? "upcoming" : "past",
                    views);
            });
        return new ClinicPricesView(
            [.. items],
            [.. ClinicPriceRules.UnpricedPackages(clinic.Facts.ServiceTypeIds, data.Prices!.Packages, data.Prices.Items[clinicId], today)
                .Select(p => new NamedReference(p.Id, packages[p.Id].Name))],
            [.. list.Packages.Where(p => p.IsActive)
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Name, StringComparer.Ordinal)
                .Select(p => new PriceablePackageView(p.Id, p.Name, [.. p.Inclusions.OrderBy(i => i.SortOrder).Select(i => new NamedReference(i.Id, i.Name))]))]);
    }

    public async Task<ClinicContractsView?> ContractsAsync(int clinicId, CancellationToken cancellationToken)
    {
        var today = await TodayAsync(cancellationToken);
        var data = await store.LoadAsync(clinicId, DateOnly.MaxValue, null, cancellationToken);
        return data.Clinics.SingleOrDefault() is { } clinic
            ? new ClinicContractsView([.. clinic.Contracts
                .OrderByDescending(c => c.StartsOn).ThenByDescending(c => c.Id)
                .Select(c => new ClinicContractView(
                    c.Id, c.Reference, c.StartsOn, c.EndsOn, c.Notes, c.EndedOn, c.EndReason, c.NeverBegan ? "called-off" : Period(c.StartsOn, c.LastDay, today)))])
            : null;
    }

    // ---- The board ----

    private async Task<DateOnly> TodayAsync(CancellationToken cancellationToken) => (await calendars.GetAsync(cancellationToken)).DateOf(clock.GetUtcNow());

    /// <summary>Early enough for a clinic in any time zone.</summary>
    private static DateOnly Yesterday(DateTimeOffset now) => DateOnly.FromDateTime(now.UtcDateTime).AddDays(-1);

    private async Task<Board> BoardAsync(int? clinicId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var today = await TodayAsync(cancellationToken);
        var data = await store.LoadAsync(clinicId, Yesterday(now), CanSeeCosts ? today : null, cancellationToken);
        return new Board(data, [.. data.Clinics.Select(c => ClinicOverview.Of(c, data, today, now))], today, now);
    }

    private static List<ClinicOverview> Matching(Board board, ClinicListQuery query) =>
        [.. ClinicBoard.Ordered(board.Clinics.Where(query.Filter.Matches), query.Sort, query.Descending)];

    private static IEnumerable<T> PageOf<T>(IEnumerable<T> rows, int page, int pageSize) =>
        rows.Skip((int)Math.Min((page - 1L) * pageSize, int.MaxValue)).Take(pageSize);

    private static ClinicListItemView View(ClinicOverview clinic, Board board) => new(
        clinic.Row.Facts.Id,
        clinic.Row.Facts.Name,
        clinic.Row.Facts.City,
        ClinicStatuses.Name(clinic.Status),
        [.. board.Data.Services.Where(s => clinic.Row.Facts.ServiceTypeIds.Contains(s.Id))],
        [.. clinic.Row.Accreditations.OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => new ClinicAccreditationView(
            a.Code, a.Name, a.Number, a.ExpiresOn,
            a.ExpiresOn is not { } last ? null : last < board.Today ? "expired" : ClinicAttention.IsSoon(last, board.Today) ? "expiring" : "valid"))],
        clinic.NextOpenDay,
        clinic.Booked,
        clinic.BookedPercent,
        clinic.ContractUntil,
        clinic.Attention);

    private static string Period(DateOnly from, DateOnly? lastDay, DateOnly today) => from > today ? "upcoming" : lastDay < today ? "past" : "current";

    private static string? Name(AppointmentMisfit? misfit) => misfit switch
    {
        null => null,
        AppointmentMisfit.Closed => "closed",
        AppointmentMisfit.NotASlot => "not-a-slot",
        _ => "service-not-offered",
    };
}
