using System.Diagnostics;
using Dapper;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using Npgsql;

namespace ImmunoCare.Infrastructure.Auditing;

/// <summary>
/// Writes access events straight to the database on their own connection, so a log entry never flushes or
/// depends on data changes still pending in the request's DbContext.
/// </summary>
internal sealed class AccessLogWriter(
    NpgsqlDataSource dataSource,
    TimeProvider clock,
    ICurrentUser currentUser,
    ICurrentClient currentClient,
    IRequestOrigin origin,
    ICurrentChannel channel) : IAccessLog
{
    // Without a known client (sign-out from the cookie alone), the user's own client is used.
    private const string InsertSql = """
        INSERT INTO "AccessLogs" ("OccurredAt", "ClientId", "UserId", "Event", "SubjectType", "SubjectIds", "Detail", "IpAddress", "TraceId")
        VALUES (@OccurredAt,
                COALESCE(@ClientId, (SELECT "ClientId" FROM "Users" WHERE "Id" = @UserId)),
                @UserId, @Event, @SubjectType, @SubjectIds, @Detail, @IpAddress, @TraceId)
        """;

    public async Task RecordAsync(AccessEntry entry, CancellationToken cancellationToken)
    {
        var occurredAt = clock.GetUtcNow();
        var clientId = entry.ClientId ?? currentClient.ClientId;
        var userId = entry.UserId ?? currentUser.UserId;
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);

        // A read of one medical request also goes in its journal (E5), atomically with the access entry.
        await using var transaction = entry.Journal is null ? null : await connection.BeginTransactionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(
            InsertSql,
            new
            {
                OccurredAt = occurredAt,
                ClientId = clientId,
                UserId = userId,
                entry.Event,
                entry.SubjectType,
                SubjectIds = entry.SubjectIds?.Distinct().Order().ToArray(),
                Detail = entry.Detail is { Length: > 300 } detail ? detail[..300] : entry.Detail,
                origin.IpAddress,
                TraceId = Activity.Current?.TraceId.ToString(),
            },
            transaction,
            cancellationToken: cancellationToken));

        if (entry.Journal is not null && transaction is not null)
        {
            var journalClient = clientId ?? throw new InvalidOperationException("A request journal entry needs the client.");
            await JournalRows.WriteAsync(
                connection,
                transaction,
                [new PendingEvent(journalClient, entry.Journal, userId, occurredAt, channel.Channel, Backfilled: false)],
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
    }
}
