using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Auditing;

/// <summary>
/// The current client's audit trail and access log, newest first, in pages. The log tables are not
/// client-filtered by EF (some rows have no client), so every query selects the current client explicitly;
/// without a client nothing is returned (fail closed).
/// </summary>
internal sealed class AuditQueries(ImmunoCareDbContext db, ICurrentClient currentClient) : IAuditQueries
{
    public async Task<AuditPage<ChangeEntry>> ListChangesAsync(ChangeFilter filter, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return new AuditPage<ChangeEntry>([], null);
        }

        var query = db.AuditLogs.AsNoTracking().Where(a => a.ClientId == clientId);
        if (filter.EntityType is { Length: > 0 } entityType) query = query.Where(a => a.EntityType == entityType);
        if (filter.EntityId is { } entityId) query = query.Where(a => a.EntityId == entityId);
        if (filter.UserId is { } userId) query = query.Where(a => a.UserId == userId);
        if (filter.From is { } from) query = query.Where(a => a.OccurredAt >= from.ToUniversalTime());
        if (filter.To is { } to) query = query.Where(a => a.OccurredAt < to.ToUniversalTime());
        if (filter.Before is { } before) query = query.Where(a => a.Id < before);

        var limit = Limit(filter.Limit);
        // Users are client-filtered too, so a name is only ever shown for a user of the same client.
        var rows = await query
            .OrderByDescending(a => a.Id)
            .Take(limit + 1)
            .Select(a => new
            {
                a.Id, a.OccurredAt, a.UserId, a.Action, a.EntityType, a.EntityId, a.Changes, a.TraceId,
                UserName = db.Users.Where(u => u.Id == a.UserId).Select(u => u.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var items = rows.Take(limit).Select(a => new ChangeEntry(
            a.Id, a.OccurredAt, a.UserId, a.UserName, a.Action, a.EntityType, a.EntityId,
            JsonDocument.Parse(a.Changes).RootElement.Clone(), a.TraceId)).ToList();
        return new AuditPage<ChangeEntry>(items, rows.Count > limit ? items[^1].Id : null);
    }

    public async Task<AuditPage<AccessEntryView>> ListAccessAsync(AccessFilter filter, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return new AuditPage<AccessEntryView>([], null);
        }

        var query = db.AccessLogs.AsNoTracking().Where(a => a.ClientId == clientId);
        if (filter.Event is { Length: > 0 } accessEvent) query = query.Where(a => a.Event == accessEvent);
        if (filter.UserId is { } userId) query = query.Where(a => a.UserId == userId);
        if (filter.SubjectType is { Length: > 0 } subjectType) query = query.Where(a => a.SubjectType == subjectType);
        if (filter.SubjectId is { } subjectId) query = query.Where(a => a.SubjectIds!.Contains(subjectId));
        if (filter.From is { } from) query = query.Where(a => a.OccurredAt >= from.ToUniversalTime());
        if (filter.To is { } to) query = query.Where(a => a.OccurredAt < to.ToUniversalTime());
        if (filter.Before is { } before) query = query.Where(a => a.Id < before);

        var limit = Limit(filter.Limit);
        var rows = await query
            .OrderByDescending(a => a.Id)
            .Take(limit + 1)
            .Select(a => new
            {
                a.Id, a.OccurredAt, a.UserId, a.Event, a.SubjectType, a.SubjectIds, a.Detail, a.IpAddress, a.TraceId,
                UserName = db.Users.Where(u => u.Id == a.UserId).Select(u => u.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);

        var items = rows.Take(limit).Select(a => new AccessEntryView(
            a.Id, a.OccurredAt, a.UserId, a.UserName, a.Event, a.SubjectType, a.SubjectIds ?? [],
            a.Detail, a.IpAddress, a.TraceId)).ToList();
        return new AuditPage<AccessEntryView>(items, rows.Count > limit ? items[^1].Id : null);
    }

    private static int Limit(int requested) => Math.Clamp(requested, 1, AuditPaging.MaxLimit);
}
