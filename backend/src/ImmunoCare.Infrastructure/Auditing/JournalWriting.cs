using System.Data.Common;
using System.Text.Json.Nodes;
using Dapper;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Domain.Auditing;

namespace ImmunoCare.Infrastructure.Auditing;

// Writing the request journal (medical-request-audit-communication.md, A1 and A4). Everything here runs on a connection
// and transaction it is given, with Dapper, so the same code serves the DbContext's save (live), the access log's own
// connection and the backfill.

/// <summary>A journal row to write, before its chain fields and its derived columns are filled in.</summary>
/// <param name="At">When it happened. Live projections pass the history row's own time.</param>
/// <param name="SourceKey">The history row it came from (<c>status:123</c>); null for reads and Part B's events.</param>
internal sealed record PendingEvent(
    int ClientId,
    RequestEventDraft Draft,
    int? ActorUserId,
    DateTimeOffset At,
    EventChannel Channel,
    bool Backfilled,
    string? SourceKey = null);

/// <summary>Appends rows to their clients' chains (A4): under a per-client transaction lock, after the client's last row.</summary>
internal static class JournalChain
{
    /// <summary>The first key of the per-client advisory lock ("JRNL"); the second is the client id.</summary>
    public const int LockNamespace = 0x4A524E4C;

    private const string HeadSql = """
        SELECT "ChainSeq", "Hash" FROM "MedicalRequestEvents"
        WHERE "ClientId" = @ClientId ORDER BY "ChainSeq" DESC LIMIT 1
        """;

    private const string ExistingKeysSql = """
        SELECT "SourceKey" FROM "MedicalRequestEvents"
        WHERE "ClientId" = @ClientId AND "SourceKey" = ANY(@Keys)
        """;

    private const string InsertSql = """
        INSERT INTO "MedicalRequestEvents"
            ("ClientId", "MedicalRequestId", "ChainSeq", "OccurredAt", "ActionCode", "Category", "Sensitivity", "Parameters",
             "SearchText", "ActorUserId", "ActorRoles", "Channel", "OnBehalfOfKind", "OnBehalfOfId", "Source", "Backfilled",
             "SourceKey", "PrevHash", "Hash")
        VALUES
            (@ClientId, @MedicalRequestId, @ChainSeq, @OccurredAt, @ActionCode, @Category, @Sensitivity, CAST(@Parameters AS jsonb),
             @SearchText, @ActorUserId, @ActorRoles, @Channel, @OnBehalfOfKind, @OnBehalfOfId, @Source, @Backfilled,
             @SourceKey, @PrevHash, @Hash)
        """;

    /// <summary>
    /// Links and inserts the rows, in the order given within each client. Rows whose source key is already in the journal
    /// are skipped, under the lock, so a live write and the backfill never record the same change twice. Must run inside
    /// <paramref name="transaction"/>: the lock is held until it ends. Returns the rows written.
    /// </summary>
    public static async Task<IReadOnlyList<MedicalRequestEvent>> AppendAsync(
        DbConnection connection, DbTransaction transaction, IReadOnlyList<MedicalRequestEvent> rows, CancellationToken cancellationToken)
    {
        var written = new List<MedicalRequestEvent>();
        foreach (var client in rows.GroupBy(r => r.ClientId))
        {
            await connection.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_xact_lock(@Namespace, @ClientId)",
                new { Namespace = LockNamespace, ClientId = client.Key },
                transaction,
                cancellationToken: cancellationToken));

            var keys = client.Where(r => r.SourceKey is not null).Select(r => r.SourceKey!).Distinct().ToArray();
            var existing = keys.Length == 0
                ? []
                : (await connection.QueryAsync<string>(new CommandDefinition(
                    ExistingKeysSql, new { ClientId = client.Key, Keys = keys }, transaction, cancellationToken: cancellationToken))).ToHashSet();

            var head = await connection.QueryFirstOrDefaultAsync<ChainHead>(new CommandDefinition(
                HeadSql, new { ClientId = client.Key }, transaction, cancellationToken: cancellationToken));
            var (lastSeq, lastHash) = head is null ? (0L, (byte[]?)null) : (head.ChainSeq, head.Hash);

