using ImmunoCare.Domain.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ImmunoCare.Infrastructure.Persistence.Configurations;

internal sealed class RoleConfiguration : IEntityTypeConfiguration<Role>
{
    public void Configure(EntityTypeBuilder<Role> builder)
    {
        builder.HasAlternateKey(r => new { r.ClientId, r.Id });
        builder.Property(r => r.Code).HasMaxLength(40);
        builder.Property(r => r.Name).HasMaxLength(100);
        builder.Property(r => r.Description).HasMaxLength(300);
        builder.HasIndex(r => new { r.ClientId, r.Code }).IsUnique();
        builder.HasMany(r => r.Permissions).WithOne()
            .HasForeignKey(p => new { p.ClientId, p.RoleId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.ToTable(t => t.HasCheckConstraint("CK_Roles_Code", "\"Code\" ~ '^[A-Z0-9][A-Z0-9-]*$'"));
    }
}

internal sealed class RolePermissionConfiguration : IEntityTypeConfiguration<RolePermission>
{
    public void Configure(EntityTypeBuilder<RolePermission> builder)
    {
        builder.Property(p => p.Permission).HasMaxLength(60);
        builder.HasIndex(p => new { p.ClientId, p.RoleId, p.Permission }).IsUnique();
        builder.ToTable(t => t.HasCheckConstraint("CK_RolePermissions_Permission", "\"Permission\" ~ '^[a-z][a-z-]*\\.[a-z][a-z-]*$'"));
    }
}

internal sealed class UserRoleConfiguration : IEntityTypeConfiguration<UserRole>
{
    public void Configure(EntityTypeBuilder<UserRole> builder)
    {
        // Both links include ClientId, so a user can only ever hold a role of their own client.
        builder.HasOne<User>().WithMany(u => u.Roles)
            .HasForeignKey(ur => new { ur.ClientId, ur.UserId })
            .HasPrincipalKey(u => new { u.ClientId, u.Id })
            .OnDelete(DeleteBehavior.Cascade);
        builder.HasOne(ur => ur.Role).WithMany()
            .HasForeignKey(ur => new { ur.ClientId, ur.RoleId })
            .HasPrincipalKey(r => new { r.ClientId, r.Id })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(ur => new { ur.ClientId, ur.UserId, ur.RoleId }).IsUnique();
        builder.HasIndex(ur => new { ur.ClientId, ur.RoleId });
    }
}
