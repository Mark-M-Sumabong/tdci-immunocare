using System.Globalization;
using System.Text.RegularExpressions;

namespace ImmunoCare.Domain.CrewRecords;

/// <summary>
/// Medical summary numbers (crew-medical-records.md, E9): <c>MSU-{yyyy}-{nnnnnn}</c>. Taken in the transaction that generates
/// the summary, so a preview never has one. The year is the client's; the sequence restarts at 1 every year.
/// </summary>
public static partial class SummaryNumber
{
    /// <summary>The counter series that gives these numbers out (<c>RequestNumberCounters.Series</c>).</summary>
    public const string Series = "MSU";

    /// <summary>"MSU-" + year + "-" + up to 12 digits.</summary>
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

    [GeneratedRegex(@"^MSU-[0-9]{4}-[0-9]{6,12}\z", RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
