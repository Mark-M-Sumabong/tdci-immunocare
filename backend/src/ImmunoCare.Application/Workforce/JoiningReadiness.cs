using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Workforce;

// Who can join a vessel, who can't, and why (workforce-readiness.md, section 3). All pure; the clock is passed in as the
// client's date. Readiness itself stays CrewCompliance.ReadinessOf: this asks the same rule about another day.

/// <summary>Whether a crew member can join on their planned date; worked out on read, never stored.</summary>
public enum JoiningReadiness
{
    ReadyToJoin,

    /// <summary>The same, and the latest examination says Fit with Restrictions.</summary>
    ReadyWithRestrictions,

    /// <summary>Ready today, but a critical certificate ends too early.</summary>
    ExpiresBeforeJoining,

    /// <summary>Not ready today.</summary>
    NotReady,

    /// <summary>The joining date has passed and the deployment is still planned.</summary>
    Overdue,
}

/// <summary>Why someone isn't ready, in the order shown: the first is the main one.</summary>
public enum WorkforceBlockerKind
{
    /// <summary>The latest examination didn't clear them. Unfit and Pending alike: which one is clinical, so nothing says it.</summary>
    NotCleared,

    NoRecord,
    CertificateExpired,

    /// <summary>None on file, or the one on file isn't acceptable: which of the two is clinical.</summary>
    CertificateMissing,

    ExpiresBeforeJoining,
}

/// <summary>Who has to act on a blocker.</summary>
public enum WorkforceActor
{
    Medical,
    Crewing,
}

/// <param name="CertificateTypeId">For the blockers about a certificate.</param>
/// <param name="ExpiresOn">Its last valid day, for an expired or an expiring one.</param>
public sealed record WorkforceBlocker(WorkforceBlockerKind Kind, int? CertificateTypeId = null, DateOnly? ExpiresOn = null)
{
    public WorkforceActor Actor => Kind is WorkforceBlockerKind.NotCleared or WorkforceBlockerKind.CertificateMissing
        ? WorkforceActor.Medical
        : WorkforceActor.Crewing;
}

/// <summary>The next planned joining, and until when the critical certificates must last.</summary>
public sealed record PlannedJoining(DateOnly JoiningDate, DateOnly CoverUntil)
{
    /// <param name="marginDays">Days after joining the certificates must still cover (a company setting); 0 checks the joining day only.</param>
    public static PlannedJoining Of(DateOnly joiningDate, int marginDays)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(marginDays);
        return new PlannedJoining(joiningDate, joiningDate.AddDays(marginDays));
    }

    public bool IsOverdue(DateOnly today) => JoiningDate < today;
}

public static class WorkforceRules
{
    /// <summary>Joining from today up to and including this many days ahead is "soon".</summary>
    public const int JoiningSoonDays = 30;

    /// <summary>The Expiring tile: a critical certificate that ends from today up to and including this many days ahead.</summary>
    public const int ExpiringDays = 60;

    public static bool IsReady(ClearanceReadiness readiness) =>
        readiness is ClearanceReadiness.ReadyForOnboarding or ClearanceReadiness.ReadyWithRestrictions;

    public static bool IsReady(JoiningReadiness readiness) =>
        readiness is JoiningReadiness.ReadyToJoin or JoiningReadiness.ReadyWithRestrictions;

    /// <summary>Overdue first, then today, then the joining date (section 3.2).</summary>
    public static JoiningReadiness JoiningOf(CrewRecordFacts facts, PlannedJoining joining, DateOnly today)
    {
        if (joining.IsOverdue(today))
        {
            return JoiningReadiness.Overdue;
        }

        if (!IsReady(CrewCompliance.ReadinessOf(facts, today)))
        {
            return JoiningReadiness.NotReady;
        }

        return CrewCompliance.ReadinessOf(facts, joining.CoverUntil) switch
        {
            ClearanceReadiness.ReadyForOnboarding => JoiningReadiness.ReadyToJoin,
            ClearanceReadiness.ReadyWithRestrictions => JoiningReadiness.ReadyWithRestrictions,
            _ => JoiningReadiness.ExpiresBeforeJoining,
        };
    }

