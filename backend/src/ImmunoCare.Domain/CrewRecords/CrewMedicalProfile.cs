using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.CrewRecords;

/// <summary>
/// One row per crew member (table <c>CrewMedicalProfiles</c>): what only a change can move, recalculated in the
/// transaction that changes an entry or certificate. Compliance, readiness and validity compare these dates with today
/// on every read, so nothing goes stale at midnight and no job is needed (decision 3). Every command that changes the
/// crew member's records locks this row first.
/// </summary>
public sealed class CrewMedicalProfile : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    /// <summary>The latest active examination.</summary>
    public int? CurrentEntryId { get; set; }

    public CrewMedicalStatus MedicalStatus { get; private set; }

    /// <summary>A critical requirement has no usable certificate.</summary>
    public bool CriticalMissing { get; private set; }

    public bool NonCriticalMissing { get; private set; }

    /// <summary>The earliest expiry among the certificates that meet a critical requirement.</summary>
    public DateOnly? CriticalExpiry { get; private set; }

    public DateOnly? NonCriticalExpiry { get; private set; }

    /// <summary>The earliest expiry of any certificate in use, required or not.</summary>
    public DateOnly? NextExpiry { get; private set; }

    /// <summary>The Fit-to-Work Clearance's last valid day; null without a usable one.</summary>
    public DateOnly? ClearanceValidUntil { get; private set; }

    /// <summary>
    /// The certificate types this crew member needs by the matrix, so the hub can count who needs a type and whose
    /// required certificate is expiring. Undecided conditions aren't in it.
    /// </summary>
    public List<int> RequiredTypeIds { get; private set; } = [];

    /// <summary>Concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    public CrewRecordFacts Facts =>
        new(MedicalStatus, CriticalMissing, NonCriticalMissing, CriticalExpiry, NonCriticalExpiry, NextExpiry, ClearanceValidUntil);

    public void Apply(int? currentEntryId, CrewRecordFacts facts, IEnumerable<int> requiredTypeIds)
    {
        var required = requiredTypeIds.Distinct().Order().ToList();
        if (!RequiredTypeIds.SequenceEqual(required))
        {
            RequiredTypeIds = required;
        }

        CurrentEntryId = currentEntryId;
        MedicalStatus = facts.MedicalStatus;
        CriticalMissing = facts.CriticalMissing;
        NonCriticalMissing = facts.NonCriticalMissing;
        CriticalExpiry = facts.CriticalExpiry;
        NonCriticalExpiry = facts.NonCriticalExpiry;
        NextExpiry = facts.NextExpiry;
        ClearanceValidUntil = facts.ClearanceValidUntil;
    }
}

/// <summary>The profile's stored facts: no status that depends on today's date.</summary>
public sealed record CrewRecordFacts(
    CrewMedicalStatus MedicalStatus,
    bool CriticalMissing,
    bool NonCriticalMissing,
    DateOnly? CriticalExpiry,
    DateOnly? NonCriticalExpiry,
    DateOnly? NextExpiry,
    DateOnly? ClearanceValidUntil);
