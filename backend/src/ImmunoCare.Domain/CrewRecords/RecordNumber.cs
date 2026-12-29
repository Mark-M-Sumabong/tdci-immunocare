using System.Globalization;
using System.Text.RegularExpressions;

namespace ImmunoCare.Domain.CrewRecords;

/// <summary>
/// Medical record numbers (decision 9): <c>CMR-{yyyy}-{nnnnnn}</c>, e.g. <c>CMR-2026-000123</c>. Not <c>MR-…</c>, which
/// is a medical request's draft number. The year is the client's year when the record is created; the sequence restarts
/// at 1 every year. The number is taken in the creating transaction, so drafts never have one.
/// </summary>
public static partial class RecordNumber
{
    /// <summary>The counter series that gives these numbers out (<c>RequestNumberCounters.Series</c>).</summary>
    public const string Series = "CMR";

    /// <summary>"CMR-" + year + "-" + up to 12 digits.</summary>
    public const int MaxLength = 21;

    public static string Format(int year, long sequence)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(year, 2000);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(year, 9999);
        ArgumentOutOfRangeException.ThrowIfLessThan(sequence, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sequence, 999_999_999_999L);

        return string.Create(CultureInfo.InvariantCulture, $"{Series}-{year:D4}-{sequence:D6}");
    }

    public static bool IsValid(string? value) => value is not null && Pattern().IsMatch(value);

    [GeneratedRegex(@"^CMR-[0-9]{4}-[0-9]{6,12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
