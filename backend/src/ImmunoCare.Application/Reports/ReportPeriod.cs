using System.Globalization;
using ImmunoCare.Application.MedicalRequests;

namespace ImmunoCare.Application.Reports;

/// <summary>
/// The months a report covers, each given by its first day, on the company's calendar (reports-analytics.md, 3.1).
/// </summary>
/// <param name="ThisMonth">The month that is still running.</param>
public sealed record ReportPeriod(DateOnly From, DateOnly To, DateOnly ThisMonth)
{
    public const int DefaultMonths = 6;
    public const int MaxMonths = 24;

    /// <summary>How far back a period can start.</summary>
    public const int MaxMonthsBack = 60;

    private const string MonthFormat = "yyyy-MM";

    public int Count => MonthsBetween(From, To) + 1;

    /// <summary>A part of a month against a full one would always look like a fall, so such a period isn't compared.</summary>
    public bool IncludesThisMonth => To == ThisMonth;

    public DateOnly PreviousFrom => From.AddMonths(-Count);

    public DateOnly PreviousTo => From.AddMonths(-1);

    /// <summary>The period's months; after the last full month also the running one, which the totals leave out.</summary>
    public IReadOnlyList<DateOnly> ChartMonths =>
        [.. Enumerable.Range(0, Count).Select(From.AddMonths), .. To == ThisMonth.AddMonths(-1) ? new[] { ThisMonth } : []];

    public bool Holds(DateOnly month) => month >= From && month <= To;

    public bool PreviousHolds(DateOnly month) => month >= PreviousFrom && month <= PreviousTo;

    /// <summary>The first month a section reads: the previous period's, when there is one to compare with.</summary>
    public DateOnly ReadFrom => IncludesThisMonth ? From : PreviousFrom;

    public ReportPeriodView View() =>
        new(Text(From), Text(To), IncludesThisMonth ? null : Text(PreviousFrom), IncludesThisMonth ? null : Text(PreviousTo));

    public static DateOnly MonthOf(DateOnly date) => new(date.Year, date.Month, 1);

    public static DateOnly Earliest(DateOnly thisMonth) => thisMonth.AddMonths(-MaxMonthsBack);

    public static string Text(DateOnly month) => month.ToString(MonthFormat, CultureInfo.InvariantCulture);

    public static int MonthsBetween(DateOnly from, DateOnly to) => ((to.Year - from.Year) * 12) + to.Month - from.Month;

    /// <summary>Without months, the last <see cref="DefaultMonths"/> full ones. Null when something is wrong, named in <paramref name="errors"/>.</summary>
    public static ReportPeriod? Create(string? from, string? to, DateOnly today, FieldErrors errors)
    {
        var thisMonth = MonthOf(today);
        if (string.IsNullOrWhiteSpace(from) && string.IsNullOrWhiteSpace(to))
        {
            return new(thisMonth.AddMonths(-DefaultMonths), thisMonth.AddMonths(-1), thisMonth);
        }

        // Both are read first, so both can be named as wrong.
        var (start, end) = (Month(from, "from", errors), Month(to, "to", errors));
        if (start is not { } first || end is not { } last)
        {
            return null;
        }

        if (last > thisMonth)
        {
            errors.Add("to", "Choose a month up to this one.");
        }
        else if (last < first)
        {
            errors.Add("to", "The last month can't be before the first.");
        }
        else if (first < Earliest(thisMonth))
        {
            errors.Add("from", $"Reports go back {MaxMonthsBack / 12} years at most.");
        }
        else if (MonthsBetween(first, last) >= MaxMonths)
        {
            errors.Add("to", $"Choose at most {MaxMonths} months.");
        }
        else
        {
            return new(first, last, thisMonth);
        }

        return null;
    }

    private static DateOnly? Month(string? text, string field, FieldErrors errors)
    {
        if (DateOnly.TryParseExact(text?.Trim(), MonthFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
        {
            return month;
        }

        errors.Add(field, "Enter a month as YYYY-MM.");
        return null;
    }
}
