using Dapper;
using ImmunoCare.Application.Auditing;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ImmunoCare.Infrastructure.Auditing;

/// <summary>
/// The journal backfill (Module 2): per client, batches of missing history rows through the same projection as live
/// saves, each batch in its own transaction under the client's chain lock, oldest first within the batch. Then the
/// versions of requests with history that has no version yet.
/// </summary>
/// <remarks>
/// The order is fixed for given data: batches take each kind's missing rows by id, and a batch is written by time, then
/// source key. A history row the chain already holds (written live while the backfill ran) is skipped under the lock.
/// </remarks>
internal sealed class RequestJournalBackfill(NpgsqlDataSource dataSource, ILogger<RequestJournalBackfill> logger) : IRequestJournalBackfill
{
    private const int BatchSize = 500;
    private const int VersionBatchSize = 200;

    // Requests with a version-making history row (RequestVersionSync's sources) that has no version yet.
    private const string RequestsMissingVersionsSql = """
        SELECT DISTINCT x."MedicalRequestId" FROM (
            SELECT s."MedicalRequestId", 'status:' || s."Id" AS "SourceKey" FROM "MedicalRequestStatusHistory" s
            WHERE s."ClientId" = @ClientId
              AND (s."ToStatus" = 'PendingApproval' OR (s."FromStatus" = 'Approved' AND s."ToStatus" = 'Scheduled'))
            UNION ALL
            SELECT e."MedicalRequestId", 'edit:' || e."Id" FROM "MedicalRequestDetailEdits" e WHERE e."ClientId" = @ClientId
            UNION ALL
            SELECT c."MedicalRequestId", 'schedule:' || c."Id" FROM "MedicalRequestScheduleChanges" c WHERE c."ClientId" = @ClientId
        ) x
        WHERE NOT EXISTS (
            SELECT 1 FROM "MedicalRequestVersions" v
            WHERE v."ClientId" = @ClientId AND v."MedicalRequestId" = x."MedicalRequestId" AND v."SourceKey" = x."SourceKey")
        ORDER BY 1
        """;

    public async Task<JournalBackfillResult> RunAsync(CancellationToken cancellationToken)
    {
        var events = 0;
        var versions = 0;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        var clientIds = (await connection.QueryAsync<int>(new CommandDefinition(
            """SELECT "Id" FROM "Clients" ORDER BY "Id" """, cancellationToken: cancellationToken))).ToList();

        foreach (var clientId in clientIds)
        {
            while (true)
            {
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                var pending = await JournalProjection.LoadAsync(
                    connection, transaction, ProjectionScope.Missing(clientId, BatchSize), liveChannel: null, cancellationToken);
                var written = pending.Count == 0 ? [] : await JournalRows.WriteAsync(connection, transaction, pending, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                events += written.Count;

                // Every selected row makes an event and is then no longer missing, so this ends; the check guards a mistake.
                if (written.Count == 0)
                {
                    break;
                }
            }

            var requests = (await connection.QueryAsync<int>(new CommandDefinition(
                RequestsMissingVersionsSql, new { ClientId = clientId }, cancellationToken: cancellationToken))).ToList();
            foreach (var batch in requests.Chunk(VersionBatchSize))
            {
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                foreach (var requestId in batch)
                {
                    versions += await RequestVersionSync.SyncAsync(
                        connection, transaction, clientId, requestId, new HashSet<string>(StringComparer.Ordinal), cancellationToken);
                }

                await transaction.CommitAsync(cancellationToken);
            }
        }

        if (events > 0 || versions > 0)
        {
            logger.LogInformation("Request journal backfill added {Events} events and {Versions} versions.", events, versions);
        }

        return new JournalBackfillResult(events, versions);
    }
}
