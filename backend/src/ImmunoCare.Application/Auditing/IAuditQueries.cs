using System.Text.Json;

namespace ImmunoCare.Application.Auditing;

public sealed record ChangeFilter(
    string? EntityType = null,
    int? EntityId = null,
    int? UserId = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    long? Before = null,
    int Limit = AuditPaging.DefaultLimit);

public sealed record AccessFilter(
    string? Event = null,
    int? UserId = null,
    string? SubjectType = null,
    int? SubjectId = null,
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    long? Before = null,
    int Limit = AuditPaging.DefaultLimit);

public static class AuditPaging
{
    public const int DefaultLimit = 50;
    public const int MaxLimit = 200;
}

/// <param name="UserName">The acting user's name, or null for the system.</param>
/// <param name="Changes">Changed columns: <c>{"Column": {"old": …, "new": …}}</c>.</param>
public sealed record ChangeEntry(
    long Id,
    DateTimeOffset OccurredAt,
    int? UserId,
    string? UserName,
    string Action,
    string EntityType,
    int EntityId,
    JsonElement Changes,
    string? TraceId);

public sealed record AccessEntryView(
    long Id,
    DateTimeOffset OccurredAt,
    int? UserId,
    string? UserName,
    string Event,
    string? SubjectType,
    IReadOnlyList<int> SubjectIds,
    string? Detail,
    string? IpAddress,
    string? TraceId);

/// <summary>
/// Newest first. <see cref="NextBefore"/> is the <c>before</c> value for the next (older) page, or null at the end.
/// </summary>
public sealed record AuditPage<T>(IReadOnlyList<T> Items, long? NextBefore);

/// <summary>Reads the current client's audit trail and access log (permission audit.view). Implemented in Infrastructure.</summary>
public interface IAuditQueries
{
    Task<AuditPage<ChangeEntry>> ListChangesAsync(ChangeFilter filter, CancellationToken cancellationToken);

    Task<AuditPage<AccessEntryView>> ListAccessAsync(AccessFilter filter, CancellationToken cancellationToken);
}
