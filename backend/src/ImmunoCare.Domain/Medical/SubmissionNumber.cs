using System.Globalization;
using System.Text.RegularExpressions;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// The final request number, given when a request is submitted (section 14.4): <c>IMC-REQ-{yyyy}-{nnnnnn}</c>, e.g.
/// <c>IMC-REQ-2026-004728</c>. The year is the client's year at submission; the sequence restarts at 1 every year
/// and is zero-padded to six digits. Drafts keep their <see cref="RequestNumber"/> (<c>MR-…</c>) as the draft number.
/// Numbers are unique within a client, have no gaps (abandoned drafts never take one) and never change.
/// </summary>
public static partial class SubmissionNumber
{
    public const string Prefix = "IMC-REQ";

    /// <summary>The counter series that gives these numbers out (<c>RequestNumberCounters.Series</c>).</summary>
    public const string Series = Prefix;

    /// <summary>"IMC-REQ-" + year + "-" + up to 12 digits.</summary>
    public const int MaxLength = 25;

    public static string Format(int year, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 9999);
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sequence, 999_999_999_999L);

        return string.Create(CultureInfo.InvariantCulture, $"{Prefix}-{year:D4}-{sequence:D6}");
    }

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value);

    [GeneratedRegex(@"^IMC-REQ-[0-9]{4}-[0-9]{6,12}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
