namespace ImmunoCare.Application.Authentication;

/// <summary>
/// Password rules, following current NIST guidance (SP 800-63B): length matters, forced
/// character mixes do not. Long passphrases are encouraged; every character is allowed.
/// </summary>
public static class PasswordPolicy
{
    public const int MinimumLength = 12;

    /// <summary>Upper bound that stops very long inputs being used to slow the hash down.</summary>
    public const int MaximumLength = 128;

    /// <summary>Returns the rules the password breaks; empty when it is acceptable.</summary>
    public static IReadOnlyList<string> Check(string password, string email)
    {
        var problems = new List<string>();

        if (password.Length < MinimumLength)
        {
            problems.Add($"Use at least {MinimumLength} characters.");
        }

        if (password.Length > MaximumLength)
        {
            problems.Add($"Use at most {MaximumLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(password) || password.Distinct().Count() < 4)
        {
            problems.Add("Use a less repetitive password.");
        }

        var localPart = email.Split('@')[0].Trim();
        if (localPart.Length >= 3 && password.Contains(localPart, StringComparison.OrdinalIgnoreCase))
        {
            problems.Add("Do not include your email name in the password.");
        }

        return problems;
    }
}
