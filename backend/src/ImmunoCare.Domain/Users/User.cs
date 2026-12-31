using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Users;

/// <summary>
/// A person who signs in to ImmunoCare. Every user belongs to exactly one client and only ever
/// works in that client's data. Users are deactivated, never deleted, so audit fields stay meaningful.
/// </summary>
public sealed class User : AuditableEntity, IClientOwned
{
    /// <summary>Consecutive wrong passwords before the account is locked.</summary>
    public const int MaxFailedLogins = 5;

    /// <summary>How long a locked account stays locked.</summary>
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public int ClientId { get; set; }

    /// <summary>Sign-in name, as the user typed it when the account was created.</summary>
    public required string Email { get; set; }

    /// <summary><see cref="Email"/> in a fixed form for lookups; unique across all clients.</summary>
    public required string NormalizedEmail { get; set; }

    public required string DisplayName { get; set; }

    public const int TitleMaxLength = 100;

    /// <summary>
    /// The job title printed under an approval, e.g. "Company Medical Officer" (crew-medical-records.md, E6). Set by an
    /// administrator, never by the user.
    /// </summary>
    public string? Title { get; set; }

    /// <summary>
    /// Salted, slow hash (PBKDF2); never the password itself. Null for a user who signs in only
    /// through an external identity provider (later: Microsoft Entra ID or Amazon Cognito).
    /// </summary>
    public string? PasswordHash { get; set; }

    /// <summary>An inactive user cannot sign in, and their refresh tokens stop working.</summary>
    public bool IsActive { get; set; } = true;

    public int FailedLoginCount { get; private set; }

    public DateTimeOffset? LockoutEndsAt { get; private set; }

    public DateTimeOffset? LastLoginAt { get; private set; }

    /// <summary>Issuer of an external identity linked to this user (e.g. an Entra ID tenant). Reserved.</summary>
    public string? ExternalIssuer { get; set; }

    /// <summary>The user's id ("sub") at <see cref="ExternalIssuer"/>. Reserved.</summary>
    public string? ExternalSubject { get; set; }

    /// <summary>The user's roles; their permissions decide what the user may see and do.</summary>
    public ICollection<UserRole> Roles { get; } = [];

    public static string NormalizeEmail(string email) => email.Trim().ToUpperInvariant();

    public bool IsLockedOut(DateTimeOffset now) => LockoutEndsAt > now;

    /// <summary>Counts a wrong password; the fifth in a row locks the account for 15 minutes.</summary>
    public void RecordFailedLogin(DateTimeOffset now)
    {
        if (LockoutEndsAt is { } endedAt && endedAt <= now)
        {
            // A finished lockout starts a fresh count.
            FailedLoginCount = 0;
            LockoutEndsAt = null;
        }

        FailedLoginCount++;
        if (FailedLoginCount >= MaxFailedLogins)
        {
            LockoutEndsAt = now + LockoutDuration;
        }
    }

    /// <summary>An administrator ends a lockout early; the count of wrong passwords starts again.</summary>
    public void Unlock()
    {
        FailedLoginCount = 0;
        LockoutEndsAt = null;
    }

    public void RecordSuccessfulLogin(DateTimeOffset now)
    {
        FailedLoginCount = 0;
        LockoutEndsAt = null;
        LastLoginAt = now;
    }
}
