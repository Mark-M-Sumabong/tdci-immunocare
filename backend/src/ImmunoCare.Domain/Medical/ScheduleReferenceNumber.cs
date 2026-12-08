using System.Text.RegularExpressions;

namespace ImmunoCare.Domain.Medical;

/// <summary>The clinic's reference number for a confirmed appointment (S3): 1–50 letters, digits and <c>-/_.</c>.</summary>
public static partial class ScheduleReferenceNumber
{
    public const int MaxLength = 50;

    /// <summary>The database check constraint's form of the rule (PostgreSQL's <c>$</c> is the end of the text).</summary>
    public const string DatabasePattern = "^[A-Za-z0-9/_.-]{1,50}$";

    public static bool IsValid(string? reference) => reference is not null && Format().IsMatch(reference);

    [GeneratedRegex(@"^[A-Za-z0-9/_.-]{1,50}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Format();
}
