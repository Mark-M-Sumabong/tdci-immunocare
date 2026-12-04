using System.Net.Mail;
using System.Security.Cryptography;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Domain.Users;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ImmunoCare.Infrastructure.Authentication;

/// <summary>
/// Password sign-in against the Users table. Sign-in happens before any client is known, so these
/// lookups deliberately bypass the client filter and select by user id or unique email only.
/// </summary>
internal sealed class UserAccounts(
    ImmunoCareDbContext db,
    IPasswordHasher<User> hasher,
    TimeProvider clock,
    ILogger<UserAccounts> logger) : IUserAccounts
{
    /// <summary>
    /// Verified when the email is unknown, so a wrong email takes as long as a wrong password
    /// and response times do not reveal which emails have accounts.
    /// </summary>
    private static string? dummyHash;

    private string DummyHash => dummyHash ??=
        hasher.HashPassword(null!, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    public async Task<AuthenticatedUser?> ValidateCredentialsAsync(string email, string password, CancellationToken cancellationToken)
    {
        var normalizedEmail = User.NormalizeEmail(email);
        var user = await db.Users.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken);

        if (user?.PasswordHash is null)
        {
            hasher.VerifyHashedPassword(null!, DummyHash, password);
            return null;
        }

        var now = clock.GetUtcNow();
        if (user.IsLockedOut(now))
        {
            logger.LogWarning("Sign-in refused for user {UserId}: account locked until {LockoutEndsAt}.", user.Id, user.LockoutEndsAt);
            return null;
        }

        var verification = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            user.RecordFailedLogin(now);
            await SaveLoginStateAsync(user, newPasswordHash: null, cancellationToken);
            if (user.IsLockedOut(now))
            {
                logger.LogWarning("User {UserId} locked after {Attempts} wrong passwords.", user.Id, user.FailedLoginCount);
            }

            return null;
        }

        var account = await FindActiveAsync(user.Id, cancellationToken);
        if (account is null)
        {
            logger.LogWarning("Sign-in refused for user {UserId}: the user or the client is inactive.", user.Id);
            return null;
        }

        user.RecordSuccessfulLogin(now);
        // Hashes made with older, weaker settings are upgraded while the password is at hand.
        var newHash = verification == PasswordVerificationResult.SuccessRehashNeeded ? hasher.HashPassword(user, password) : null;
        await SaveLoginStateAsync(user, newHash, cancellationToken);
        return account;
    }

    public Task<AuthenticatedUser?> FindActiveAsync(int userId, CancellationToken cancellationToken) =>
        db.Users.IgnoreQueryFilters()
            .Where(u => u.Id == userId && u.IsActive)
            .Join(db.Clients.Where(c => c.IsActive), u => u.ClientId, c => c.Id,
                (u, c) => new AuthenticatedUser(u.Id, c.Id, c.Name, u.Email, u.DisplayName))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<CreateUserResult> CreateAsync(NewUser newUser, CancellationToken cancellationToken)
    {
        var email = newUser.Email.Trim();
        if (!MailAddress.TryCreate(email, out var address) || address.Address != email || email.Length > 254)
        {
            return new CreateUserResult(CreateUserOutcome.InvalidEmail);
        }

        var problems = PasswordPolicy.Check(newUser.Password, email);
        if (problems.Count > 0)
        {
            return new CreateUserResult(CreateUserOutcome.WeakPassword, Problems: problems);
        }

        var clientCode = newUser.ClientCode.Trim().ToUpperInvariant();
        var clientId = await db.Clients
            .Where(c => c.Code == clientCode && c.IsActive)
            .Select(c => (int?)c.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (clientId is null)
        {
            return new CreateUserResult(CreateUserOutcome.ClientNotFound);
        }

        var normalizedEmail = User.NormalizeEmail(email);
        if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.NormalizedEmail == normalizedEmail, cancellationToken))
        {
            return new CreateUserResult(CreateUserOutcome.EmailTaken);
        }

        var user = new User
        {
            ClientId = clientId.Value,
            Email = email,
            NormalizedEmail = normalizedEmail,
            DisplayName = newUser.DisplayName.Trim(),
        };
        user.PasswordHash = hasher.HashPassword(user, newUser.Password);
        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken);
        return new CreateUserResult(CreateUserOutcome.Created, user.Id);
    }

    /// <summary>
    /// Writes only the sign-in bookkeeping, directly: it is not an edit of the user's details,
    /// so ModifiedAt/ModifiedBy stay as they were.
    /// </summary>
    private Task SaveLoginStateAsync(User user, string? newPasswordHash, CancellationToken cancellationToken) =>
        db.Users.IgnoreQueryFilters()
            .Where(u => u.Id == user.Id)
            .ExecuteUpdateAsync(set =>
            {
                set.SetProperty(u => u.FailedLoginCount, user.FailedLoginCount)
                    .SetProperty(u => u.LockoutEndsAt, user.LockoutEndsAt)
                    .SetProperty(u => u.LastLoginAt, user.LastLoginAt);
                if (newPasswordHash is not null)
                {
                    set.SetProperty(u => u.PasswordHash, newPasswordHash);
                }
            }, cancellationToken);
}
