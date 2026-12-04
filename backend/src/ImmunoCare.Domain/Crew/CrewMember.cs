using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Crew;

/// <summary>A seafarer or employee whose medical readiness ImmunoCare tracks.</summary>
public sealed class CrewMember : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>Company employee number; unique within the client.</summary>
    public required string EmployeeNumber { get; set; }

    public required string FamilyName { get; set; }

    public required string GivenName { get; set; }

    public required string Position { get; set; }

    /// <summary>Current overall medical status (drives the readiness KPIs).</summary>
    public MedicalReadiness Readiness { get; set; }

    /// <summary>Medically ready and free to be deployed now.</summary>
    public bool AvailableForDeployment { get; set; }

    /// <summary>False once the person leaves; inactive crew are excluded from every figure.</summary>
    public bool IsActive { get; set; } = true;

    public DateOnly JoinedOn { get; set; }
}
