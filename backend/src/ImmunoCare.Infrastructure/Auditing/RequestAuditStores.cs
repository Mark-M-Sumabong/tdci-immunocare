using System.Data.Common;
using Dapper;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace ImmunoCare.Infrastructure.Auditing;

/// <summary>
/// Reads one request's journal and versions (A1, A3, A6). The journal tables have no client query filter (they are log
/// tables, like AccessLogs), so every query names the current client itself.
/// </summary>
internal sealed class RequestAuditStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRequestAuditStore
{
    private const char LikeEscape = '\\';

    public async Task<(IReadOnlyList<MedicalRequestEvent> Rows, int Total)> ListAsync(int requestId, AuditListQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (currentClient.ClientId is not { } clientId)
        {
            return ([], 0);
        }

        var rows = db.MedicalRequestEvents.AsNoTracking().Where(e => e.ClientId == clientId && e.MedicalRequestId == requestId);
        if (!query.IncludeFinancial)
        {
            rows = rows.Where(e => e.Sensitivity != EventSensitivity.Financial);
        }

        if (!query.IncludeAccess)
        {
            rows = rows.Where(e => e.Category != RequestEventCategory.Access);
        }

        if (query.Category is { } category)
        {
            rows = rows.Where(e => e.Category == category);
        }

        if (query.FromUtc is { } from)
        {
            rows = rows.Where(e => e.OccurredAt >= from);
        }

        if (query.ToUtc is { } to)
        {
            rows = rows.Where(e => e.OccurredAt < to);
        }

        if (!string.IsNullOrEmpty(query.Search))
        {
            // Search text holds Standard values only (A6), so a search never matches on clinical or cost details.
            var pattern = "%" + EscapeLike(query.Search) + "%";
            rows = rows.Where(e => EF.Functions.ILike(e.SearchText, pattern, LikeEscape.ToString()));
        }

        var total = await rows.CountAsync(cancellationToken);
        var page = await rows
            .OrderByDescending(e => e.OccurredAt)
            .ThenByDescending(e => e.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);
        return (page, total);
    }

