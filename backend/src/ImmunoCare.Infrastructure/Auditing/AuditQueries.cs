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

        var page = rows.Take(limit).ToList();
        var names = await SubjectNamesAsync(
            page.Where(a => a.SubjectType is not null && a.SubjectIds is not null)
                .SelectMany(a => a.SubjectIds!.Select(id => (Type: a.SubjectType!, Id: id))),
            cancellationToken);

        var items = page.Select(a => new AccessEntryView(
            a.Id, a.OccurredAt, a.UserId, a.UserName, a.Event, a.SubjectType, a.SubjectIds ?? [],
            a.Detail, a.IpAddress, a.TraceId,
            (a.SubjectIds ?? []).Select(id => new SubjectName(id, names.GetValueOrDefault((a.SubjectType!, id)) ?? $"#{id}")).ToList()))
            .ToList();
        return new AuditPage<AccessEntryView>(items, rows.Count > limit ? items[^1].Id : null);
    }

    public async Task<IReadOnlyList<PersonMatch>> FindPeopleAsync(string search, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null)
        {
            return [];
        }

        // Users and crew members are client-filtered by EF, so only the current client's people are found.
        var pattern = $"%{EscapeLike(search.Trim())}%";
        var users = await db.Users.AsNoTracking()
            .Where(u => EF.Functions.ILike(u.DisplayName, pattern, Escape) || EF.Functions.ILike(u.Email, pattern, Escape))
            .OrderBy(u => u.DisplayName)
            .Take(AuditPaging.PeopleLimit)
            .Select(u => new PersonMatch(SubjectTypes.User, u.Id, u.DisplayName, u.Email))
            .ToListAsync(cancellationToken);
        var crew = await db.CrewMembers.AsNoTracking()
            .Where(c => EF.Functions.ILike(c.FamilyName + ", " + c.GivenName, pattern, Escape)
                || EF.Functions.ILike(c.GivenName + " " + c.FamilyName, pattern, Escape)
                || EF.Functions.ILike(c.EmployeeNumber, pattern, Escape))
            .OrderBy(c => c.FamilyName).ThenBy(c => c.GivenName)
            .Take(AuditPaging.PeopleLimit)
            .Select(c => new PersonMatch(SubjectTypes.CrewMember, c.Id, c.FamilyName + ", " + c.GivenName, c.EmployeeNumber))
            .ToListAsync(cancellationToken);
        return [.. users, .. crew];
    }

    private const string Escape = "\\";

    /// <summary>Searches for the text as typed: % and _ are not wildcards.</summary>
    private static string EscapeLike(string text) =>
        text.Replace(Escape, Escape + Escape, StringComparison.Ordinal)
            .Replace("%", Escape + "%", StringComparison.Ordinal)
            .Replace("_", Escape + "_", StringComparison.Ordinal);

    /// <summary>
    /// Readable names of the users and crew members on a page, from the client-filtered tables (so never another
    /// client's). Records deleted since, or of an unknown type, have no name.
    /// </summary>
    private async Task<Dictionary<(string Type, int Id), string>> SubjectNamesAsync(
        IEnumerable<(string Type, int Id)> subjects, CancellationToken cancellationToken)
    {
        var wanted = subjects.Distinct().ToList();
        var names = new Dictionary<(string Type, int Id), string>();

        var crewIds = wanted.Where(s => s.Type == SubjectTypes.CrewMember).Select(s => s.Id).ToList();
        if (crewIds.Count > 0)
        {
            var crew = await db.CrewMembers.AsNoTracking()
                .Where(c => crewIds.Contains(c.Id))
                .Select(c => new { c.Id, c.FamilyName, c.GivenName, c.EmployeeNumber })
                .ToListAsync(cancellationToken);
            foreach (var c in crew) names[(SubjectTypes.CrewMember, c.Id)] = $"{c.FamilyName}, {c.GivenName} ({c.EmployeeNumber})";
        }

        var userIds = wanted.Where(s => s.Type == SubjectTypes.User).Select(s => s.Id).ToList();
        if (userIds.Count > 0)
        {
            var users = await db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id))
                .Select(u => new { u.Id, u.DisplayName })
                .ToListAsync(cancellationToken);
            foreach (var u in users) names[(SubjectTypes.User, u.Id)] = u.DisplayName;
        }

        return names;
    }

    private static int Limit(int requested) => Math.Clamp(requested, 1, AuditPaging.MaxLimit);
}
