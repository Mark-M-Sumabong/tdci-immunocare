using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.PemeCertificates;

// The Certificates tab's rows: its list, tiles, charts and export all read them, so a tile can't count differently from the
// rows it opens (peme-certificates.md, section 5.1).

/// <summary>One row of the list.</summary>
public sealed record CertificateEntry(WorkforcePerson Person, CrewCertificateRow Certificate);

/// <summary>The tiles. Every one counts required certificates only.</summary>
public enum CertificatePreset
{
    ToRenew,
    Expired,
    Expiring,

    /// <summary>In 31 to 90 days.</summary>
    Next,
    Renewing,
    Missing,
}

/// <param name="Required">Only required ones: what the charts count.</param>
public sealed record CertificateFilter(
    WorkforceFilter Crew,
    string? TypeCode = null,
    CertificateStatus? Status = null,
    CertificateRenewal? Renewal = null,
    bool Required = false,
    DateOnly? ExpiresFrom = null,
    DateOnly? ExpiresTo = null,
    CertificatePreset? Preset = null)
{
    public static readonly CertificateFilter Everything = new(new WorkforceFilter());

    public bool Matches(CertificateEntry entry, DateOnly today)
    {
        var row = entry.Certificate;
        return Crew.Matches(entry.Person, today)
            && (TypeCode is null || row.Type.Code == TypeCode)
            && (Status is null || row.Status == Status)
            && (Renewal is null || row.Renewal?.Renewal == Renewal)
            && (!Required || row.Required)
            && (ExpiresFrom is null || row.ExpiresOn >= ExpiresFrom)
            && (ExpiresTo is null || row.ExpiresOn <= ExpiresTo)
            && Preset switch
            {
                null => true,
                CertificatePreset.ToRenew => CertificateRenewalRules.IsToRenew(row, today),
                CertificatePreset.Expired => row is { Required: true, Status: CertificateStatus.Expired },
                CertificatePreset.Expiring => row is { Required: true, Status: CertificateStatus.Expiring },
                CertificatePreset.Next => CertificateRenewalRules.IsNext(row, today),
                CertificatePreset.Renewing => CertificateRenewalRules.IsBeingRenewed(row, today),
                CertificatePreset.Missing => row is { Required: true, Status: CertificateStatus.Missing },
                _ => throw new InvalidOperationException($"Unknown preset {Preset}."),
            };
    }
}

public enum CertificateSort
{
    /// <summary>The soonest first, so expired ones before all; missing ones and those that don't expire last.</summary>
    Expiry,
    Name,
    CrewId,
    Position,
    Vessel,
    Certificate,
    Status,
    Renewal,
    Joining,
}

public static class CertificateBoard
{
    /// <summary>This month and the eleven after it.</summary>
    public const int Months = 12;

    /// <summary>Every order ends with the name, the crew member, the type and the date, so pages never repeat or skip a row. Missing values go last either way.</summary>
    public static IEnumerable<CertificateEntry> Ordered(IEnumerable<CertificateEntry> entries, CertificateSort sort, bool descending)
    {
        IOrderedEnumerable<CertificateEntry> By<T>(Func<CertificateEntry, bool> missing, Func<CertificateEntry, T> key, IComparer<T>? comparer = null)
        {
            var known = entries.OrderBy(missing);
            return descending ? known.ThenByDescending(key, comparer) : known.ThenBy(key, comparer);
        }

        static bool Never(CertificateEntry entry) => false;
        var text = StringComparer.OrdinalIgnoreCase;
        var ordered = sort switch
        {
            CertificateSort.Name => By(Never, e => e.Person.Name, text),
            CertificateSort.CrewId => By(Never, e => e.Person.Row.EmployeeNumber, text),
            CertificateSort.Position => By(Never, e => e.Person.Row.Position, text),
            CertificateSort.Vessel => By(e => e.Person.Row.Onboard is null, e => e.Person.Row.Onboard?.Name ?? "", text),
            CertificateSort.Certificate => By(Never, e => e.Certificate.Type.SortOrder),
            CertificateSort.Status => By(Never, e => e.Certificate.Status),
            CertificateSort.Renewal => By(e => e.Certificate.Renewal is null, e => e.Certificate.Renewal?.Renewal),
            CertificateSort.Joining => By(e => e.Person.Joining is null, e => e.Person.Joining?.JoiningDate),
            _ => By(e => e.Certificate.ExpiresOn is null, e => e.Certificate.ExpiresOn),
        };
        return ordered
            .ThenBy(e => e.Person.Name, text).ThenBy(e => e.Person.Row.CrewId)
            .ThenBy(e => e.Certificate.Type.SortOrder).ThenBy(e => e.Certificate.ExpiresOn);
    }

