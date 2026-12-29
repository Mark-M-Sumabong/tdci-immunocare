using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Workforce;

// The company's crew with their readiness worked out. The list, tiles, charts, panel and export all read it, so there is
// one form of every rule and a tile can't count differently from the rows it opens.

// ---- What the store answers ----

public sealed record PlannedDeployment(int Id, NamedReference Vessel, string Position, DateOnly JoiningDate);

/// <param name="Facts">Null without a profile, which reads as having no record.</param>
/// <param name="Planned">Every planned deployment, also those whose date has passed.</param>
public sealed record WorkforceCrewRow(
    int CrewId, string EmployeeNumber, string FamilyName, string GivenName, string Position,
    CrewRecordFacts? Facts, NamedReference? Onboard, IReadOnlyList<PlannedDeployment> Planned);

/// <param name="Requests">The open requests by crew member, whoever may open them.</param>
public sealed record WorkforceData(
    IReadOnlyList<WorkforceCrewRow> Crew,
    ILookup<int, WorkforceRequest> Requests,
    IReadOnlyList<CrewCertificateType> Types,
    int TargetPercent,
    int MarginDays);

/// <param name="Certificates">Those in use.</param>
public sealed record WorkforceRecords(IReadOnlyList<CrewCertificate> Certificates, IReadOnlyList<ResolvedRequirement> Requirements);

// ---- One crew member ----

public sealed class WorkforcePerson
{
    private WorkforcePerson(WorkforceCrewRow row, PlannedDeployment? next, int marginDays, DateOnly today)
    {
        Row = row;
        Name = $"{row.FamilyName.Trim()}, {row.GivenName.Trim()}";
        Facts = row.Facts ?? CrewRecordRowView.NoFacts;
        Next = next;
        Joining = next is null ? null : PlannedJoining.Of(next.JoiningDate, marginDays);
        Readiness = CrewCompliance.ReadinessOf(Facts, today);
        OnJoining = Joining is null ? null : WorkforceRules.JoiningOf(Facts, Joining, today);
        MainBlocker = WorkforceRules.MainBlocker(Facts, Joining, today);
    }

    public WorkforceCrewRow Row { get; }

    public string Name { get; }

    public CrewRecordFacts Facts { get; }

    public PlannedDeployment? Next { get; }

    public PlannedJoining? Joining { get; }

    public ClearanceReadiness Readiness { get; }

    public JoiningReadiness? OnJoining { get; }

    public WorkforceBlockerKind? MainBlocker { get; }

    public WorkforceProgressResult Progress { get; private set; } = WorkforceProgressResult.Nothing;

    public static WorkforcePerson Of(WorkforceCrewRow row, int marginDays, DateOnly today) =>
        new(row, NextOf(row.Planned, today), marginDays, today);

    /// <summary>
    /// The earliest joining still to come. Nothing in the app completes a deployment, so an old one left Planned must not
    /// hide the next; only without one to come does the latest that passed count, as overdue.
    /// </summary>
    public static PlannedDeployment? NextOf(IReadOnlyList<PlannedDeployment> planned, DateOnly today) =>
        planned.Where(d => d.JoiningDate >= today).OrderBy(d => d.JoiningDate).ThenBy(d => d.Id).FirstOrDefault()
        ?? planned.OrderByDescending(d => d.JoiningDate).ThenByDescending(d => d.Id).FirstOrDefault();

    /// <summary>Everything in the way, from the certificates themselves.</summary>
    public IReadOnlyList<WorkforceBlocker> Blockers(WorkforceRecords records, DateOnly today) =>
        WorkforceRules.Blockers(Facts.MedicalStatus, CrewCompliance.Lines(records.Certificates, records.Requirements, today), Joining, today);

    public void SetProgress(WorkforceProgressResult progress) => Progress = progress;

    public bool NeedsAttention(DateOnly today) => WorkforceRules.NeedsAttention(OnJoining, Joining, Progress.Progress, today);
}

// ---- Filters and tiles ----

