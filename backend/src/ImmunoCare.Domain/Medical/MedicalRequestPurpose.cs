using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// Why a medical request is raised (PEME, Fit-to-Work, Vaccination…): a lookup each client keeps. The standard
/// purposes are created for every client; a client's own purposes can be added later.
/// </summary>
public sealed class MedicalRequestPurpose : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 30;
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    /// <summary>Stable identifier, unique within the client, e.g. "PEME"; upper-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    /// <summary>The dashboard category requests with this purpose are counted under.</summary>
    public MedicalRequestType ReportingType { get; set; }

    public int SortOrder { get; set; }

    public const int MinSlaTargetWorkingDays = 1;
    public const int MaxSlaTargetWorkingDays = 60;

    /// <summary>
    /// The SLA target: working days from approval until the request should be completed (medical-request-detail.md,
    /// decision 2). Null uses the default (5).
    /// </summary>
    public int? SlaTargetWorkingDays { get; set; }

    /// <summary>Inactive purposes can no longer be chosen; requests that already use one keep it.</summary>
    public bool IsActive { get; set; } = true;
}