    /// <summary>Only required certificates count, so it is the same for every viewer.</summary>
    public static CertificateSummaryView Summary(IReadOnlyList<CertificateEntry> entries, int crew, IReadOnlyList<CrewCertificateType> types, DateOnly today)
    {
        // Each number counts with the filter it opens, so the two always agree.
        List<CertificateEntry> Matching(CertificateFilter filter) => [.. entries.Where(e => filter.Matches(e, today))];
        static int CrewOf(IEnumerable<CertificateEntry> some) => some.Select(e => e.Person.Row.CrewId).Distinct().Count();
        CertificateTileView Tile(CertificatePreset preset)
        {
            var found = Matching(CertificateFilter.Everything with { Preset = preset });
            return new CertificateTileView(found.Count, CrewOf(found));
        }

        var month = new DateOnly(today.Year, today.Month, 1);
        return new CertificateSummaryView(
            today,
            crew,
            Tile(CertificatePreset.ToRenew),
            Tile(CertificatePreset.Expired),
            Tile(CertificatePreset.Expiring),
            Tile(CertificatePreset.Next),
            Tile(CertificatePreset.Renewing),
            Tile(CertificatePreset.Missing),
            [.. Enumerable.Range(0, Months).Select(i =>
            {
                // Those that ended earlier this month are expired: the tile has them.
                var (from, to) = (i == 0 ? today : month.AddMonths(i), month.AddMonths(i + 1).AddDays(-1));
                return new CertificateMonthView(from, to, Matching(CertificateFilter.Everything with { Required = true, ExpiresFrom = from, ExpiresTo = to }).Count);
            })],
            [.. types.Where(t => t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name, StringComparer.Ordinal).Select(type =>
            {
                var needed = Matching(CertificateFilter.Everything with { Required = true, TypeCode = type.Code });
                return new CertificateTypeShareView(
                    type.Code, type.Name,
                    WorkforceShareView.Of(CrewOf(needed.Where(e => e.Certificate.Status is CertificateStatus.Valid or CertificateStatus.Expiring)), CrewOf(needed)));
            }).Where(t => t.Valid.OutOf > 0)]);
    }
}

/// <summary>The list's parameters as they arrive; everything is optional.</summary>
public sealed record CertificateListInput
{
    /// <summary>Crew ID, name, position or vessel.</summary>
    public string? Q { get; init; }

    public string? Type { get; init; }

    public string? Status { get; init; }

    public string? Renewal { get; init; }

    public bool? Required { get; init; }

    public DateOnly? ExpiresFrom { get; init; }

    public DateOnly? ExpiresTo { get; init; }

    public int? Vessel { get; init; }

    public string? Position { get; init; }

    public string? Preset { get; init; }

    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public sealed record CertificateListQuery(CertificateFilter Filter, CertificateSort Sort, bool Descending, int Page, int PageSize)
{
    /// <summary>The standard types' positions, by their code.</summary>
    private static readonly Dictionary<string, int> TypeCodes =
        StandardCrewRecords.CertificateTypes.Select((t, i) => (t.Code, i)).ToDictionary(t => t.Code, t => t.i, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, CertificateStatus> Statuses = PemeCertificateCodes.Names<CertificateStatus>(CrewRecordCodes.Of);
    private static readonly Dictionary<string, CertificateRenewal> Renewals = PemeCertificateCodes.Names<CertificateRenewal>(PemeCertificateCodes.Of);

    private static readonly Dictionary<string, CertificatePreset> Presets = new(StringComparer.OrdinalIgnoreCase)
    {
        ["to-renew"] = CertificatePreset.ToRenew,
        ["expired"] = CertificatePreset.Expired,
        ["expiring"] = CertificatePreset.Expiring,
        ["next"] = CertificatePreset.Next,
        ["renewing"] = CertificatePreset.Renewing,
        ["missing"] = CertificatePreset.Missing,
    };

    private static readonly Dictionary<string, CertificateSort> Sorts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["expiry"] = CertificateSort.Expiry,
        ["name"] = CertificateSort.Name,
        ["crewId"] = CertificateSort.CrewId,
        ["position"] = CertificateSort.Position,
        ["vessel"] = CertificateSort.Vessel,
        ["certificate"] = CertificateSort.Certificate,
        ["status"] = CertificateSort.Status,
        ["renewal"] = CertificateSort.Renewal,
        ["joining"] = CertificateSort.Joining,
    };

    /// <summary>The code as it is stored; null when not given, or with an error.</summary>
    public static string? KnownType(string? value, FieldErrors errors) =>
        CrewRecordListQuery.Known(value, "type", TypeCodes, errors) is { } index ? StandardCrewRecords.CertificateTypes[index].Code : null;

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    public static CertificateListQuery? Create(CertificateListInput input, FieldErrors errors)
    {
        var crew = PemeCertificateCodes.CrewFilter(input.Q, input.Vessel, input.Position, errors);
        if (input.ExpiresFrom > input.ExpiresTo)
        {
            errors.Add("expiresTo", "The last day must be on or after the first.");
        }

        var filter = new CertificateFilter(
            crew,
            KnownType(input.Type, errors),
            CrewRecordListQuery.Known(input.Status, "status", Statuses, errors),
            CrewRecordListQuery.Known(input.Renewal, "renewal", Renewals, errors),
            input.Required == true,
            input.ExpiresFrom,
            input.ExpiresTo,
            CrewRecordListQuery.Known(input.Preset, "preset", Presets, errors));
        var (sort, descending) = PemeCertificateCodes.SortOf(input.Sort, Sorts, errors);
        var (page, size) = PemeCertificateCodes.PageOf(input.Page, input.PageSize, errors);
        return errors.IsEmpty ? new CertificateListQuery(filter, sort ?? CertificateSort.Expiry, descending, page, size) : null;
    }
}
