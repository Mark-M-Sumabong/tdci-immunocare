using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// EF Core context for transactional persistence. Add entity configurations
/// (IEntityTypeConfiguration&lt;T&gt;) to this assembly; they are applied automatically.
/// </summary>
public sealed class ImmunoCareDbContext(DbContextOptions<ImmunoCareDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ImmunoCareDbContext).Assembly);
    }
}
