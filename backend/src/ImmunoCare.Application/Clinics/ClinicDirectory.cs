using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Clinics;

// The directory's rows and tiles (docs/architecture/clinic-management.md, section 5.1), worked out from what the store
// loads. All pure; the clock is passed in.

/// <summary>A clinic as stored, with what decides its status, calendar and attention.</summary>
public sealed record ClinicRow(
    ClinicFacts Facts,
    string? Address,
    string? Phone,
    string? Email,
    IReadOnlyList<ClinicAccreditation> Accreditations,
    IReadOnlyList<ClinicContract> Contracts);

/// <summary>Only loaded for a viewer who may see costs.</summary>
/// <param name="Packages">The active ones.</param>
/// <param name="Items">Today's price-list items per clinic.</param>
public sealed record ClinicPriceFacts(IReadOnlyList<PricedPackage> Packages, ILookup<int, ClinicPriceListItem> Items);

/// <param name="Appointments">Per clinic, every request that holds a slot from yesterday on: which are over depends on the clinic's clock.</param>
/// <param name="Services">The company's service types by id, in their order.</param>
/// <param name="Prices">Null when the viewer may not see costs.</param>
public sealed record ClinicDirectoryData(
    IReadOnlyList<ClinicRow> Clinics,
    ILookup<int, ClinicAppointment> Appointments,
    IReadOnlyList<NamedReference> Services,
    ClinicPriceFacts? Prices);

/// <summary>One clinic with everything the directory shows of it.</summary>
public sealed class ClinicOverview
{
    /// <summary>The booked share looks at today and the 29 days after it.</summary>
    public const int BookedDays = 30;

    /// <summary>How far ahead an open day is looked for.</summary>
    public const int OpenDayLimit = 90;

    private ClinicOverview(ClinicRow row) => Row = row;

    public ClinicRow Row { get; }

    public ClinicStatus Status { get; private init; }

    /// <summary>Codes of <see cref="ClinicAttentionCodes"/>, most urgent first.</summary>
    public IReadOnlyList<string> Attention { get; private init; } = [];

    /// <summary>Appointments still to come in the next <see cref="BookedDays"/> days.</summary>
    public int Booked { get; private init; }

    /// <summary>What the slots still to come in those days can take; 0 when new requests aren't offered the clinic.</summary>
    public int Capacity { get; private init; }

    /// <summary>The first day with an open slot, for a clinic that is offered; null when there is none within <see cref="OpenDayLimit"/> days.</summary>
    public DateOnly? NextOpenDay { get; private init; }

    /// <summary>The last day of the contract in force today.</summary>
    public DateOnly? ContractUntil { get; private init; }

    /// <summary>Appointments still to come on requests whose examination hasn't started.</summary>
    public int Upcoming { get; private init; }

    /// <summary>Those of them that don't fit the calendar.</summary>
    public int Affected { get; private init; }

    public decimal? BookedPercent => Percent(Booked, Capacity);

    /// <summary>One decimal; null without capacity. Above 100 when slots are overbooked.</summary>
    public static decimal? Percent(int booked, int capacity) =>
        capacity == 0 ? null : Math.Round(booked * 100m / capacity, 1, MidpointRounding.AwayFromZero);

    /// <param name="today">The company's date, for contracts, accreditations and prices. Slots follow the clinic's clock.</param>
    public static ClinicOverview Of(ClinicRow row, ClinicDirectoryData data, DateOnly today, DateTimeOffset now)
    {
        var facts = row.Facts;
        var calendar = facts.Calendar;
        var local = LocalNow.In(calendar.TimeZoneId, now);
        var appointments = data.Appointments[facts.Id].Where(a => !AppointmentTimes.HasStarted(a.Date, a.StartTime, a.TimeZoneId, now)).ToList();
        var status = ClinicStatuses.Of(facts.IsActive, facts.IsAccredited);
        var affected = ClinicImpact.Misfits(facts, appointments, now).Count;
        return new ClinicOverview(row)
        {
            Status = status,
            Booked = appointments.Count(a => a.Date < local.Today.AddDays(BookedDays)),
            Capacity = CanBeBooked(facts) ? CapacityOf(calendar, local) : 0,
            NextOpenDay = CanBeBooked(facts) ? OpenDay(facts, appointments, local) : null,
            ContractUntil = row.Contracts.FirstOrDefault(c => c.IsInForceOn(today))?.LastDay,
            Upcoming = appointments.Count(a => ClinicImpact.IsUpcoming(a, now)),
            Affected = affected,
            Attention = ClinicAttention.Of(
                new ClinicAttentionFacts(
                    status,
                    facts.ServiceTypeIds.Count > 0,
                    calendar.Hours.Values.Any(h => h.Count > 0),
                    [.. row.Accreditations.Where(a => a.ExpiresOn is not null).Select(a => a.ExpiresOn!.Value)],
                    row.Contracts,
                    data.Prices is { } prices
                        ? ClinicPriceRules.HasUnpricedPackage(facts.ServiceTypeIds, prices.Packages, prices.Items[facts.Id], today)
                        : null,
                    affected),
                today),
        };
    }

    /// <summary>Offered for new requests, and able to do anything at all.</summary>
    public static bool CanBeBooked(ClinicFacts clinic) => clinic.IsOffered && clinic.ServiceTypeIds.Count > 0;

    private static int CapacityOf(ClinicCalendarFacts calendar, LocalNow local) =>
        Enumerable.Range(0, BookedDays)
            .Select(local.Today.AddDays)
            .Sum(date => calendar.SlotsOn(date).Count(start => date > local.Today || start > local.Time)) * calendar.CapacityPerSlot;

