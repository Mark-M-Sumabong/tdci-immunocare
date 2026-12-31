using ImmunoCare.Domain.Clients;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class ClientConfiguration : IEntityTypeConfiguration<Client>
{
    public void Configure(EntityTypeBuilder<Client> builder)
    {
        builder.Property(c => c.Code).HasMaxLength(20);
        builder.HasIndex(c => c.Code).IsUnique();
        builder.Property(c => c.Name).HasMaxLength(150);
        builder.Property(c => c.TimeZoneId).HasMaxLength(64);
        builder.Property(c => c.ReceivingTeamName).HasMaxLength(Client.ReceivingTeamNameMaxLength);
        builder.Property(c => c.RecordComplianceTargetPercent)
            .HasDefaultValue(Client.DefaultRecordComplianceTargetPercent)
            .HasSentinel(Client.DefaultRecordComplianceTargetPercent);
        builder.Property(c => c.ReadinessTargetPercent)
            .HasDefaultValue(Client.DefaultReadinessTargetPercent)
            .HasSentinel(Client.DefaultReadinessTargetPercent);
        builder.Property(c => c.ReadinessMarginDays).HasDefaultValue(0);
        builder.Property(c => c.ClearanceMaxMonths)
            .HasDefaultValue(Client.DefaultClearanceMaxMonths)
            .HasSentinel(Client.DefaultClearanceMaxMonths);
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Clients_ReadinessTargetPercent", "\"ReadinessTargetPercent\" BETWEEN 1 AND 100");
            t.HasCheckConstraint("CK_Clients_ReadinessMarginDays", $"\"ReadinessMarginDays\" BETWEEN 0 AND {Client.ReadinessMarginDaysMax}");
            t.HasCheckConstraint("CK_Clients_ClearanceMaxMonths", $"\"ClearanceMaxMonths\" BETWEEN 1 AND {Client.ClearanceMaxMonthsLimit}");
            t.HasCheckConstraint("CK_Clients_RecordComplianceTargetPercent", "\"RecordComplianceTargetPercent\" BETWEEN 1 AND 100");
            t.HasCheckConstraint("CK_Clients_Code", "\"Code\" ~ '^[A-Z0-9-]{2,20}$'");
            // IANA ids look like "Asia/Manila" or "UTC"; the application checks the id really exists.
            t.HasCheckConstraint("CK_Clients_TimeZoneId", "\"TimeZoneId\" ~ '^[A-Za-z0-9_+-]+(/[A-Za-z0-9_+-]+)*$'");
        });
    }
}

/// <summary>The client's holidays (medical-request-detail.md, decision 2): one row per date.</summary>
internal sealed class ClientHolidayConfiguration : IEntityTypeConfiguration<ClientHoliday>
{
    public void Configure(EntityTypeBuilder<ClientHoliday> builder)
    {
        builder.Property(h => h.Name).HasMaxLength(ClientHoliday.NameMaxLength);
        builder.HasIndex(h => new { h.ClientId, h.Date }).IsUnique();
    }
}
