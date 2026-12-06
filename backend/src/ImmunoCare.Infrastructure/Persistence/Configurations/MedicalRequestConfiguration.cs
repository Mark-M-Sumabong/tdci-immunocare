using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class MedicalRequestConfiguration : IEntityTypeConfiguration<MedicalRequest>
{
    public void Configure(EntityTypeBuilder<MedicalRequest> builder)
    {
        builder.Property(r => r.RequestNumber).HasMaxLength(RequestNumber.MaxLength);
        builder.HasIndex(r => new { r.ClientId, r.RequestNumber }).IsUnique();
        builder.Property(r => r.RequestTypeOtherText).HasMaxLength(MedicalRequest.RequestTypeOtherTextMaxLength);
        builder.Property(r => r.Remarks).HasMaxLength(MedicalRequest.RemarksMaxLength);

        // Step 2 (Service & Coverage): the selected services, the package and the coverage.
        builder.HasMany(r => r.Services).WithOne()
            .HasForeignKey(s => new { s.ClientId, s.MedicalRequestId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne<MedicalPackage>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.PackageId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(r => r.CoverageOverriddenFromPolicy).HasDefaultValue(false);

        // Step 3 (Clinic & Schedule): the domain has these since Module 1; their columns arrive with the Module 2
        // migration, which replaces these lines with their mapping.
        builder.Ignore(r => r.AppointmentDate);
        builder.Ignore(r => r.AppointmentStartTime);
        builder.Ignore(r => r.AppointmentTimeZoneId);
        builder.Ignore(r => r.ScheduleWarningsAcknowledged);

        // PostgreSQL's xmin system column: changes on every update, so a stale save is detected.
        builder.Property(r => r.Version).IsRowVersion();

        builder.ReferencesCrewMember(r => r.CrewMember, r => new { r.ClientId, r.CrewMemberId });
        // ClinicId is optional: PostgreSQL skips the check while it is null.
        builder.ReferencesClinic(r => r.Clinic, r => new { r.ClientId, r.ClinicId });
        builder.HasOne<MedicalRequestPurpose>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.PurposeId })
            .HasPrincipalKey(p => new { p.ClientId, p.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<RequestingUnit>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.RequestingUnitId })
            .HasPrincipalKey(u => new { u.ClientId, u.Id })
            .OnDelete(DeleteBehavior.Restrict);
        // The deployment must be the same crew member's: the key includes CrewMemberId. Optional (null skips the check).
        builder.HasOne<CrewDeployment>().WithMany()
            .HasForeignKey(r => new { r.ClientId, r.CrewMemberId, r.DeploymentId })
            .HasPrincipalKey(d => new { d.ClientId, d.CrewMemberId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasIndex(r => new { r.ClientId, r.Stage });
        builder.HasIndex(r => new { r.ClientId, r.RequestedAt });
        builder.HasIndex(r => new { r.ClientId, r.CompletedAt });
        // "My drafts" (and later My Requests): a user's requests by status.
        builder.HasIndex(r => new { r.ClientId, r.CreatedBy, r.Stage });

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_MedicalRequests_CompletedAt", "(\"Stage\" = 'Completed') = (\"CompletedAt\" IS NOT NULL)");
            t.HasCheckConstraint("CK_MedicalRequests_CompletedAfterRequested", "\"CompletedAt\" IS NULL OR \"CompletedAt\" >= \"RequestedAt\"");
            t.HasCheckConstraint("CK_MedicalRequests_RequestedAt", "(\"Stage\" = 'Draft') = (\"RequestedAt\" IS NULL)");
            t.HasCheckConstraint("CK_MedicalRequests_RequestTypeOtherText", "(\"RequestType\" = 'Other') = (\"RequestTypeOtherText\" IS NOT NULL)");
            t.HasCheckConstraint("CK_MedicalRequests_RequestNumber", "\"RequestNumber\" ~ '^MR-[0-9]{4}-[0-9]{6,12}$'");
            t.HasCheckConstraint(
                "CK_MedicalRequests_CompanySharePercent",
                "\"CompanySharePercent\" IS NULL OR (\"CoverageType\" = 'PartiallyCovered' AND \"CompanySharePercent\" BETWEEN 1 AND 99)");
            t.HasCheckConstraint(
                "CK_MedicalRequests_CoverageOverriddenFromPolicy",
                "NOT \"CoverageOverriddenFromPolicy\" OR \"CoverageType\" IS NOT NULL");
        });
    }
}

internal sealed class MedicalRequestPurposeConfiguration : IEntityTypeConfiguration<MedicalRequestPurpose>
{
    public void Configure(EntityTypeBuilder<MedicalRequestPurpose> builder)
    {
        builder.HasAlternateKey(p => new { p.ClientId, p.Id });
        builder.Property(p => p.Code).HasMaxLength(MedicalRequestPurpose.CodeMaxLength);
        builder.HasIndex(p => new { p.ClientId, p.Code }).IsUnique();
        builder.Property(p => p.Name).HasMaxLength(MedicalRequestPurpose.NameMaxLength);
        builder.ToTable(t => t.HasCheckConstraint("CK_MedicalRequestPurposes_Code", "\"Code\" ~ '^[A-Z0-9-]+$'"));
    }
}

internal sealed class RequestingUnitConfiguration : IEntityTypeConfiguration<RequestingUnit>
{
    public void Configure(EntityTypeBuilder<RequestingUnit> builder)
    {
        builder.HasAlternateKey(u => new { u.ClientId, u.Id });
        builder.Property(u => u.Code).HasMaxLength(RequestingUnit.CodeMaxLength);
        builder.HasIndex(u => new { u.ClientId, u.Code }).IsUnique();
        builder.Property(u => u.Name).HasMaxLength(RequestingUnit.NameMaxLength);
        builder.ToTable(t => t.HasCheckConstraint("CK_RequestingUnits_Code", "\"Code\" ~ '^[A-Z0-9-]+$'"));
    }
}

internal sealed class RequestNumberCounterConfiguration : IEntityTypeConfiguration<RequestNumberCounter>
{
    public void Configure(EntityTypeBuilder<RequestNumberCounter> builder)
    {
        // The target of RequestNumbers' INSERT … ON CONFLICT ("ClientId", "Year").
        builder.HasIndex(c => new { c.ClientId, c.Year }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_RequestNumberCounters_LastNumber", "\"LastNumber\" >= 1"));
    }
}
