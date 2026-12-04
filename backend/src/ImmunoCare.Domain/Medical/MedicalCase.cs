using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Medical;

/// <summary>Something a crew member must resolve before being ready again (shown under "For Action").</summary>
public sealed class MedicalCase : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public CrewMember CrewMember { get; set; } = null!;

    /// <summary>What is missing or needs doing, e.g. "Expired Medical Certificate".</summary>
    public required string Requirement { get; set; }

    public MedicalCaseStatus Status { get; set; }

    public DateOnly DueDate { get; set; }

    public DateTimeOffset OpenedAt { get; set; }

    /// <summary>Null while the case is open.</summary>
    public DateTimeOffset? ResolvedAt { get; set; }
}
