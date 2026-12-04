namespace ImmunoCare.Application.Abstractions;

/// <summary>Brings the database schema up to date (applies pending EF Core migrations).</summary>
public interface IDatabaseMigrator
{
    Task MigrateAsync(CancellationToken cancellationToken);
}