    public async Task<IReadOnlyList<MedicalRequestVersion>> VersionsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return [];
        }

        return await db.MedicalRequestVersions.AsNoTracking()
            .Where(v => v.ClientId == clientId && v.MedicalRequestId == requestId)
            .OrderByDescending(v => v.Major)
            .ThenByDescending(v => v.Minor)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyDictionary<string, string?>> VersionRolesAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return new Dictionary<string, string?>();
        }

        return await (
                from v in db.MedicalRequestVersions.AsNoTracking()
                where v.ClientId == clientId && v.MedicalRequestId == requestId
                join e in db.MedicalRequestEvents.AsNoTracking() on new { v.ClientId, SourceKey = (string?)v.SourceKey } equals new { e.ClientId, e.SourceKey }
                select new { v.SourceKey, e.ActorRoles })
            .ToDictionaryAsync(r => r.SourceKey, r => (string?)r.ActorRoles, cancellationToken);
    }

    public async Task<IReadOnlyList<AccessLogRow>> ActorRowsAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return [];
        }

        var rows = await db.MedicalRequestEvents.AsNoTracking()
            .Where(e => e.ClientId == clientId && e.MedicalRequestId == requestId && e.ActorUserId != null)
            .Select(e => new { UserId = e.ActorUserId!.Value, e.OccurredAt, e.ActionCode, e.Category, e.Sensitivity, e.ActorRoles })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new AccessLogRow(r.UserId, r.OccurredAt, r.ActionCode, r.Category, r.Sensitivity, r.ActorRoles)).ToList();
    }

    public async Task<DateTimeOffset?> JournalStartedAsync(CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return null;
        }

        return await db.MedicalRequestEvents.AsNoTracking()
            .Where(e => e.ClientId == clientId && !e.Backfilled)
            .MinAsync(e => (DateTimeOffset?)e.OccurredAt, cancellationToken);
    }

    public async Task<EventLookups> LookupsAsync(IReadOnlyCollection<MedicalRequestEvent> rows, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (rows.Count == 0)
        {
            return EventLookups.Empty;
        }

        var (connection, transaction) = await OpenAsync(cancellationToken);
        return await EventLookupQueries.LoadAsync(
            connection, transaction, rows.Select(r => (r.ClientId, r.ActionCode, r.Parameters)), cancellationToken);
    }

    public async Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        if (userIds.Count == 0)
        {
            return new Dictionary<int, string>();
        }

        // Users are client-filtered, so only names of the same client are ever returned.
        return await db.Users.AsNoTracking()
            .Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRolesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(userIds);
        var (connection, transaction) = await OpenAsync(cancellationToken);
        return await EventLookupQueries.RolesAsync(connection, transaction, userIds, cancellationToken);
    }

    public async Task<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>> ContactNamesAsync(
        IReadOnlyCollection<(ExternalContactKind Kind, int Id)> contacts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(contacts);
        var clinicIds = contacts.Where(c => c.Kind == ExternalContactKind.ClinicContact).Select(c => c.Id).Distinct().ToList();
        var crewIds = contacts.Where(c => c.Kind == ExternalContactKind.CrewMember).Select(c => c.Id).Distinct().ToList();
        var names = new Dictionary<(ExternalContactKind Kind, int Id), string>();

        // Both are client-filtered: another client's contact is never named.
        if (clinicIds.Count > 0)
        {
            foreach (var c in await db.ClinicContacts.AsNoTracking().Where(c => clinicIds.Contains(c.Id)).Select(c => new { c.Id, c.Name }).ToListAsync(cancellationToken))
            {
                names[(ExternalContactKind.ClinicContact, c.Id)] = c.Name;
            }
        }

        if (crewIds.Count > 0)
        {
            foreach (var c in await db.CrewMembers.AsNoTracking().Where(c => crewIds.Contains(c.Id)).Select(c => new { c.Id, c.GivenName, c.FamilyName }).ToListAsync(cancellationToken))
            {
                names[(ExternalContactKind.CrewMember, c.Id)] = $"{c.GivenName} {c.FamilyName}";
            }
        }

        return names;
    }

    public async Task<bool> ViewLoggedSinceAsync(int requestId, int userId, string actionCode, DateTimeOffset since, CancellationToken cancellationToken) =>
        currentClient.ClientId is { } clientId
        && await db.MedicalRequestEvents.AsNoTracking().AnyAsync(
            e => e.ClientId == clientId && e.MedicalRequestId == requestId && e.ActorUserId == userId && e.ActionCode == actionCode && e.OccurredAt >= since,
            cancellationToken);

    private static string EscapeLike(string value) =>
        value.Replace(@"\", @"\\", StringComparison.Ordinal)
            .Replace("%", @"\%", StringComparison.Ordinal)
            .Replace("_", @"\_", StringComparison.Ordinal);

    private async Task<(DbConnection Connection, DbTransaction? Transaction)> OpenAsync(CancellationToken cancellationToken)
    {
        // The context's own connection, so the reads share its transaction when there is one; EF closes it with the scope.
        await db.Database.OpenConnectionAsync(cancellationToken);
        return (db.Database.GetDbConnection(), db.Database.CurrentTransaction?.GetDbTransaction());
    }
}

/// <summary>The current client's integrity checks and chain head (A4).</summary>
internal sealed class AuditIntegrityStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IAuditIntegrityStore
{
    public async Task<AuditIntegrityCheck?> LatestAsync(CancellationToken cancellationToken) =>
        currentClient.ClientId is not { } clientId
            ? null
            : await db.AuditIntegrityChecks.AsNoTracking()
                .Where(c => c.ClientId == clientId)
                .OrderByDescending(c => c.Id)
                .FirstOrDefaultAsync(cancellationToken);

    public async Task<long> HeadSeqAsync(CancellationToken cancellationToken) =>
        currentClient.ClientId is not { } clientId
            ? 0
            : await db.MedicalRequestEvents.AsNoTracking()
                .Where(e => e.ClientId == clientId)
                .MaxAsync(e => (long?)e.ChainSeq, cancellationToken) ?? 0;
}

