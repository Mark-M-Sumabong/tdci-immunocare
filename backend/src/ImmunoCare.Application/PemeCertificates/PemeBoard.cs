using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.PemeCertificates;

// The PEME tab's rows, for one viewer: only requests they may open (peme-certificates.md, section 5.2).

// ---- What the store answers ----

/// <param name="Planned">The crew member's planned deployments, also those whose date has passed.</param>
/// <param name="ValidUntil">Outcome, like <see cref="PemeFacts.Clearance"/>.</param>
public sealed record PemeRequestRow(
    int RequestId,
    string RequestNumber,
    int CrewId,
    string EmployeeNumber,
    string FamilyName,
    string GivenName,
    string Position,
    NamedReference? Clinic,
    TimeOnly? AppointmentTime,
    PemeFacts Facts,
    DateTimeOffset? CompletedAt,
    DateOnly? ValidUntil,
    IReadOnlyList<PlannedDeployment> Planned);

// ---- One PEME ----

/// <param name="Waiting">Null when completed.</param>
/// <param name="CompletedOn">On the company's calendar.</param>
public sealed record PemeEntry(
    PemeRequestRow Row, string Name, PemeWaiting? Waiting, bool Late, PlannedDeployment? Next, DateOnly? CompletedOn)
{
    public static PemeEntry Of(PemeRequestRow row, bool canSeeOutcome, WorkingCalendar calendar, DateTimeOffset now)
    {
        var today = calendar.DateOf(now);
        var next = WorkforcePerson.NextOf(row.Planned, today);
        return new PemeEntry(
            row,
            $"{row.FamilyName.Trim()}, {row.GivenName.Trim()}",
            PemeRules.WaitingFor(row.Facts, canSeeOutcome, calendar, now),
            PemeRules.IsLate(row.Facts.Stage, row.Facts.TargetDate, next is null ? null : PlannedJoining.Of(next.JoiningDate, 0), today),
            next,
            row.CompletedAt is { } completed ? calendar.DateOf(completed) : null);
    }
}

/// <param name="Waiting">Any of these; empty for all.</param>
/// <param name="Completed">Completed ones instead of open ones.</param>
public sealed record PemeFilter(
    string? Text = null,
    IReadOnlyList<PemeWait>? Waiting = null,
    int? ClinicId = null,
    DateOnly? AppointmentFrom = null,
    DateOnly? AppointmentTo = null,
    bool Late = false,
    bool Completed = false)
{
    public bool Matches(PemeEntry entry) =>
        (entry.Waiting is null) == Completed
        && (Text is null || new[] { entry.Row.RequestNumber, entry.Row.EmployeeNumber, entry.Name, $"{entry.Row.GivenName.Trim()} {entry.Row.FamilyName.Trim()}", entry.Row.Position }
            .Any(v => v.Contains(Text, StringComparison.OrdinalIgnoreCase)))
        && (Waiting is null or [] || (entry.Waiting is { } waiting && Waiting.Contains(waiting.For)))
        && (ClinicId is null || entry.Row.Clinic?.Id == ClinicId)
        && (AppointmentFrom is null || entry.Row.Facts.AppointmentDate >= AppointmentFrom)
        && (AppointmentTo is null || entry.Row.Facts.AppointmentDate <= AppointmentTo)
        && (!Late || entry.Late);
}

public enum PemeSort
{
    /// <summary>Those that won't finish in time first, then who waits longest; the latest completed first.</summary>
    Attention,
    RequestNumber,
    Name,
    CrewId,
    Clinic,
    Appointment,
    Waiting,
    Since,
    Target,
    Joining,
}

public static class PemeBoard
{
    /// <summary>Every order ends with the request's id, so pages never repeat or skip a row. Missing values go last either way.</summary>
    public static IEnumerable<PemeEntry> Ordered(IEnumerable<PemeEntry> entries, PemeSort sort, bool descending)
    {
        IOrderedEnumerable<PemeEntry> By<T>(Func<PemeEntry, bool> missing, Func<PemeEntry, T> key, IComparer<T>? comparer = null)
        {
            var known = entries.OrderBy(missing);
            return descending ? known.ThenByDescending(key, comparer) : known.ThenBy(key, comparer);
        }

        static bool Never(PemeEntry entry) => false;
        var text = StringComparer.OrdinalIgnoreCase;
        var ordered = sort switch
        {
            PemeSort.RequestNumber => By(Never, e => e.Row.RequestNumber, text),
            PemeSort.Name => By(Never, e => e.Name, text),
            PemeSort.CrewId => By(Never, e => e.Row.EmployeeNumber, text),
            PemeSort.Clinic => By(e => e.Row.Clinic is null, e => e.Row.Clinic?.Name ?? "", text),
            PemeSort.Appointment => By(e => e.Row.Facts.AppointmentDate is null, e => (e.Row.Facts.AppointmentDate, e.Row.AppointmentTime)),
            PemeSort.Waiting => By(e => e.Waiting is null, e => e.Waiting?.For),
            PemeSort.Since => By(e => e.Waiting is null, e => e.Waiting?.Since),
            PemeSort.Target => By(Never, e => e.Row.Facts.TargetDate),
            PemeSort.Joining => By(e => e.Next is null, e => e.Next?.JoiningDate),
            _ => entries.OrderByDescending(e => e.Late).ThenBy(e => e.Waiting?.Since).ThenByDescending(e => e.CompletedOn),
        };
        return ordered.ThenBy(e => e.Row.RequestId);
    }

