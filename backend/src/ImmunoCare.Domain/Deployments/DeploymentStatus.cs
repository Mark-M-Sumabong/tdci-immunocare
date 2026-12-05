namespace ImmunoCare.Domain.Deployments;

public enum DeploymentStatus
{
    /// <summary>Lined up; the crew member has not joined the vessel yet.</summary>
    Planned,

    /// <summary>The crew member is on board.</summary>
    Onboard,

    /// <summary>Signed off at the end of the contract.</summary>
    Completed,

    Cancelled,
}
