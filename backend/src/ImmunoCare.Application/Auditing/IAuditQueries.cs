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

    /// <summary>Most users and most crew members returned by one people search.</summary>
    public const int PeopleLimit = 10;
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

/// <param name="Subjects">The records seen, with a readable name; a record deleted since is shown by its id only.</param>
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
    string? TraceId,
    IReadOnlyList<SubjectName> Subjects);

/// <summary>A record named in the access log, e.g. crew member 42 = "Dela Cruz, Mark (CRW-00042)".</summary>
public sealed record SubjectName(int Id, string Name);

/// <summary>Kinds of people the audit screen can search for and filter on.</summary>
public static class SubjectTypes
{
    public const string CrewMember = "CrewMember";
    public const string User = "User";
}

/// <summary>A user or crew member found by <see cref="IAuditQueries.FindPeopleAsync"/>.</summary>
/// <param name="Type">One of <see cref="SubjectTypes"/>.</param>
/// <param name="Detail">The employee number of a crew member, the email of a user.</param>
public sealed record PersonMatch(string Type, int Id, string Name, string Detail);

/// <summary>
/// Newest first. <see cref="NextBefore"/> is the <c>before</c> value for the next (older) page, or null at the end.
/// </summary>
public sealed record AuditPage<T>(IReadOnlyList<T> Items, long? NextBefore);

/// <summary>Reads the current client's audit trail and access log (permission audit.view). Implemented in Infrastructure.</summary>
public interface IAuditQueries
{
    Task<AuditPage<ChangeEntry>> ListChangesAsync(ChangeFilter filter, CancellationToken cancellationToken);

    Task<AuditPage<AccessEntryView>> ListAccessAsync(AccessFilter filter, CancellationToken cancellationToken);

    /// <summary>
    /// Users (by name or email) and crew members (by name or employee number) of the current client matching
    /// <paramref name="search"/>, at most <see cref="AuditPaging.PeopleLimit"/> of each, to pick a filter.
    /// </summary>
    Task<IReadOnlyList<PersonMatch>> FindPeopleAsync(string search, CancellationToken cancellationToken);
}
