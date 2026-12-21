using ImmunoCare.Application.Abstractions;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ImmunoCare.Infrastructure.Persistence;

/// <summary>
/// <see cref="IStartupLock"/> as a PostgreSQL session advisory lock on one fixed key, held on its own connection.
/// Releasing unlocks explicitly before the connection goes back to the pool; if that fails, the pool discards the
/// connection, so a pooled connection never keeps the lock.
/// </summary>
internal sealed class PostgresStartupLock(NpgsqlDataSource dataSource, ILogger<PostgresStartupLock> logger) : IStartupLock
{
    /// <summary>The lock's key: "IMMUNOST" in ASCII. Only the start-up tasks use it.</summary>
    internal const long Key = 0x494D_4D55_4E4F_5354;

    public async Task<IAsyncDisposable> AcquireAsync(CancellationToken cancellationToken)
    {
        var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        try
        {
            if (!await ScalarAsync<bool>(connection, "SELECT pg_try_advisory_lock(@key)", cancellationToken))
            {
                logger.LogInformation("Another instance is running the start-up tasks; waiting for it to finish.");
                await ScalarAsync<object>(connection, "SELECT pg_advisory_lock(@key)", cancellationToken);
            }

            return new Held(connection, logger);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    private static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("key", Key);
        // pg_advisory_lock waits as long as another instance runs its tasks; only the stop token ends the wait.
        command.CommandTimeout = 0;
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    private sealed class Held(NpgsqlConnection connection, ILogger logger) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await ScalarAsync<bool>(connection, "SELECT pg_advisory_unlock(@key)", CancellationToken.None);
            }
            catch (Exception exception)
            {
                // Closing the session releases the lock; don't let the pool hand this session out again.
                logger.LogWarning(exception, "Could not release the start-up lock; discarding its connection.");
                NpgsqlConnection.ClearPool(connection);
            }
            finally
            {
                await connection.DisposeAsync();
            }
        }
    }
}
