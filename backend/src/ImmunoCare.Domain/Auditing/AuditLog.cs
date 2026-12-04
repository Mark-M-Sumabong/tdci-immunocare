namespace ImmunoCare.Domain.Auditing;

/// <summary>
/// One change to a stored record: who inserted, updated or deleted what, when, with the old and new values.
/// Written automatically in the same transaction as the change, so a change is never saved without its entry.
/// Append-only: the database refuses updates and deletes of this table.
/// </summary>
/// <remarks>
/// Deliberately not an <c>AuditableEntity</c> (a log of changes has no changes of its own) and not
/// client-filtered: <see cref="ClientId"/> may be null for system-wide records. Readers select the
/// current client's entries explicitly.
/// </remarks>
public sealed class AuditLog
{
    public long Id { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>The client the changed record belongs to.</summary>
    public int? ClientId { get; set; }

    /// <summary>Who made the change; null for the system (startup tasks, command line).</summary>
    public int? UserId { get; set; }

    /// <summary><see cref="AuditActions"/>.</summary>
    public required string Action { get; set; }

    /// <summary>Table of the changed record, e.g. "UserRoles".</summary>
    public required string EntityType { get; set; }

    public int EntityId { get; set; }

    /// <summary>
    /// JSON object of the changed columns: <c>{"IsActive": {"old": true, "new": false}}</c>. An insert has only
    /// "new" values, a delete only "old" ones. Secrets (password hashes) appear as "(changed)", never as values.
    /// </summary>
    public required string Changes { get; set; }

    /// <summary>W3C trace id of the request, to find the matching server log lines.</summary>
    public string? TraceId { get; set; }
}

public static class AuditActions
{
    public const string Insert = "Insert";
    public const string Update = "Update";
    public const string Delete = "Delete";
}
