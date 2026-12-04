namespace ImmunoCare.Application.Authentication;

/// <summary>An active user of an active client, as needed to issue tokens.</summary>
public sealed record AuthenticatedUser(int UserId, int ClientId, string ClientName, string Email, string DisplayName);

public sealed record NewUser(string ClientCode, string Email, string DisplayName, string Password);

public enum CreateUserOutcome
{
    Created,
    ClientNotFound,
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

    /// <summary>The user if they (and their client) are still active; checked again on every token refresh.</summary>
    Task<AuthenticatedUser?> FindActiveAsync(int userId, CancellationToken cancellationToken);

    Task<CreateUserResult> CreateAsync(NewUser user, CancellationToken cancellationToken);
}
