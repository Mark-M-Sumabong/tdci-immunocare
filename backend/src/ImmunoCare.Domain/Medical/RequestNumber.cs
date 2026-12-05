using System.Globalization;
using System.Text.RegularExpressions;

namespace ImmunoCare.Domain.Medical;

/// <summary>
/// Medical request numbers: <c>MR-{yyyy}-{nnnnnn}</c>, e.g. <c>MR-2026-000123</c>. The year is the client's year
/// when the draft was created; the sequence restarts at 1 every year and is zero-padded to six digits (a seventh
/// digit is simply added after 999999). Numbers are unique within a client and never change.
/// </summary>
public static partial class RequestNumber
{
    public const int MaxLength = 20;

    public static string Format(int year, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 9999);
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sequence, 999_999_999_999L);

        return string.Create(CultureInfo.InvariantCulture, $"MR-{year:D4}-{sequence:D6}");
    }

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value);

    [GeneratedRegex(@"^MR-[0-9]{4}-[0-9]{6,12}$", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
