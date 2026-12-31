using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Step 3 (Clinic & Schedule): docs/architecture/medical-request-draft.md, section 12.2. Every reference includes
// ClientId, so the database itself refuses a link to another client's row.

internal sealed class ClinicConfiguration : IEntityTypeConfiguration<Clinic>
{
    public void Configure(EntityTypeBuilder<Clinic> builder)
    {
        // (ClientId, Id) lets dependent rows reference clinics of their own client only.
        builder.HasAlternateKey(c => new { c.ClientId, c.Id });
        builder.Property(c => c.Name).HasMaxLength(Clinic.NameMaxLength);
        builder.HasIndex(c => new { c.ClientId, c.Name }).IsUnique();
        builder.Property(c => c.City).HasMaxLength(Clinic.CityMaxLength);
        builder.Property(c => c.Address).HasMaxLength(Clinic.AddressMaxLength);
        builder.Property(c => c.Phone).HasMaxLength(Clinic.PhoneMaxLength);
        builder.Property(c => c.Email).HasMaxLength(Clinic.EmailMaxLength);
        builder.Property(c => c.TimeZoneId).HasMaxLength(Clinic.TimeZoneIdMaxLength);
        builder.Property(c => c.Version).IsRowVersion();

        // The clinics Step 3 offers: active and accredited, per client.
        builder.HasIndex(c => new { c.ClientId, c.IsActive, c.IsAccredited });

        builder.HasMany(c => c.Accreditations).WithOne()
            .HasForeignKey(a => new { a.ClientId, a.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(c => c.ServiceTypes).WithOne()
            .HasForeignKey(s => new { s.ClientId, s.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(c => c.OperatingHours).WithOne()
            .HasForeignKey(h => new { h.ClientId, h.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(c => c.Closures).WithOne()
            .HasForeignKey(c => new { c.ClientId, c.ClinicId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Cascade);

        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Clinics_TimeZoneId", "\"TimeZoneId\" <> ''");
            t.HasCheckConstraint(
                "CK_Clinics_SlotLengthMinutes",
                $"\"SlotLengthMinutes\" BETWEEN {Clinic.MinSlotLengthMinutes} AND {Clinic.MaxSlotLengthMinutes}");
            t.HasCheckConstraint(
                "CK_Clinics_CapacityPerSlot",
                $"\"CapacityPerSlot\" BETWEEN {Clinic.MinCapacityPerSlot} AND {Clinic.MaxCapacityPerSlot}");
        });
    }
}

internal sealed class ClinicAccreditationConfiguration : IEntityTypeConfiguration<ClinicAccreditation>
{
    public void Configure(EntityTypeBuilder<ClinicAccreditation> builder)
    {
        builder.Property(a => a.Code).HasMaxLength(ClinicAccreditation.CodeMaxLength);
        builder.Property(a => a.Name).HasMaxLength(ClinicAccreditation.NameMaxLength);
        builder.Property(a => a.Number).HasMaxLength(ClinicAccreditation.NumberMaxLength);
        builder.HasIndex(a => new { a.ClientId, a.ClinicId, a.Code }).IsUnique();
        // The accreditation filter lists a client's codes.
        builder.HasIndex(a => new { a.ClientId, a.Code });
        builder.ToTable(t => t.HasCheckConstraint("CK_ClinicAccreditations_Code", "\"Code\" ~ '^[A-Z0-9-]+$'"));
    }
}

internal sealed class ClinicServiceTypeConfiguration : IEntityTypeConfiguration<ClinicServiceType>
{
    public void Configure(EntityTypeBuilder<ClinicServiceType> builder)
    {
        builder.HasIndex(s => new { s.ClientId, s.ClinicId, s.ServiceTypeId }).IsUnique();
        builder.HasOne<MedicalServiceType>().WithMany()
            .HasForeignKey(s => new { s.ClientId, s.ServiceTypeId })
            .HasPrincipalKey(s => new { s.ClientId, s.Id })
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class ClinicOperatingHoursConfiguration : IEntityTypeConfiguration<ClinicOperatingHours>
{
    public void Configure(EntityTypeBuilder<ClinicOperatingHours> builder)
    {
        // Several intervals per day are allowed (a lunch break is two). Overlaps are refused by the application
        // (ClinicSlots.AreValid): an exclusion constraint would need the btree_gist extension.
        builder.ToTable("ClinicOperatingHours", t =>
        {
            t.HasCheckConstraint("CK_ClinicOperatingHours_Interval", "\"OpensAt\" < \"ClosesAt\"");
            t.HasCheckConstraint(
                "CK_ClinicOperatingHours_DayOfWeek",
                "\"DayOfWeek\" IN ('Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday')");
        });
        builder.HasIndex(h => new { h.ClientId, h.ClinicId, h.DayOfWeek, h.OpensAt }).IsUnique();
    }
}

internal sealed class ClinicClosureConfiguration : IEntityTypeConfiguration<ClinicClosure>
{
    public void Configure(EntityTypeBuilder<ClinicClosure> builder)
    {
        builder.Property(c => c.Reason).HasMaxLength(ClinicClosure.ReasonMaxLength);
        builder.HasIndex(c => new { c.ClientId, c.ClinicId, c.Date }).IsUnique();
    }
}
