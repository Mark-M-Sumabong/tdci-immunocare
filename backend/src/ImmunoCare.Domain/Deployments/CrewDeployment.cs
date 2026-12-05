using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.Crew;

namespace ImmunoCare.Domain.Deployments;

/// <summary>A crew member's assignment to a vessel (the wizard's "Deployment / Assignment").</summary>
public sealed class CrewDeployment : AuditableEntity, IClientOwned
{
    public const int PositionMaxLength = 100;

    public int ClientId { get; set; }

    public int CrewMemberId { get; set; }

    public CrewMember CrewMember { get; set; } = null!;

    public int VesselId { get; set; }

    public Vessel Vessel { get; set; } = null!;

    /// <summary>The position on board for this assignment, e.g. "Able Seaman".</summary>
    public required string Position { get; set; }

    /// <summary>Planned or actual date of joining the vessel (a calendar date, no time).</summary>
    public DateOnly JoiningDate { get; set; }

    public DeploymentStatus Status { get; set; }

    /// <summary>Whether a medical request can still be raised for this assignment.</summary>
    public bool IsCurrent => Status is DeploymentStatus.Planned or DeploymentStatus.Onboard;
}
