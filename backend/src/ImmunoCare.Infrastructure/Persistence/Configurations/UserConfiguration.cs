using ImmunoCare.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> builder)
    {
        builder.HasAlternateKey(u => new { u.ClientId, u.Id });
        builder.Property(u => u.Email).HasMaxLength(254);
        builder.Property(u => u.NormalizedEmail).HasMaxLength(254);
        // Deliberately global, not per client: the email alone identifies the user (and so the client) at sign-in.
        builder.HasIndex(u => u.NormalizedEmail).IsUnique();
        builder.Property(u => u.DisplayName).HasMaxLength(150);
        builder.Property(u => u.Title).HasMaxLength(User.TitleMaxLength);
        builder.Property(u => u.PasswordHash).HasMaxLength(512);
        builder.Property(u => u.FailedLoginCount).HasDefaultValue(0);
        builder.Property(u => u.ExternalIssuer).HasMaxLength(200);
        builder.Property(u => u.ExternalSubject).HasMaxLength(200);
        builder.HasIndex(u => new { u.ExternalIssuer, u.ExternalSubject })
            .IsUnique()
            .HasFilter("\"ExternalSubject\" IS NOT NULL");
        builder.HasIndex(u => new { u.ClientId, u.IsActive });
        builder.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Users_FailedLoginCount", "\"FailedLoginCount\" >= 0");
            t.HasCheckConstraint(
                "CK_Users_ExternalIdentity",
                "(\"ExternalIssuer\" IS NULL) = (\"ExternalSubject\" IS NULL)");
            t.HasCheckConstraint(
                "CK_Users_CanSignIn",
                "\"PasswordHash\" IS NOT NULL OR \"ExternalSubject\" IS NOT NULL");
        });
    }
}