public enum WorkforcePreset
{
    ReadyNow,
    JoiningSoon,
    ReadyToJoin,
    NeedsAttention,
    ExpiringSoon,
}

/// <param name="VesselId">On board of it, or joining it next.</param>
/// <param name="JoiningVesselId">Joining it next: the By vessel table.</param>
/// <param name="Blocker">The main one.</param>
public sealed record WorkforceFilter(
    string? Text = null,
    int? VesselId = null,
    int? JoiningVesselId = null,
    string? Position = null,
    ClearanceReadiness? Readiness = null,
    JoiningReadiness? OnJoining = null,
    WorkforceBlockerKind? Blocker = null,
    WorkforceProgress? Progress = null,
    DateOnly? JoiningFrom = null,
    DateOnly? JoiningTo = null,
    WorkforcePreset? Preset = null)
{
    public bool Matches(WorkforcePerson person, DateOnly today) =>
        (Text is null || new[]
            {
                person.Row.EmployeeNumber, person.Name, $"{person.Row.GivenName.Trim()} {person.Row.FamilyName.Trim()}", person.Row.Position,
                person.Row.Onboard?.Name, person.Next?.Vessel.Name,
            }.Any(v => v?.Contains(Text, StringComparison.OrdinalIgnoreCase) == true))
        && (VesselId is null || person.Row.Onboard?.Id == VesselId || person.Next?.Vessel.Id == VesselId)
        && (JoiningVesselId is null || person.Next?.Vessel.Id == JoiningVesselId)
        && (Position is null || string.Equals(person.Row.Position, Position, StringComparison.OrdinalIgnoreCase))
        && (Readiness is null || person.Readiness == Readiness)
        && (OnJoining is null || person.OnJoining == OnJoining)
        && (Blocker is null || person.MainBlocker == Blocker)
        && (Progress is null || person.Progress.Progress == Progress)
        && (JoiningFrom is null || person.Joining?.JoiningDate >= JoiningFrom)
        && (JoiningTo is null || person.Joining?.JoiningDate <= JoiningTo)
        && Preset switch
        {
            null => true,
            WorkforcePreset.ReadyNow => WorkforceRules.IsReady(person.Readiness),
            WorkforcePreset.JoiningSoon => WorkforceRules.IsJoiningSoon(person.Joining, today),
            WorkforcePreset.ReadyToJoin => WorkforceRules.IsJoiningSoon(person.Joining, today) && WorkforceRules.IsReady(person.OnJoining!.Value),
            WorkforcePreset.NeedsAttention => person.NeedsAttention(today),
            WorkforcePreset.ExpiringSoon => WorkforceRules.IsExpiringSoon(person.Facts, today),
            _ => throw new InvalidOperationException($"Unknown preset {Preset}."),
        };
}

public enum WorkforceSort
{
    /// <summary>Needs attention first, then the soonest joining, overdue ones and those without a joining last.</summary>
    Attention,
    Joining,
    Name,
    CrewId,
    Position,
    Vessel,
    Readiness,
    OnJoining,
    Blocker,
}

public static class WorkforceBoard
{
    public const int Weeks = 12;

    /// <summary>Every order ends with the name and the id, so pages never repeat or skip a row. Missing values go last either way.</summary>
    public static IEnumerable<WorkforcePerson> Ordered(IEnumerable<WorkforcePerson> people, WorkforceSort sort, bool descending, DateOnly today)
    {
        IOrderedEnumerable<WorkforcePerson> By<T>(Func<WorkforcePerson, bool> missing, Func<WorkforcePerson, T> key, IComparer<T>? comparer = null)
        {
            var known = people.OrderBy(missing);
            return descending ? known.ThenByDescending(key, comparer) : known.ThenBy(key, comparer);
        }

        static bool Never(WorkforcePerson person) => false;
        var text = StringComparer.OrdinalIgnoreCase;
        var ordered = sort switch
        {
            WorkforceSort.Joining => By(p => p.Joining is null, p => p.Joining?.JoiningDate),
            WorkforceSort.Name => By(Never, p => p.Name, text),
            WorkforceSort.CrewId => By(Never, p => p.Row.EmployeeNumber, text),
            WorkforceSort.Position => By(Never, p => p.Row.Position, text),
            WorkforceSort.Vessel => By(p => p.Next is null && p.Row.Onboard is null, p => (p.Next?.Vessel ?? p.Row.Onboard)?.Name ?? "", text),
            WorkforceSort.Readiness => By(Never, p => p.Readiness),
            WorkforceSort.OnJoining => By(p => p.OnJoining is null, p => p.OnJoining),
            WorkforceSort.Blocker => By(p => p.MainBlocker is null, p => p.MainBlocker),
            _ => people
                .OrderBy(p => p.NeedsAttention(today) ? 0 : p.Joining is null ? 3 : p.Joining.IsOverdue(today) ? 2 : 1)
                .ThenBy(p => p.Joining?.JoiningDate),
        };
        return ordered.ThenBy(p => p.Name, text).ThenBy(p => p.Row.CrewId);
    }

