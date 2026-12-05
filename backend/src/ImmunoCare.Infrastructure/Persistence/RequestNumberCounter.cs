using ImmunoCare.Domain.Common;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// The last medical request number given out per client and year (unique on ClientId and Year). Updated only by
/// <see cref="MedicalRequests.RequestNumbers"/>, with one atomic statement in the transaction that inserts the
/// request; that statement sets the audit timestamps itself. Not in the change history (the request itself is).
/// </summary>
public sealed class RequestNumberCounter : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int Year { get; set; }

    public long LastNumber { get; set; }
}
