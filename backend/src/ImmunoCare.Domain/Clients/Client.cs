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

    public const int ReceivingTeamNameMaxLength = 100;

    /// <summary>
    /// The team that receives a crew member once a request is finalized (section 13, F6), e.g. "Planning &amp;
    /// Deployment". Seeded and marked for review; null reads as <c>ReceivingTeams.Default</c>. TODO(receiving-team-by-purpose).
    /// </summary>
    public string? ReceivingTeamName { get; set; }

    public const int DefaultRecordComplianceTargetPercent = 95;

    /// <summary>The hub's Target Compliance (crew-medical-records.md, decision 10). TODO(product-review): marked for review.</summary>
    public int RecordComplianceTargetPercent { get; set; } = DefaultRecordComplianceTargetPercent;

    /// <summary>An inactive client's data is kept, but nobody can work in it.</summary>
    public bool IsActive { get; set; } = true;
}
