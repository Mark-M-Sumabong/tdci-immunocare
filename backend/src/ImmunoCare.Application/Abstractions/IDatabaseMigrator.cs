namespace ImmunoCare.Application.Abstractions;

/// <summary>
/// Brings the database schema up to date (applies pending EF Core migrations) and gives the application's
/// runtime account data access only. Runs with the migration owner's connection (it changes the schema);
/// the running API uses the runtime account.
/// </summary>
public interface IDatabaseMigrator
{
    /// <summary>Migrations in the code that the database does not have yet, oldest first.</summary>
    Task<IReadOnlyList<string>> GetPendingMigrationsAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Applies the pending migrations. Safe to run again (does nothing when up to date) and from two places at
    /// once (EF Core takes a database lock).
    /// </summary>
    Task MigrateAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Gives <paramref name="runtimeRole"/> exactly the rights the running API needs: read and write data,
    /// append to the log tables, read the migration history. No schema changes, no TRUNCATE, no changing or
    /// deleting log entries. Safe to run again; run it after every migration so new tables are covered.
    /// </summary>
    /// <exception cref="RuntimeAccessException">The role is unusable (unknown, a superuser, or the table owner).</exception>
    Task GrantRuntimeAccessAsync(string runtimeRole, CancellationToken cancellationToken);
}

/// <summary>A runtime role that would not be limited by the grants (the reason is safe to print).</summary>
public sealed class RuntimeAccessException(string message) : Exception(message);
