using System.Globalization;

namespace ImmunoCare.Application.Dashboard;

/// <summary>Rounding and percentage rules shared by every dashboard figure.</summary>
public static class DashboardMath
{
    /// <summary>Rounds to one decimal, halves away from zero (78.65 → 78.7).</summary>
    public static double Round1(double value) => Math.Round(value, 1, MidpointRounding.AwayFromZero);

    /// <summary><paramref name="part"/> as a percentage of <paramref name="whole"/>, one decimal; 0 when the whole is 0.</summary>
    public static double Percent(int part, int whole) => whole == 0 ? 0 : Round1(100.0 * part / whole);

    /// <summary>Relative change in percent, one decimal; null when there is no previous value to compare with.</summary>
    public static double? ChangePercent(double current, double? previous) =>
        previous is null or 0 ? null : Round1((current / previous.Value - 1) * 100);

    /// <summary>
    /// A signed number for display: "+3.8", "−1.2" (true minus sign), "0.0".
    /// </summary>
    public static string Signed(double value, string format = "0.0")
    {
        var text = Math.Abs(value).ToString(format, CultureInfo.InvariantCulture);
        if (double.Parse(text, CultureInfo.InvariantCulture) == 0)
        {
            return text;
        }

        return (value > 0 ? "+" : "−") + text;
    }
}
