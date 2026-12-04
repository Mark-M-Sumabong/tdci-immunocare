using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Users;

/// <summary>
/// A named set of permissions within one client, e.g. "Administrator". Users get their permissions only
/// through roles. Each client has its own roles, so a role never reaches into another client's data.
/// </summary>
public sealed class Role : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>Short identifier, unique within the client, e.g. "ADMINISTRATOR"; upper-case letters, digits and hyphens.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public required string Description { get; set; }

    /// <summary>
    /// A standard role defined in code. Its name and permissions are kept in step with the code at every
    /// start of the API, so a new permission reaches every client's standard roles without manual work.
    /// </summary>
    public bool IsSystem { get; set; }

    public ICollection<RolePermission> Permissions { get; } = [];
}

/// <summary>One permission granted by a role, e.g. "dashboard.view".</summary>
public sealed class RolePermission : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int RoleId { get; set; }

    /// <summary>Permission code from the application's permission list (see <c>Permissions</c>).</summary>
    public required string Permission { get; set; }
}

/// <summary>A role held by a user; a user may hold several, and gets every permission any of them grants.</summary>
public sealed class UserRole : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int UserId { get; set; }

    public int RoleId { get; set; }

    public Role? Role { get; set; }
}
