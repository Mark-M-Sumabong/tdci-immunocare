using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Clients;

/// <summary>A company that uses ImmunoCare. All business data belongs to one client.</summary>
public sealed class Client : AuditableEntity
{
    /// <summary>Short unique identifier, e.g. "DEMO"; upper-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    /// <summary>
    /// IANA time zone, e.g. "Asia/Manila". Decides when the client's "today" starts
    /// (appointments today, due dates, year to date), independent of the server's clock.
    /// </summary>
    public required string TimeZoneId { get; set; }

    /// <summary>An inactive client's data is kept, but nobody can work in it.</summary>
    public bool IsActive { get; set; } = true;
}
