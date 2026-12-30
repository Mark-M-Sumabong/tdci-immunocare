using System.Globalization;

namespace ImmunoCare.Application.Dashboard;

/// <summary>The figures the insight rules look at.</summary>
/// <param name="PreviousReadyPercent">Readiness at the end of last month; null when nobody had a record yet.</param>
/// <param name="CrewNeedingAttention">Workforce Readiness's Needs Attention, of those joining within <paramref name="JoiningSoonDays"/>.</param>
/// <param name="StaleOpenRequests">Open requests raised more than <paramref name="StaleAfterDays"/> ago.</param>
public sealed record DashboardInsightInputs(
    int TotalCrew,
    double ReadyPercent,
    double? PreviousReadyPercent,
    int CrewNeedingAttention,
    int JoiningSoonDays,
    int PemeCompletedThisWeek,
    int PemeCompletedLastWeek,
    int StaleOpenRequests,
    int StaleAfterDays,
    IReadOnlyList<ComplianceRate> Compliance,
    double ComplianceRiskThreshold);

/// <summary>
/// Builds the "ImmunoCare AI Insights" panel. These are fixed, explainable rules over the
/// dashboard figures, not a machine-learning model: each insight states what it is based on.
/// </summary>
public static class DashboardInsightRules
{
    public static IReadOnlyList<DashboardInsight> Build(DashboardInsightInputs input)
    {
        // Without crew every rate is 0%, which would read as a risk; say what is really going on.
        if (input.TotalCrew == 0)
        {
            return [new("no-crew", "info", "No crew registered yet", "(add crew members to see readiness and compliance insights)")];
        }

        List<DashboardInsight?> insights =
        [
            Readiness(input),
            ActionNeeded(input),
            PemeTrend(input),
            StaleRequests(input),
            ComplianceRisk(input),
        ];

        return insights.OfType<DashboardInsight>().ToList();
    }

    private static DashboardInsight Readiness(DashboardInsightInputs input)
    {
        var ready = Format(input.ReadyPercent);
        if (input.PreviousReadyPercent is not { } previous)
        {
            return new("readiness", "info", $"Readiness at {ready}%", null);
        }

        var change = DashboardMath.Round1(input.ReadyPercent - previous);
        return new(
            "readiness",
            change >= 0 ? "positive" : "warning",
            $"Readiness at {ready}% ({DashboardMath.Signed(change)} pp)",
            "compared with the end of last month");
    }

    private static DashboardInsight ActionNeeded(DashboardInsightInputs input) =>
        input.CrewNeedingAttention > 0
            ? new(
                "action-needed",
                "warning",
                $"{input.CrewNeedingAttention.ToString("N0", CultureInfo.InvariantCulture)} crew need attention before joining",
                $"(joining within {input.JoiningSoonDays} days, not ready, and nothing will finish in time)")
            : new("action-needed", "positive", $"No one joining within {input.JoiningSoonDays} days needs attention", null);

    private static DashboardInsight? PemeTrend(DashboardInsightInputs input)
    {
        var (thisWeek, lastWeek) = (input.PemeCompletedThisWeek, input.PemeCompletedLastWeek);
        if (thisWeek == 0 && lastWeek == 0)
        {
            return null;
        }

        if (lastWeek == 0)
        {
            return new("peme-trend", "trend", $"{thisWeek} PEME completed this week", "(none the week before)");
        }

        var change = Math.Round((100.0 * thisWeek / lastWeek) - 100, MidpointRounding.AwayFromZero);
        var direction = change switch { > 0 => "trending up", < 0 => "trending down", _ => "steady" };
        return new(
            "peme-trend",
            change < 0 ? "warning" : "trend",
            $"PEME completion {direction} ({DashboardMath.Signed(change, "0")}% WoW)",
            $"({thisWeek} this week vs. {lastWeek} last week)");
    }

    private static DashboardInsight? StaleRequests(DashboardInsightInputs input) =>
        input.StaleOpenRequests > 0
            ? new(
                "stale-requests",
                "suggestion",
                $"Follow up on {input.StaleOpenRequests.ToString("N0", CultureInfo.InvariantCulture)} requests open for over {input.StaleAfterDays} days",
                "(faster follow-up shortens turnaround time)")
            : null;

    private static DashboardInsight ComplianceRisk(DashboardInsightInputs input)
    {
        var atRisk = input.Compliance
            .Where(rate => rate.Percent < input.ComplianceRiskThreshold)
            .OrderBy(rate => rate.Percent)
            .ToList();

        if (atRisk.Count == 0)
        {
            return new("compliance-risk", "info", "No critical compliance risk detected", null);
        }

        var lowest = atRisk[0];
        var more = atRisk.Count - 1;
        return new(
            "compliance-risk",
            "warning",
            $"{lowest.Label} below {Format(input.ComplianceRiskThreshold, "0.#")}% ({Format(lowest.Percent)}%)",
            more > 0 ? $"(and {more} more area{(more == 1 ? "" : "s")} below target)" : null);
    }

    private static string Format(double value, string format = "0.0") =>
        value.ToString(format, CultureInfo.InvariantCulture);
}