    /// <summary>Over every open PEME of the viewer, whatever is filtered.</summary>
    public static PemeCountsView Counts(IReadOnlyList<PemeEntry> entries)
    {
        // Each number counts with the filter it opens, so the two always agree.
        int Count(PemeFilter filter) => entries.Count(filter.Matches);
        int Waiting(params PemeWait[] steps) => Count(new PemeFilter(Waiting: steps));
        return new PemeCountsView(
            Count(new PemeFilter()),
            Waiting(PemeWait.Answer, PemeWait.Approval),
            Waiting(PemeWait.Confirmation),
            Waiting(PemeWait.Missed),
            Waiting(PemeWait.Appointment),
            Waiting(PemeWait.Examination),
            Waiting(PemeWait.Results, PemeWait.Evaluation, PemeWait.Release, PemeWait.UnderReview),
            Count(new PemeFilter(Late: true)));
    }
}

/// <summary>The list's parameters as they arrive; everything is optional.</summary>
public sealed record PemeListInput
{
    /// <summary>Request number, Crew ID, name or position.</summary>
    public string? Q { get; init; }

    /// <summary>One or more codes, with commas.</summary>
    public string? Waiting { get; init; }

    public int? Clinic { get; init; }

    public DateOnly? AppointmentFrom { get; init; }

    public DateOnly? AppointmentTo { get; init; }

    public bool? Late { get; init; }

    public bool? Completed { get; init; }

    public string? Sort { get; init; }

    public int? Page { get; init; }

    public int? PageSize { get; init; }
}

public sealed record PemeListQuery(PemeFilter Filter, PemeSort Sort, bool Descending, int Page, int PageSize)
{
    private static readonly Dictionary<string, PemeSort> Sorts = new(StringComparer.OrdinalIgnoreCase)
    {
        ["attention"] = PemeSort.Attention,
        ["requestNumber"] = PemeSort.RequestNumber,
        ["name"] = PemeSort.Name,
        ["crewId"] = PemeSort.CrewId,
        ["clinic"] = PemeSort.Clinic,
        ["appointment"] = PemeSort.Appointment,
        ["waiting"] = PemeSort.Waiting,
        ["since"] = PemeSort.Since,
        ["target"] = PemeSort.Target,
        ["joining"] = PemeSort.Joining,
    };

    /// <summary>The query when the parameters are valid, else null with the field errors.</summary>
    /// <param name="canSeeOutcome">Without it, the two review steps are unknown, like any other wrong name.</param>
    public static PemeListQuery? Create(PemeListInput input, bool canSeeOutcome, FieldErrors errors)
    {
        var text = PemeCertificateCodes.CrewFilter(input.Q, null, null, errors).Text;
        var known = PemeRules.Visible(canSeeOutcome).ToDictionary(PemeCertificateCodes.Of, w => w, StringComparer.OrdinalIgnoreCase);
        var codes = (input.Waiting ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (!codes.All(known.ContainsKey))
        {
            errors.Add("waiting", $"Use one or more of: {string.Join(", ", known.Keys)}.");
        }

        if (input.AppointmentFrom > input.AppointmentTo)
        {
            errors.Add("appointmentTo", "The last day must be on or after the first.");
        }

        var (sort, descending) = PemeCertificateCodes.SortOf(input.Sort, Sorts, errors);
        var (page, size) = PemeCertificateCodes.PageOf(input.Page, input.PageSize, errors);
        return errors.IsEmpty
            ? new PemeListQuery(
                new PemeFilter(text, [.. codes.Select(c => known[c]).Distinct()], input.Clinic, input.AppointmentFrom, input.AppointmentTo, input.Late == true, input.Completed == true),
                sort ?? PemeSort.Attention, descending, page, size)
            : null;
    }
}
