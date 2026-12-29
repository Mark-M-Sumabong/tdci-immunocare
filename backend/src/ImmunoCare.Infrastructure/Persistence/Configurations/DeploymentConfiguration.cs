using ImmunoCare.Domain.Deployments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class VesselConfiguration : IEntityTypeConfiguration<Vessel>
{
    public void Configure(EntityTypeBuilder<Vessel> builder)
    {
        builder.HasAlternateKey(v => new { v.ClientId, v.Id });
        builder.Property(v => v.Name).HasMaxLength(Vessel.NameMaxLength);
        builder.Property(v => v.ImoNumber).HasMaxLength(7);
        // PostgreSQL allows any number of NULLs in a unique index: vessels without an IMO number are fine.
        builder.HasIndex(v => new { v.ClientId, v.ImoNumber }).IsUnique();
        // D1: the flag state (ISO 3166-1 alpha-2) a flag-state condition reads; unknown until someone records it.
        builder.Property(v => v.FlagState).HasMaxLength(Vessel.FlagStateLength).IsFixedLength();
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Vessels_ImoNumber", "\"ImoNumber\" IS NULL OR \"ImoNumber\" ~ '^[0-9]{7}$'");
            t.HasCheckConstraint("CK_Vessels_FlagState", "\"FlagState\" IS NULL OR \"FlagState\" ~ '^[A-Z]{2}$'");
        });
    }
}

internal sealed class CrewDeploymentConfiguration : IEntityTypeConfiguration<CrewDeployment>
{
    public void Configure(EntityTypeBuilder<CrewDeployment> builder)
    {
        // (ClientId, CrewMemberId, Id): a medical request can reference only a deployment of its own crew member.
        builder.HasAlternateKey(d => new { d.ClientId, d.CrewMemberId, d.Id });
        builder.ReferencesCrewMember(d => d.CrewMember, d => new { d.ClientId, d.CrewMemberId });
        builder.HasOne(d => d.Vessel).WithMany()
            .HasForeignKey(d => new { d.ClientId, d.VesselId })
            .HasPrincipalKey(v => new { v.ClientId, v.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.Property(d => d.Position).HasMaxLength(CrewDeployment.PositionMaxLength);
        builder.HasIndex(d => new { d.ClientId, d.CrewMemberId, d.Status });
        builder.HasIndex(d => new { d.ClientId, d.Status, d.JoiningDate });
    }
}