/// <summary>
/// Walks the current client's chain from the first row, a batch at a time, anchored on the head of the last check that
/// passed (A4), and stores the result. One check per client at a time: a second gets null (409 check-running). The head
/// hash also goes to the application log, so a copy of it lives outside the database.
/// </summary>
internal sealed class AuditIntegrityVerifier(
    ImmunoCareDbContext db,
    NpgsqlDataSource dataSource,
    ICurrentClient currentClient,
    TimeProvider clock,
    ILogger<AuditIntegrityVerifier> logger) : IAuditIntegrityVerifier
{
    /// <summary>The first key of the per-client "check running" lock ("VRFY"); the second is the client id.</summary>
    public const int LockNamespace = 0x56524659;

    private const int BatchSize = 1000;

    public async Task<AuditIntegrityCheck?> VerifyAsync(int? runBy, CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("An integrity check needs the current client.");

        // A session lock on a connection of its own, held for the walk and released however it ends.
        await using var lockConnection = await dataSource.OpenConnectionAsync(cancellationToken);
        var locked = await lockConnection.ExecuteScalarAsync<bool>(new CommandDefinition(
            "SELECT pg_try_advisory_lock(@Namespace, @ClientId)", new { Namespace = LockNamespace, ClientId = clientId }, cancellationToken: cancellationToken));
        if (!locked)
        {
            return null;
        }

        try
        {
            return await RunAsync(clientId, runBy, cancellationToken);
        }
        finally
        {
            await lockConnection.ExecuteAsync(new CommandDefinition(
                "SELECT pg_advisory_unlock(@Namespace, @ClientId)", new { Namespace = LockNamespace, ClientId = clientId }, cancellationToken: CancellationToken.None));
        }
    }

    private async Task<AuditIntegrityCheck> RunAsync(int clientId, int? runBy, CancellationToken cancellationToken)
    {
        var startedAt = clock.GetUtcNow();
        var anchor = await db.AuditIntegrityChecks.AsNoTracking()
            .Where(c => c.ClientId == clientId && c.Outcome == IntegrityOutcome.Verified)
            .OrderByDescending(c => c.Id)
            .Select(c => new { c.HeadSeq, c.HeadHash })
            .FirstOrDefaultAsync(cancellationToken);
        var verifier = new ChainVerifier(anchor?.HeadSeq ?? 0, anchor?.HeadHash);

        var after = 0L;
        while (true)
        {
            var batch = await db.MedicalRequestEvents.AsNoTracking()
                .Where(e => e.ClientId == clientId && e.ChainSeq > after)
                .OrderBy(e => e.ChainSeq)
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (batch.Count == 0 || !batch.All(verifier.Feed))
            {
                break;
            }

            after = batch[^1].ChainSeq;
        }

        var failure = verifier.Finish();
        var check = new AuditIntegrityCheck
        {
            ClientId = clientId,
            StartedAt = startedAt,
            FinishedAt = clock.GetUtcNow(),
            Outcome = failure is null ? IntegrityOutcome.Verified : IntegrityOutcome.Failed,
            RecordsChecked = verifier.RecordsChecked,
            HeadSeq = verifier.HeadSeq,
            HeadHash = verifier.HeadHash,
            FailedSeq = failure?.Seq,
            FailureKind = failure?.Kind,
            RunBy = runBy,
        };
        db.AuditIntegrityChecks.Add(check);
        await db.SaveChangesAsync(cancellationToken);

        var headHash = check.HeadHash is null ? "none" : Convert.ToHexStringLower(check.HeadHash);
        if (failure is null)
        {
            logger.LogInformation(
                "Audit integrity check {CheckId} for client {ClientId} verified {Records} records; head {HeadSeq} {HeadHash}.",
                check.Id, clientId, check.RecordsChecked, check.HeadSeq, headHash);
        }
        else
        {
            logger.LogWarning(
                "Audit integrity check {CheckId} for client {ClientId} failed at record {FailedSeq} ({FailureKind}); last good head {HeadSeq} {HeadHash}.",
                check.Id, clientId, failure.Seq, failure.Kind, check.HeadSeq, headHash);
        }

        return check;
    }
}
