namespace ImmunoCare.Application.Authentication;

/// <summary>
/// An active user of an active client, as needed to issue tokens. <see cref="Permissions"/> is every
/// permission granted by any of the user's roles; it goes into the access token.
/// </summary>
/// <param name="InTeam">Whether the user is in a requesting unit now (medical-request-tracking.md, decision 1).</param>
public sealed record AuthenticatedUser(
    int UserId,
    int ClientId,
    string ClientName,
    string Email,
    string DisplayName,
    IReadOnlyList<string> Roles,
    IReadOnlyList<string> Permissions,
    bool InTeam = false);

/// <param name="RoleCode">Code of one of the client's roles, e.g. "ADMINISTRATOR".</param>
public sealed record NewUser(string ClientCode, string Email, string DisplayName, string Password, string RoleCode);

public enum CreateUserOutcome
{
    Created,
    ClientNotFound,
    RoleNotFound,
    InvalidEmail,
    EmailTaken,
    WeakPassword,
}

public sealed record CreateUserResult(CreateUserOutcome Outcome, int? UserId = null, IReadOnlyList<string>? Problems = null);

/// <summary>User accounts and password sign-in. Implemented in Infrastructure.</summary>
public interface IUserAccounts
{
    /// <summary>
    /// Checks an email and password. Returns null when they are wrong, the account is locked,
    /// or the user or client is inactive; callers must not tell these cases apart to the user.
    /// </summary>
    Task<AuthenticatedUser?> ValidateCredentialsAsync(string email, string password, CancellationToken cancellationToken);

    /// <summary>
    /// The user if they (and their client) are still active, with their current roles and permissions;
    /// checked again on every token refresh, so role changes and deactivation take effect there.
    /// </summary>
    Task<AuthenticatedUser?> FindActiveAsync(int userId, CancellationToken cancellationToken);

    Task<CreateUserResult> CreateAsync(NewUser user, CancellationToken cancellationToken);
}
