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

    public const int DefaultReadinessTargetPercent = 95;

    /// <summary>Workforce Readiness' target (workforce-readiness.md, Q4). TODO(product-review): marked for review.</summary>
    public int ReadinessTargetPercent { get; set; } = DefaultReadinessTargetPercent;

    public const int ReadinessMarginDaysMax = 730;

    /// <summary>
    /// Days after joining a critical certificate must still cover, standing in for the contract's length (Q3); 0 checks the
    /// joining day only. TODO(product-review): the business sets it.
    /// </summary>
    public int ReadinessMarginDays { get; set; }

    public const int DefaultClearanceMaxMonths = 12;
    public const int ClearanceMaxMonthsLimit = 24;

    /// <summary>The longest a deployment clearance may run (crew-medical-records.md, Q21). TODO(product-review): marked for review.</summary>
    public int ClearanceMaxMonths { get; set; } = DefaultClearanceMaxMonths;

    /// <summary>An inactive client's data is kept, but nobody can work in it.</summary>
    public bool IsActive { get; set; } = true;
}
