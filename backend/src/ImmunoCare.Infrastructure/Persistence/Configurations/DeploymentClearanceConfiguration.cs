using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

// Deployment clearances (crew-medical-records.md, E6 and E8).

internal static class DeploymentClearanceReferences
{
    public static void ReferencesClearance<T>(this EntityTypeBuilder<T> builder, System.Linq.Expressions.Expression<Func<T, object?>> clientAndClearanceId)
        where T : class =>
        builder.HasOne<DeploymentClearance>().WithMany()
            .HasForeignKey(clientAndClearanceId)
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
}

internal sealed class DeploymentClearanceConfiguration : IEntityTypeConfiguration<DeploymentClearance>
{
    public void Configure(EntityTypeBuilder<DeploymentClearance> builder)
    {
        builder.HasAlternateKey(c => new { c.ClientId, c.Id });
        builder.HasOne<CrewMember>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.CrewMemberId })
            .HasPrincipalKey(c => new { c.ClientId, c.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<CrewDeployment>().WithMany()
            .HasForeignKey(c => new { c.ClientId, c.DeploymentId })
            .HasPrincipalKey(d => new { d.ClientId, d.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.ReferencesClearance(c => new { c.ClientId, c.ReplacesId });
        builder.ReferencesUser(c => new { c.ClientId, c.ApproverId });
        builder.ReferencesUser(c => new { c.ClientId, c.IssuedBy });
        builder.ReferencesUser(c => new { c.ClientId, c.ClosedBy });

        // One at a time per crew member, also when two people start one at once.
        builder.HasIndex(c => new { c.ClientId, c.CrewMemberId }, "IX_DeploymentClearances_Open").IsUnique()
            .HasFilter("\"Status\" IN ('Draft', 'PendingApproval', 'Approved')");
        builder.HasIndex(c => new { c.ClientId, c.CrewMemberId, c.IssuedAt });
        builder.HasIndex(c => new { c.ClientId, c.Number }).IsUnique();

        builder.Property(c => c.Vessel).HasMaxLength(DeploymentClearance.VesselMaxLength);
        builder.Property(c => c.Position).HasMaxLength(DeploymentClearance.PositionMaxLength);
        builder.Property(c => c.Restrictions).HasMaxLength(DeploymentClearance.RestrictionsMaxLength);
        builder.Property(c => c.ApproverName).HasMaxLength(150);
        builder.Property(c => c.ApproverTitle).HasMaxLength(Domain.Users.User.TitleMaxLength);
        builder.Property(c => c.Number).HasMaxLength(ClearanceNumber.MaxLength);
        builder.Property(c => c.VerificationCode).HasMaxLength(VerificationCode.Length).IsFixedLength();
        builder.Property(c => c.RevokeReasonCode).HasMaxLength(DeploymentClearance.ReasonCodeMaxLength);
        builder.Property(c => c.RevokeNote).HasMaxLength(DeploymentClearance.RevokeNoteMaxLength);
        builder.Property(c => c.Version).IsRowVersion();

        builder.ToTable(t =>
        {
            // Nothing is issued without an approval by a named officer who isn't the author.
            t.HasCheckConstraint(
                "CK_DeploymentClearances_Issued",
                "\"Status\" NOT IN ('Issued', 'Revoked') OR (\"ApprovedAt\" IS NOT NULL AND \"ApproverName\" IS NOT NULL AND \"ApproverTitle\" IS NOT NULL "
                + "AND \"Number\" IS NOT NULL AND \"VerificationCode\" IS NOT NULL AND \"IssuedAt\" IS NOT NULL AND \"ValidFrom\" IS NOT NULL AND \"ValidUntil\" IS NOT NULL)");
            t.HasCheckConstraint("CK_DeploymentClearances_Approver", "\"ApprovedAt\" IS NULL OR \"ApproverId\" <> \"CreatedBy\"");
            t.HasCheckConstraint("CK_DeploymentClearances_Validity", "\"Status\" = 'Draft' OR \"ValidFrom\" <= \"ValidUntil\"");
            t.HasCheckConstraint("CK_DeploymentClearances_Revoked", "(\"Status\" = 'Revoked') = (\"RevokeReasonCode\" IS NOT NULL)");
        });
    }
}