    public static bool IsJoiningSoon(PlannedJoining? joining, DateOnly today) =>
        joining is not null && !joining.IsOverdue(today) && joining.JoiningDate <= today.AddDays(JoiningSoonDays);

    /// <summary>Ready now, with a critical certificate that ends within <see cref="ExpiringDays"/> days.</summary>
    public static bool IsExpiringSoon(CrewRecordFacts facts, DateOnly today) =>
        IsReady(CrewCompliance.ReadinessOf(facts, today)) && facts.CriticalExpiry <= today.AddDays(ExpiringDays);

    /// <summary>
    /// The first of <see cref="Blockers"/>, from the profile alone, for the filters and counts. Null when nothing is in the way.
    /// </summary>
    public static WorkforceBlockerKind? MainBlocker(CrewRecordFacts facts, PlannedJoining? joining, DateOnly today) =>
        StatusBlocker(facts.MedicalStatus)
        ?? (facts.CriticalExpiry < today ? WorkforceBlockerKind.CertificateExpired
            : facts.CriticalMissing ? WorkforceBlockerKind.CertificateMissing
            : joining is not null && !joining.IsOverdue(today) && facts.CriticalExpiry < joining.CoverUntil ? WorkforceBlockerKind.ExpiresBeforeJoining
            : null);

    /// <summary>Everything in the way, by name of certificate. Only critical requirements that apply can block.</summary>
    /// <param name="lines">The crew member's lines from <see cref="CrewCompliance.Lines"/>, for today.</param>
    /// <param name="joining">Null without a planned deployment; an overdue one adds nothing.</param>
    public static IReadOnlyList<WorkforceBlocker> Blockers(
        CrewMedicalStatus status, IEnumerable<CertificateLine> lines, PlannedJoining? joining, DateOnly today)
    {
        var blockers = new List<WorkforceBlocker>();
        if (StatusBlocker(status) is { } kind)
        {
            blockers.Add(new WorkforceBlocker(kind));
        }

        var coverUntil = joining is not null && !joining.IsOverdue(today) ? joining.CoverUntil : today;
        foreach (var type in lines.Where(l => l.Required && l.IsCritical).GroupBy(l => l.CertificateTypeId))
        {
            var usable = type.Where(l => l.Certificate is not null && !l.HasProblem).Select(l => l.Certificate!.ExpiresOn).ToList();
            if (usable.Count == 0)
            {
                blockers.Add(new WorkforceBlocker(WorkforceBlockerKind.CertificateMissing, type.Key));
            }
            else if (!usable.Contains(null) && usable.Max() is { } expiry && expiry < coverUntil)
            {
                blockers.Add(new WorkforceBlocker(
                    expiry < today ? WorkforceBlockerKind.CertificateExpired : WorkforceBlockerKind.ExpiresBeforeJoining, type.Key, expiry));
            }
        }

        return [.. blockers.OrderBy(b => b.Kind).ThenBy(b => b.ExpiresOn).ThenBy(b => b.CertificateTypeId)];
    }

    /// <summary>
    /// Joining soon, not ready, and nothing under way that will fix it in time (section 3.5): the list to work from.
    /// </summary>
    public static bool NeedsAttention(JoiningReadiness? readiness, PlannedJoining? joining, WorkforceProgress progress, DateOnly today) =>
        IsJoiningSoon(joining, today)
        && readiness is JoiningReadiness.NotReady or JoiningReadiness.ExpiresBeforeJoining
        && progress != WorkforceProgress.InTime;

    private static WorkforceBlockerKind? StatusBlocker(CrewMedicalStatus status) => status switch
    {
        CrewMedicalStatus.FitToWork or CrewMedicalStatus.FitWithRestrictions => null,
        CrewMedicalStatus.NoRecord => WorkforceBlockerKind.NoRecord,
        _ => WorkforceBlockerKind.NotCleared,
    };
}
