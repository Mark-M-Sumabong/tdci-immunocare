namespace ImmunoCare.Application.Authorization;

public sealed record RoleReference(int Id, string Code, string Name);

/// <summary>A user of the current client, as administrators see them (no password data).</summary>
/// <param name="Title">The job title printed under their approvals; needed to approve deployment clearances.</param>
public sealed record UserSummary(
    int Id,
    string Email,
    string DisplayName,
    bool IsActive,
    bool IsLockedOut,
    DateTimeOffset? LastLoginAt,
    IReadOnlyList<RoleReference> Roles,
    string? Title = null);

public sealed record RoleSummary(int Id, string Code, string Name, string Description, bool IsSystem, IReadOnlyList<string> Permissions);

public enum UserChangeOutcome
{
    Done,

    /// <summary>No such user in the current client (another client's user is never visible).</summary>
    UserNotFound,

    /// <summary>A role id is not one of the current client's roles.</summary>
    RoleNotFound,

    /// <summary>The change would leave the client without an active user who can manage users.</summary>
    LastAdministrator,

    /// <summary>Administrators cannot deactivate their own account.</summary>
    OwnAccount,
}

/// <summary>
/// User administration within the current client (permission <see cref="Permissions.UsersManage"/>).
/// Every query is limited to the current client, so an administrator never sees or changes another
/// client's users. Implemented in Infrastructure.
/// </summary>
public interface IUserAdministration
{
    Task<IReadOnlyList<UserSummary>> ListUsersAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<RoleSummary>> ListRolesAsync(CancellationToken cancellationToken);

    /// <summary>Replaces the user's roles. Takes effect at the user's next token refresh (15 minutes at most).</summary>
    Task<UserChangeOutcome> SetRolesAsync(int userId, IReadOnlyCollection<int> roleIds, CancellationToken cancellationToken);

    /// <summary>Deactivates or reactivates a user. A deactivated user cannot sign in or refresh tokens.</summary>
    Task<UserChangeOutcome> SetActiveAsync(int userId, bool isActive, CancellationToken cancellationToken);

    /// <summary>Sets the user's job title, or clears it with null. Documents already issued keep the title they were approved with.</summary>
    Task<UserChangeOutcome> SetTitleAsync(int userId, string? title, CancellationToken cancellationToken);

    /// <summary>Ends a lockout after too many wrong passwords, before the 15 minutes are over.</summary>
    Task<UserChangeOutcome> UnlockAsync(int userId, CancellationToken cancellationToken);
}

/// <summary>Creates each client's standard roles (<see cref="SystemRoles"/>) and keeps them in step with the code.</summary>
public interface ISystemRoleSync
{
    /// <summary>All clients. Run at API start.</summary>
    Task SyncAllClientsAsync(CancellationToken cancellationToken);

    /// <summary>One client, e.g. before its first user is created.</summary>
    Task SyncClientAsync(int clientId, CancellationToken cancellationToken);
}