    public static WorkforceSummaryView Summary(IReadOnlyList<WorkforcePerson> people, int targetPercent, int marginDays, DateOnly today)
    {
        // Each tile counts with the filter it opens, so the two always agree.
        int Count(WorkforceFilter filter) => people.Count(p => filter.Matches(p, today));
        var soon = Count(new WorkforceFilter(Preset: WorkforcePreset.JoiningSoon));
        return new WorkforceSummaryView(
            today,
            people.Count,
            WorkforceShareView.Of(Count(new WorkforceFilter(Preset: WorkforcePreset.ReadyNow)), people.Count),
            soon,
            WorkforceShareView.Of(Count(new WorkforceFilter(Preset: WorkforcePreset.ReadyToJoin)), soon),
            Count(new WorkforceFilter(Preset: WorkforcePreset.NeedsAttention)),
            Count(new WorkforceFilter(Preset: WorkforcePreset.ExpiringSoon)),
            Count(new WorkforceFilter(OnJoining: JoiningReadiness.Overdue)),
            targetPercent,
            marginDays,
            [.. Enum.GetValues<ClearanceReadiness>().Select(r => new WorkforceCountView(CrewRecordCodes.Of(r), Count(new WorkforceFilter(Readiness: r))))],
            [.. Enum.GetValues<WorkforceBlockerKind>().Select(b => new WorkforceCountView(WorkforceCodes.Of(b), Count(new WorkforceFilter(Blocker: b))))],
            [.. WeeksFrom(today).Select(week =>
            {
                var joining = people.Where(p => new WorkforceFilter(JoiningFrom: week.From, JoiningTo: week.To).Matches(p, today)).ToList();
                var ready = joining.Count(p => WorkforceRules.IsReady(p.OnJoining!.Value));
                return new WorkforceWeekView(week.From, week.To, ready, joining.Count - ready);
            })],
            [.. people
                .Where(p => p.Joining is { } joining && !joining.IsOverdue(today))
                .GroupBy(p => p.Next!.Vessel)
                .Select(vessel =>
                {
                    var joiningSoon = vessel.Where(p => WorkforceRules.IsJoiningSoon(p.Joining, today)).ToList();
                    var ready = joiningSoon.Count(p => WorkforceRules.IsReady(p.OnJoining!.Value));
                    return new WorkforceVesselView(
                        vessel.Key, joiningSoon.Count, ready, joiningSoon.Count - ready, vessel.Min(p => p.Joining!.JoiningDate));
                })
                .OrderBy(v => v.NextJoining).ThenBy(v => v.Vessel.Name, StringComparer.OrdinalIgnoreCase).ThenBy(v => v.Vessel.Id)]);
    }

    /// <summary>Twelve weeks, Monday to Sunday, the first one cut to start today.</summary>
    public static IEnumerable<(DateOnly From, DateOnly To)> WeeksFrom(DateOnly today)
    {
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        return Enumerable.Range(0, Weeks).Select(i => (i == 0 ? today : monday.AddDays(7 * i), monday.AddDays((7 * i) + 6)));
    }
}
