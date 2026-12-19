using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// The SLA & Performance tab's tables (medical-request-sla-tab.md, S5, S12). Every reference includes ClientId, so the
// database refuses a link to another client's row.

/// <summary>One row per ended request; only Completed rows carry an SLA result and SLA days.</summary>
internal sealed class MedicalRequestSlaOutcomeConfiguration : IEntityTypeConfiguration<MedicalRequestSlaOutcome>
{
    public void Configure(EntityTypeBuilder<MedicalRequestSlaOutcome> builder)
    {
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(o => new { o.ClientId, o.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(o => new { o.ClientId, o.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(o => new { o.ClientId, o.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(o => new { o.ClientId, o.MedicalRequestId }).IsUnique();
        builder.HasIndex(o => new { o.ClientId, o.PurposeId, o.EndedMonth });
        builder.HasIndex(o => new { o.ClientId, o.ClinicId, o.EndedMonth });

        builder.Property(o => o.SlaDays).HasPrecision(9, 4);
        builder.Property(o => o.ApprovalDays).HasPrecision(9, 4);
        builder.Property(o => o.ClinicDays).HasPrecision(9, 4);
        builder.Property(o => o.OverallDays).HasPrecision(9, 4);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint(
                "CK_MedicalRequestSlaOutcomes_CompletedOnly",
                "\"Outcome\" = 'Completed' OR (\"SlaResult\" IS NULL AND \"SlaDays\" IS NULL AND \"OverallDays\" IS NULL)");
            t.HasCheckConstraint("CK_MedicalRequestSlaOutcomes_Month", "date_part('day', \"EndedMonth\") = 1");
            t.HasCheckConstraint(
                "CK_MedicalRequestSlaOutcomes_Days",
                "(\"SlaDays\" IS NULL OR \"SlaDays\" >= 0) AND (\"ApprovalDays\" IS NULL OR \"ApprovalDays\" >= 0) "
                + "AND (\"ClinicDays\" IS NULL OR \"ClinicDays\" >= 0) AND (\"OverallDays\" IS NULL OR \"OverallDays\" >= 0)");
            t.HasCheckConstraint("CK_MedicalRequestSlaOutcomes_Target", "\"TargetWorkingDays\" >= 1");
        });
    }
}

/// <summary>One row per completed request and step.</summary>
internal sealed class MedicalRequestStepDurationConfiguration : IEntityTypeConfiguration<MedicalRequestStepDuration>
{
    public void Configure(EntityTypeBuilder<MedicalRequestStepDuration> builder)
    {
        builder.HasOne<MedicalRequest>().WithMany()
            .HasForeignKey(d => new { d.ClientId, d.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(d => new { d.ClientId, d.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Clinic>().WithMany()
            .HasForeignKey(d => new { d.ClientId, d.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(d => new { d.ClientId, d.MedicalRequestId, d.StepKey }).IsUnique();
        builder.HasIndex(d => new { d.ClientId, d.PurposeId, d.StepKey, d.EndedMonth });

        builder.Property(d => d.StepKey).HasMaxLength(MedicalRequestStepDuration.StepKeyMaxLength);
        builder.Property(d => d.Days).HasPrecision(9, 4);
        builder.Property(d => d.TargetDays).HasPrecision(4, 1);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequestStepDurations_Step", "\"StepNumber\" BETWEEN 1 AND 6");
            t.HasCheckConstraint("CK_MedicalRequestStepDurations_Days", "\"Days\" >= 0 AND \"TargetDays\" >= 0");
            t.HasCheckConstraint("CK_MedicalRequestStepDurations_Month", "date_part('day', \"EndedMonth\") = 1");
        });
    }
}

/// <summary>One row per client.</summary>
internal sealed class ClientSlaSettingsConfiguration : IEntityTypeConfiguration<ClientSlaSettings>
{
    public void Configure(EntityTypeBuilder<ClientSlaSettings> builder)
    {
        builder.HasIndex(s => s.ClientId).IsUnique();
        builder.Property(s => s.RiskSlackDays).HasPrecision(4, 1);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_ClientSlaSettings_RiskSlackDays", "\"RiskSlackDays\" >= 0 AND \"RiskSlackDays\" <= 30");
            t.HasCheckConstraint(
                "CK_ClientSlaSettings_Samples",
                "\"MedianMinimumSamples\" BETWEEN 1 AND 1000 AND \"MinimumSampleSize\" BETWEEN 1 AND 1000");
        });
    }
}
