using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Readiness;

/// <summary>
/// Month-end figures kept for history: the readiness trend chart and
/// "vs. last month" comparisons read these instead of recalculating the past.
/// </summary>
public sealed class ReadinessSnapshot : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>First day of the month the figures describe; one snapshot per client and month.</summary>
    public DateOnly Month { get; set; }

    public int TotalCrew { get; set; }

    public int MedicallyReady { get; set; }

    /// <summary>Share of crew holding all required valid certificates, in percent.</summary>
    public decimal CompliancePercent { get; set; }

    /// <summary>Readiness target that applied that month, in percent.</summary>
    public decimal TargetPercent { get; set; }
}
