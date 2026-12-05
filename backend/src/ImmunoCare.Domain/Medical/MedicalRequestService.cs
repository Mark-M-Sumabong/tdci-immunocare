using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Medical;

/// <summary>A medical service selected for a request (Step 2). A request has one row per selected service type.</summary>
public sealed class MedicalRequestService : AuditableEntity, IClientOwned
{
    public const int OtherTextMaxLength = 200;

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int ServiceTypeId { get; set; }

    /// <summary>What the service is, for a service type that needs a description ("Other Medical"); otherwise null.</summary>
    public string? OtherText { get; set; }
}
