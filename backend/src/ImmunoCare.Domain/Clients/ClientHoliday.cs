using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Clients;

/// <summary>
/// A day the client doesn't work, besides Saturdays and Sundays (medical-request-detail.md, decision 2). SLA working
/// days skip it. Each client keeps its own list.
/// </summary>
public sealed class ClientHoliday : AuditableEntity, IClientOwned
{
    public const int NameMaxLength = 100;

    public int ClientId { get; set; }

    /// <summary>The date on the client's own calendar.</summary>
    public DateOnly Date { get; set; }

    /// <summary>E.g. "Independence Day".</summary>
    public required string Name { get; set; }
}
