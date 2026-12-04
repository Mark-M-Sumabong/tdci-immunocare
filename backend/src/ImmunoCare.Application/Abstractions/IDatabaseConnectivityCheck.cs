namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// Verifies that the configured database can be reached and has every migration this version of the code
/// needs. Implemented in Infrastructure.
/// </summary>
public interface IDatabaseConnectivityCheck
{
    /// <exception cref="DatabaseSchemaOutdatedException">Reachable, but migrations are missing.</exception>
    Task CheckAsync(CancellationToken cancellationToken);
}

/// <summary>The database lacks migrations this version needs: run <c>--migrate</c> before routing traffic here.</summary>
public sealed class DatabaseSchemaOutdatedException(int pendingMigrations)
    : Exception($"The database schema is outdated: {pendingMigrations} migration(s) not applied. Run --migrate first.")
{
    public int PendingMigrations { get; } = pendingMigrations;
}