    private static DateOnly? OpenDay(ClinicFacts facts, IEnumerable<ClinicAppointment> appointments, LocalNow local)
    {
        var bookings = Bookings(facts.Id, appointments);
        for (var date = local.Today; date < local.Today.AddDays(OpenDayLimit); date = date.AddDays(1))
        {
            // The calculator the request wizard uses, so both call the same days open.
            if (ClinicAvailabilityCalculator.StatusOf(facts.Id, facts.Calendar, date, bookings, local, joiningDate: null) == DayStatus.Available)
            {
                return date;
            }
        }

        return null;
    }

    public static SlotBookings Bookings(int clinicId, IEnumerable<ClinicAppointment> appointments) => new(
        appointments.GroupBy(a => (clinicId, a.Date, a.StartTime)).ToDictionary(g => g.Key, g => g.Count()));
}

/// <summary>The rows a tile opens.</summary>
public enum ClinicPreset
{
    Active,
    Booked,
    NeedsAttention,
    ContractExpiring,
}

public enum ClinicSort
{
    Name,
    City,
    Status,
    NextOpen,
    Booked,
    Attention,
}

public sealed record ClinicFilter(
    string? Text = null,
    string? City = null,
    int? ServiceTypeId = null,
    string? AccreditationCode = null,
    ClinicStatus? Status = null,
    string? Attention = null,
    ClinicPreset? Preset = null)
{
    public bool Matches(ClinicOverview clinic) =>
        (Text is not { } text || Contains(clinic.Row.Facts.Name, text) || Contains(clinic.Row.Facts.City, text)
            || clinic.Row.Accreditations.Any(a => Contains(a.Code, text) || Contains(a.Name, text)))
        && (City is null || string.Equals(clinic.Row.Facts.City, City, StringComparison.OrdinalIgnoreCase))
        && (ServiceTypeId is not { } service || clinic.Row.Facts.ServiceTypeIds.Contains(service))
        && (AccreditationCode is null || clinic.Row.Accreditations.Any(a => string.Equals(a.Code, AccreditationCode, StringComparison.OrdinalIgnoreCase)))
        && (Status is null || clinic.Status == Status)
        && (Attention is null || clinic.Attention.Contains(Attention))
        && (Preset is not { } preset || Matches(preset, clinic));

    public static bool Matches(ClinicPreset preset, ClinicOverview clinic) => preset switch
    {
        ClinicPreset.Active => clinic.Status == ClinicStatus.Active,
        ClinicPreset.Booked => clinic.Booked > 0,
        ClinicPreset.NeedsAttention => clinic.Attention.Count > 0,
        ClinicPreset.ContractExpiring => clinic.Attention.Contains(ClinicAttentionCodes.ContractExpiring),
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, null),
    };

    private static bool Contains(string value, string text) => value.Contains(text, StringComparison.OrdinalIgnoreCase);
}

public static class ClinicBoard
{
    /// <summary>Clinics without the sorted value come last either way; equal ones by name.</summary>
    public static IEnumerable<ClinicOverview> Ordered(IEnumerable<ClinicOverview> clinics, ClinicSort sort, bool descending)
    {
        var ordered = sort switch
        {
            ClinicSort.City => By(clinics, _ => false, c => c.Row.Facts.City, descending, StringComparer.OrdinalIgnoreCase),
            ClinicSort.Status => By(clinics, _ => false, c => c.Status, descending),
            ClinicSort.NextOpen => By(clinics, c => c.NextOpenDay is null, c => c.NextOpenDay, descending),
            ClinicSort.Booked => By(clinics, c => c.BookedPercent is null, c => c.BookedPercent, descending),
            ClinicSort.Attention => By(clinics, c => c.Attention.Count == 0, c => Urgency(c), descending),
            _ => By(clinics, _ => false, c => c.Row.Facts.Name, descending, StringComparer.OrdinalIgnoreCase),
        };
        return ordered.ThenBy(c => c.Row.Facts.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Row.Facts.Id);
    }

    /// <summary>Counts what the list's presets find, so a tile and the rows it opens agree.</summary>
    public static ClinicTilesView Summary(IReadOnlyCollection<ClinicOverview> clinics)
    {
        int Count(ClinicPreset preset) => clinics.Count(c => ClinicFilter.Matches(preset, c));
        var offered = clinics.Where(c => c.Capacity > 0).ToList();
        return new ClinicTilesView(
            clinics.Count,
            Count(ClinicPreset.Active),
            clinics.Sum(c => c.Booked),
            Count(ClinicPreset.Booked),
            ClinicOverview.Percent(offered.Sum(c => c.Booked), offered.Sum(c => c.Capacity)),
            Count(ClinicPreset.NeedsAttention),
            Count(ClinicPreset.ContractExpiring));
    }

    private static int Urgency(ClinicOverview clinic) =>
        clinic.Attention.Count == 0 ? int.MaxValue : ClinicAttentionCodes.All.ToList().IndexOf(clinic.Attention[0]);

    private static IOrderedEnumerable<ClinicOverview> By<T>(
        IEnumerable<ClinicOverview> clinics, Func<ClinicOverview, bool> missing, Func<ClinicOverview, T> key, bool descending, IComparer<T>? comparer = null)
    {
        var known = clinics.OrderBy(missing);
        return descending ? known.ThenByDescending(key, comparer) : known.ThenBy(key, comparer);
    }
}
