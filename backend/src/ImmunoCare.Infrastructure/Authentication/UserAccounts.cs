using System.Net.Mail;
using System.Security.Cryptography;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authentication;
using ImmunoCare.Application.Authorization;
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
    ISystemRoleSync roleSync,
    IAccessLog accessLog,
    TimeProvider clock,
    ILogger<UserAccounts> logger) : IUserAccounts
{
    /// <summary>A sign-in event of a known user, in their client.</summary>
    private Task RecordAsync(string accessEvent, User user, string? detail, CancellationToken cancellationToken) =>
        accessLog.RecordAsync(new AccessEntry(accessEvent, user.Id, user.ClientId, Detail: detail), cancellationToken);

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
            // No user and no client: the typed email is not stored (it may be a mistyped password).
            await accessLog.RecordAsync(new AccessEntry(AccessEvents.SignInFailed, Detail: "Unknown email"), cancellationToken);
            return null;
        }

        var now = clock.GetUtcNow();
        if (user.IsLockedOut(now))
        {
            logger.LogWarning("Sign-in refused for user {UserId}: account locked until {LockoutEndsAt}.", user.Id, user.LockoutEndsAt);
            await RecordAsync(AccessEvents.SignInRefused, user, "Account locked", cancellationToken);
            return null;
        }

        var verification = hasher.VerifyHashedPassword(user, user.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
        {
            user.RecordFailedLogin(now);
            await SaveLoginStateAsync(user, newPasswordHash: null, cancellationToken);
            await RecordAsync(AccessEvents.SignInFailed, user, "Wrong password", cancellationToken);
            if (user.IsLockedOut(now))
            {
                logger.LogWarning("User {UserId} locked after {Attempts} wrong passwords.", user.Id, user.FailedLoginCount);
                await RecordAsync(AccessEvents.AccountLocked, user, $"{user.FailedLoginCount} wrong passwords in a row", cancellationToken);
            }

            return null;
        }

        var account = await FindActiveAsync(user.Id, cancellationToken);
        if (account is null)
        {
            logger.LogWarning("Sign-in refused for user {UserId}: the user or the client is inactive.", user.Id);
            await RecordAsync(AccessEvents.SignInRefused, user, "User or client inactive", cancellationToken);
            return null;
        }

        user.RecordSuccessfulLogin(now);
        // Hashes made with older, weaker settings are upgraded while the password is at hand.
        var newHash = verification == PasswordVerificationResult.SuccessRehashNeeded ? hasher.HashPassword(user, password) : null;
        await SaveLoginStateAsync(user, newHash, cancellationToken);
        await RecordAsync(AccessEvents.SignInSucceeded, user, null, cancellationToken);
        return account;
    }

    public async Task<AuthenticatedUser?> FindActiveAsync(int userId, CancellationToken cancellationToken)
    {
        var account = await db.Users.IgnoreQueryFilters()
            .Where(u => u.Id == userId && u.IsActive)
            .Join(db.Clients.Where(c => c.IsActive), u => u.ClientId, c => c.Id,
                (u, c) => new { u.Id, ClientId = c.Id, ClientName = c.Name, u.Email, u.DisplayName })
            .SingleOrDefaultAsync(cancellationToken);
        if (account is null)
        {
            return null;
        }

        // No client is selected yet at sign-in, so the filter is bypassed and the client is matched explicitly.
        var roles = await db.UserRoles.IgnoreQueryFilters()
            .Where(ur => ur.UserId == account.Id && ur.ClientId == account.ClientId)
            .Select(ur => new
            {
                ur.Role!.Name,
                Permissions = ur.Role.Permissions.Select(p => p.Permission).ToList(),
            })
            .ToListAsync(cancellationToken);

        // Only codes this version of the application knows are granted.
        var permissions = roles.SelectMany(r => r.Permissions)
            .Where(Permissions.IsKnown)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToList();
        var inTeam = await db.RequestingUnitMembers.IgnoreQueryFilters()
            .AnyAsync(m => m.UserId == account.Id && m.ClientId == account.ClientId, cancellationToken);
        return new AuthenticatedUser(
            account.Id,
            account.ClientId,
            account.ClientName,
            account.Email,
            account.DisplayName,
            roles.Select(r => r.Name).Order(StringComparer.Ordinal).ToList(),
            permissions,
            inTeam);
    }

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

        // The client's standard roles exist before its first user is given one.
        await roleSync.SyncClientAsync(clientId.Value, cancellationToken);
        var roleCode = newUser.RoleCode.Trim().ToUpperInvariant();
        var roleId = await db.Roles.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId.Value && r.Code == roleCode)
            .Select(r => (int?)r.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (roleId is null)
        {
            return new CreateUserResult(CreateUserOutcome.RoleNotFound);
        }

        var user = new User
        {
            ClientId = clientId.Value,
            Email = email,
            NormalizedEmail = normalizedEmail,
            DisplayName = newUser.DisplayName.Trim(),
        };
        user.PasswordHash = hasher.HashPassword(user, newUser.Password);
        user.Roles.Add(new UserRole { ClientId = clientId.Value, RoleId = roleId.Value });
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
