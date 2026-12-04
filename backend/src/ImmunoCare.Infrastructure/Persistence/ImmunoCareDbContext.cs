using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Readiness;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// EF Core context for transactional persistence. Entity configurations
/// (IEntityTypeConfiguration&lt;T&gt;) in this assembly are applied automatically.
/// Table and column names are snake_case (configured in DependencyInjection).
/// </summary>
public sealed class ImmunoCareDbContext(DbContextOptions<ImmunoCareDbContext> options) : DbContext(options)
{
    public DbSet<CrewMember> CrewMembers => Set<CrewMember>();

    public DbSet<Clinic> Clinics => Set<Clinic>();

    public DbSet<MedicalRequest> MedicalRequests => Set<MedicalRequest>();

    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<MedicalCase> MedicalCases => Set<MedicalCase>();

    public DbSet<MedicalCertificate> MedicalCertificates => Set<MedicalCertificate>();

    public DbSet<ReadinessSnapshot> ReadinessSnapshots => Set<ReadinessSnapshot>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Store every enum as its name (e.g. 'ForAction'), so rows are readable in pgAdmin
        // and reordering an enum can never silently change stored meaning.
        configurationBuilder.Properties<Enum>().HaveConversion<string>().HaveMaxLength(40);
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ImmunoCareDbContext).Assembly);
    }
}
