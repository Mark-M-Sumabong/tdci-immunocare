using System.Data.Common;
using Dapper;
using ImmunoCare.Application.Auditing;

namespace ImmunoCare.Infrastructure.Auditing;

/// <summary>
/// Keeps a request's versions (A3) in step with its history: v1.0 at submission, +0.1 for each detail edit, schedule
/// confirmation and reschedule, in time order. Live saves and the backfill both call it, under a per-request lock, and it
/// only adds the history rows that have no version yet (by source key), so it can run any number of times.
/// </summary>
internal static class RequestVersionSync
{
    /// <summary>The first key of the per-request advisory lock ("RVER"); the second is the request id.</summary>
    public const int LockNamespace = 0x52564552;

    // Every history row that makes a version, oldest first; the source keys are the journal's.
    private const string ChangesSql = """
        SELECT 'status:' || s."Id" AS "SourceKey", s."ChangedAt" AS "At", s."Id" AS "RowId", 0 AS "Kind", s."ChangedBy" AS "Actor",
               CASE WHEN s."ToStatus" = 'PendingApproval' THEN 'submitted' ELSE 'schedule-confirmed' END AS "ChangeKey",
               CASE WHEN s."ToStatus" = 'PendingApproval' THEN '' ELSE 'appointment' END AS "Fields"
        FROM "MedicalRequestStatusHistory" s
        WHERE s."MedicalRequestId" = @RequestId
          AND (s."ToStatus" = 'PendingApproval' OR (s."FromStatus" = 'Approved' AND s."ToStatus" = 'Scheduled'))
        UNION ALL
        SELECT 'edit:' || e."Id", e."EditedAt", e."Id", 1, e."EditedBy",
               CASE WHEN e."ChangedFields" ~ '(^|,)(coverageType|companySharePercent)(,|$)' THEN 'coverage-changed' ELSE 'edited' END, e."ChangedFields"
        FROM "MedicalRequestDetailEdits" e WHERE e."MedicalRequestId" = @RequestId
        UNION ALL
        SELECT 'schedule:' || c."Id", c."ChangedAt", c."Id", 2, c."ChangedBy", 'rescheduled',
               CONCAT_WS(',',
                   CASE WHEN c."FromClinicId" <> c."ToClinicId" THEN 'clinic' END,
                   CASE WHEN c."FromDate" <> c."ToDate" OR c."FromStartTime" <> c."ToStartTime" THEN 'appointment' END)
        FROM "MedicalRequestScheduleChanges" c WHERE c."MedicalRequestId" = @RequestId
        ORDER BY "At", "Kind", "RowId"
        """;

    private const string ExistingSql = """
        SELECT "SourceKey", "Major", "Minor" FROM "MedicalRequestVersions" WHERE "ClientId" = @ClientId AND "MedicalRequestId" = @RequestId
        """;

    private const string InsertSql = """
        INSERT INTO "MedicalRequestVersions"
            ("ClientId", "MedicalRequestId", "Major", "Minor", "ChangeKey", "Fields", "ActorUserId", "OccurredAt", "SourceKey", "Backfilled")
        VALUES (@ClientId, @RequestId, @Major, @Minor, @ChangeKey, @Fields, @Actor, @At, @SourceKey, @Backfilled)
        """;

    /// <summary>
    /// Adds the missing versions of one request. <paramref name="liveKeys"/> are the history rows of the current save:
    /// their versions are live; any older missing ones are marked backfilled. Must run inside a transaction.
    /// </summary>
    public static async Task<int> SyncAsync(
        DbConnection connection, DbTransaction transaction, int clientId, int requestId, IReadOnlySet<string> liveKeys, CancellationToken cancellationToken)
    {
        await connection.ExecuteAsync(new CommandDefinition(
            "SELECT pg_advisory_xact_lock(@Namespace, @RequestId)", new { Namespace = LockNamespace, RequestId = requestId }, transaction, cancellationToken: cancellationToken));

        var existing = (await connection.QueryAsync<ExistingVersion>(new CommandDefinition(
            ExistingSql, new { ClientId = clientId, RequestId = requestId }, transaction, cancellationToken: cancellationToken))).ToList();
        var known = existing.Select(v => v.SourceKey).ToHashSet(StringComparer.Ordinal);
        (int Major, int Minor)? last = existing.Count == 0
            ? null
            : existing.Select(v => (v.Major, v.Minor)).Max();

        var added = 0;
        foreach (var change in await connection.QueryAsync<VersionSource>(new CommandDefinition(
                     ChangesSql, new { RequestId = requestId }, transaction, cancellationToken: cancellationToken)))
        {
            if (!known.Add(change.SourceKey))
            {
                continue;
            }

            // A request is v1.0 only at its submission; a change found before any submission (old data) still counts on.
            var (major, minor) = RequestVersions.Next(last);
            await connection.ExecuteAsync(new CommandDefinition(
                InsertSql,
                new
                {
                    ClientId = clientId,
                    RequestId = requestId,
                    Major = major,
                    Minor = minor,
                    change.ChangeKey,
                    change.Fields,
                    change.Actor,
                    At = DateTime.SpecifyKind(change.At, DateTimeKind.Utc),
                    change.SourceKey,
                    Backfilled = !liveKeys.Contains(change.SourceKey),
                },
                transaction,
                cancellationToken: cancellationToken));
            last = (major, minor);
            added++;
        }

        return added;
    }

    private sealed class ExistingVersion
    {
        public string SourceKey { get; init; } = string.Empty;

        public int Major { get; init; }

        public int Minor { get; init; }
    }

    private sealed class VersionSource
    {
        public string SourceKey { get; init; } = string.Empty;

        public DateTime At { get; init; }

        public string ChangeKey { get; init; } = string.Empty;

        public string Fields { get; init; } = string.Empty;

        public int? Actor { get; init; }
    }
}