            foreach (var row in client)
            {
                if (row.SourceKey is { } key && !existing.Add(key))
                {
                    continue;
                }

                EventChain.Link(row, lastSeq, lastHash);
                await connection.ExecuteAsync(new CommandDefinition(
                    InsertSql,
                    new
                    {
                        row.ClientId,
                        row.MedicalRequestId,
                        row.ChainSeq,
                        row.OccurredAt,
                        row.ActionCode,
                        Category = row.Category.ToString(),
                        Sensitivity = row.Sensitivity.ToString(),
                        row.Parameters,
                        row.SearchText,
                        row.ActorUserId,
                        row.ActorRoles,
                        Channel = row.Channel.ToString(),
                        OnBehalfOfKind = row.OnBehalfOfKind?.ToString(),
                        row.OnBehalfOfId,
                        Source = row.Source?.ToString(),
                        row.Backfilled,
                        row.SourceKey,
                        row.PrevHash,
                        row.Hash,
                    },
                    transaction,
                    cancellationToken: cancellationToken));
                (lastSeq, lastHash) = (row.ChainSeq, row.Hash);
                written.Add(row);
            }
        }

        return written;
    }
}

/// <summary>The last row of a client's chain.</summary>
internal sealed class ChainHead
{
    public long ChainSeq { get; init; }

    public byte[] Hash { get; init; } = [];
}

/// <summary>Turns pending events into journal rows: the catalog's category and sensitivity, the actor's roles, the search text.</summary>
internal static class JournalRows
{
    public static async Task<IReadOnlyList<MedicalRequestEvent>> BuildAsync(
        DbConnection connection, DbTransaction transaction, IReadOnlyList<PendingEvent> pending, CancellationToken cancellationToken)
    {
        if (pending.Count == 0)
        {
            return [];
        }

        var parameters = pending.Select(p => p.Draft.ParametersJson()).ToList();
        var lookups = await EventLookupQueries.LoadAsync(
            connection, transaction, pending.Select((p, i) => (p.ClientId, p.Draft.ActionCode, parameters[i])), cancellationToken);
        var roles = await EventLookupQueries.RolesAsync(
            connection, transaction, pending.Where(p => p.ActorUserId is not null).Select(p => p.ActorUserId!.Value).Distinct().ToArray(), cancellationToken);

        return pending
            .Select((p, i) =>
            {
                var definition = RequestEventCatalog.Get(p.Draft.ActionCode);
                var sensitivity = p.Draft.Sensitivity ?? definition.Sensitivity;
                return new MedicalRequestEvent
                {
                    ClientId = p.ClientId,
                    MedicalRequestId = p.Draft.RequestId,
                    OccurredAt = p.At,
                    ActionCode = definition.Code,
                    Category = definition.Category,
                    Sensitivity = sensitivity,
                    Parameters = parameters[i],
                    SearchText = RequestEventRenderer.SearchText(definition.Code, sensitivity, parameters[i], lookups),
                    ActorUserId = p.ActorUserId,
                    ActorRoles = p.ActorUserId is { } id && roles.TryGetValue(id, out var names)
                        ? Truncate(string.Join(RequestAuditTrailService.RoleSeparator, names), MedicalRequestEvent.ActorRolesMaxLength)
                        : null,
                    Channel = p.Channel,
                    OnBehalfOfKind = p.Draft.OnBehalfOfKind,
                    OnBehalfOfId = p.Draft.OnBehalfOfId,
                    Source = p.Draft.Source,
                    Backfilled = p.Backfilled,
                    SourceKey = p.SourceKey,
                    PrevHash = [],
                    Hash = [],
                };
            })
            .ToList();
    }

    /// <summary>Builds and appends in one go; the rows written.</summary>
    public static async Task<IReadOnlyList<MedicalRequestEvent>> WriteAsync(
        DbConnection connection, DbTransaction transaction, IReadOnlyList<PendingEvent> pending, CancellationToken cancellationToken) =>
        await JournalChain.AppendAsync(connection, transaction, await BuildAsync(connection, transaction, pending, cancellationToken), cancellationToken);

    private static string Truncate(string value, int length) => value.Length <= length ? value : value[..length];
}

/// <summary>The names the renderer and the search text need (clinics, document types, reasons) and users' roles.</summary>
internal static class EventLookupQueries
{
    private static readonly Dictionary<ReasonList, string> ReasonTables = new()
    {
        [ReasonList.Cancel] = "CancelReasons",
        [ReasonList.Reschedule] = "RescheduleReasons",
        [ReasonList.Waive] = "WaiveReasons",
        [ReasonList.DocumentRejection] = "DocumentRejectionReasons",
        [ReasonList.ResultCorrection] = "ResultCorrectionReasons",
    };

    /// <summary>The lookups for rows given as (client, code, parameters JSON).</summary>
    public static async Task<EventLookups> LoadAsync(
        DbConnection connection, DbTransaction? transaction, IEnumerable<(int ClientId, string ActionCode, string Parameters)> rows, CancellationToken cancellationToken)
    {
        var clinicIds = new HashSet<int>();
        var documentTypeIds = new HashSet<int>();
        var reasons = new Dictionary<ReasonList, HashSet<(int ClientId, string Code)>>();
        foreach (var (clientId, actionCode, json) in rows)
        {
            if (JsonNode.Parse(json) is not JsonObject parameters)
            {
                continue;
            }

            foreach (var name in new[] { EventParams.ClinicId, EventParams.FromClinicId, EventParams.ToClinicId })
            {
                if (Int(parameters, name) is { } id)
                {
                    clinicIds.Add(id);
                }
            }

            if (Int(parameters, EventParams.DocumentTypeId) is { } typeId)
            {
                documentTypeIds.Add(typeId);
            }

            if (RequestEventCatalog.Find(actionCode)?.Reasons is { } list && Text(parameters, EventParams.ReasonCode) is { } code)
            {
                Add(reasons, list, clientId, code);
            }

            if (parameters[EventParams.WaiveReasonCodes] is JsonArray waived)
            {
                foreach (var item in waived.OfType<JsonValue>())
                {
                    Add(reasons, ReasonList.Waive, clientId, item.TryGetValue<string>(out var waiveCode) ? waiveCode : item.ToJsonString());
                }
            }
        }

        var clinics = clinicIds.Count == 0
            ? new Dictionary<int, string>()
            : (await connection.QueryAsync<(int Id, string Name)>(new CommandDefinition(
                """SELECT "Id", "Name" FROM "Clinics" WHERE "Id" = ANY(@Ids)""", new { Ids = clinicIds.ToArray() }, transaction, cancellationToken: cancellationToken)))
                .ToDictionary(r => r.Id, r => r.Name);
        var documentTypes = documentTypeIds.Count == 0
            ? new Dictionary<int, string>()
            : (await connection.QueryAsync<(int Id, string Name)>(new CommandDefinition(
                """SELECT "Id", "Name" FROM "DocumentTypes" WHERE "Id" = ANY(@Ids)""", new { Ids = documentTypeIds.ToArray() }, transaction, cancellationToken: cancellationToken)))
                .ToDictionary(r => r.Id, r => r.Name);

        // Reason codes are per client; rows of several clients never share a page, but the names are keyed by code only.
        var labels = new Dictionary<(ReasonList, string), string>();
        foreach (var (list, wanted) in reasons)
        {
            var found = await connection.QueryAsync<(int ClientId, string Code, string Name)>(new CommandDefinition(
                $"""SELECT "ClientId", "Code", "Name" FROM "{ReasonTables[list]}" WHERE "ClientId" = ANY(@Clients) AND "Code" = ANY(@Codes)""",
                new { Clients = wanted.Select(w => w.ClientId).Distinct().ToArray(), Codes = wanted.Select(w => w.Code).Distinct().ToArray() },
                transaction,
                cancellationToken: cancellationToken));
            foreach (var row in found.Where(r => wanted.Contains((r.ClientId, r.Code))))
            {
                labels[(list, row.Code)] = row.Name;
            }
        }

        return new EventLookups(clinics, documentTypes, labels);
    }

    /// <summary>Each user's current role names, sorted.</summary>
    public static async Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> RolesAsync(
        DbConnection connection, DbTransaction? transaction, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return new Dictionary<int, IReadOnlyList<string>>();
        }

        var rows = await connection.QueryAsync<(int UserId, string Name)>(new CommandDefinition(
            """
            SELECT ur."UserId", r."Name" FROM "UserRoles" ur JOIN "Roles" r ON r."Id" = ur."RoleId"
            WHERE ur."UserId" = ANY(@Ids) ORDER BY r."Name"
            """,
            new { Ids = userIds.ToArray() },
            transaction,
            cancellationToken: cancellationToken));
        return rows.GroupBy(r => r.UserId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.Select(r => r.Name).ToList());
    }

    private static void Add(Dictionary<ReasonList, HashSet<(int, string)>> reasons, ReasonList list, int clientId, string code)
    {
        if (!reasons.TryGetValue(list, out var set))
        {
            reasons[list] = set = [];
        }

        set.Add((clientId, code));
    }

    private static int? Int(JsonObject parameters, string name) =>
        parameters[name] is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private static string? Text(JsonObject parameters, string name) =>
        parameters[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
}
