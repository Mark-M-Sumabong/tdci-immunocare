using ImmunoCare.Application.Dashboard;

namespace ImmunoCare.UnitTests.Dashboard;

public sealed class DashboardInsightRulesTests
{
    private static readonly ComplianceRate[] HealthyCompliance =
    [
        new("peme", "PEME Completion", 96.2),
        new("certificate", "Medical Certificate Validity", 98.1),
    ];

    private static DashboardInsightInputs Inputs() => new(
        TotalCrew: 1248,
        ReadyPercent: 78.7,
        PreviousReadyPercent: 78.3,
        CrewNeedingAttention: 21,
        JoiningSoonDays: 30,
        PemeCompletedThisWeek: 28,
        PemeCompletedLastWeek: 25,
        StaleOpenRequests: 112,
        StaleAfterDays: 14,
        Compliance: HealthyCompliance,
        ComplianceRiskThreshold: 95);

    private static DashboardInsight Find(DashboardInsightInputs input, string id) =>
        Assert.Single(DashboardInsightRules.Build(input), insight => insight.Id == id);

    [Fact]
    public void Build_WithEverySignal_ReturnsFiveInsightsInOrder()
    {
        var ids = DashboardInsightRules.Build(Inputs()).Select(insight => insight.Id);

        Assert.Equal(["readiness", "action-needed", "peme-trend", "stale-requests", "compliance-risk"], ids);
    }

    [Fact]
    public void Build_WithoutCrew_SaysSoInsteadOfWarning()
    {
        var input = Inputs() with { TotalCrew = 0, ReadyPercent = 0, Compliance = [new("peme", "PEME Completion", 0)] };

        var insight = Assert.Single(DashboardInsightRules.Build(input));

        Assert.Equal(("no-crew", "info"), (insight.Id, insight.Kind));
        Assert.Equal("No crew registered yet", insight.Text);
    }

    [Fact]
    public void Readiness_Improving_IsPositiveWithPointChange()
    {
        var insight = Find(Inputs(), "readiness");

        Assert.Equal("positive", insight.Kind);
        Assert.Equal("Readiness at 78.7% (+0.4 pp)", insight.Text);
    }

    [Fact]
    public void Readiness_Falling_IsWarning()
    {
        var insight = Find(Inputs() with { PreviousReadyPercent = 80.0 }, "readiness");

        Assert.Equal("warning", insight.Kind);
        Assert.Equal("Readiness at 78.7% (−1.3 pp)", insight.Text);
    }

    [Fact]
    public void Readiness_WithoutHistory_ShowsLevelOnly()
    {
        var insight = Find(Inputs() with { PreviousReadyPercent = null }, "readiness");

        Assert.Equal("info", insight.Kind);
        Assert.Equal("Readiness at 78.7%", insight.Text);
    }

    [Fact]
    public void ActionNeeded_None_IsPositive()
    {
        var insight = Find(Inputs() with { CrewNeedingAttention = 0 }, "action-needed");

        Assert.Equal(("positive", "No one joining within 30 days needs attention"), (insight.Kind, insight.Text));
    }

    [Fact]
    public void ActionNeeded_CountsCrew()
    {
        var insight = Find(Inputs() with { CrewNeedingAttention = 1118 }, "action-needed");

        Assert.Equal(("warning", "1,118 crew need attention before joining"), (insight.Kind, insight.Text));
        Assert.Equal("(joining within 30 days, not ready, and nothing will finish in time)", insight.Detail);
    }

    [Theory]
    [InlineData(28, 25, "trend", "PEME completion trending up (+12% WoW)")]
    [InlineData(20, 25, "warning", "PEME completion trending down (−20% WoW)")]
    [InlineData(25, 25, "trend", "PEME completion steady (0% WoW)")]
    [InlineData(4, 0, "trend", "4 PEME completed this week")]
    public void PemeTrend_ComparesWeeks(int thisWeek, int lastWeek, string kind, string text)
    {
        var insight = Find(Inputs() with { PemeCompletedThisWeek = thisWeek, PemeCompletedLastWeek = lastWeek }, "peme-trend");

        Assert.Equal(kind, insight.Kind);
        Assert.Equal(text, insight.Text);
    }

    [Fact]
    public void PemeTrend_NoCompletions_IsOmitted() =>
        Assert.DoesNotContain(
            DashboardInsightRules.Build(Inputs() with { PemeCompletedThisWeek = 0, PemeCompletedLastWeek = 0 }),
            insight => insight.Id == "peme-trend");

    [Fact]
    public void StaleRequests_None_IsOmitted() =>
        Assert.DoesNotContain(
            DashboardInsightRules.Build(Inputs() with { StaleOpenRequests = 0 }),
            insight => insight.Id == "stale-requests");

    [Fact]
    public void ComplianceRisk_AllAboveThreshold_IsInfo()
    {
        var insight = Find(Inputs(), "compliance-risk");

        Assert.Equal("info", insight.Kind);
        Assert.Equal("No critical compliance risk detected", insight.Text);
    }

    [Fact]
    public void ComplianceRisk_NamesLowestAreaAndCountsTheRest()
    {
        ComplianceRate[] rates =
        [
            new("peme", "PEME Completion", 94.9),
            new("vaccination", "Vaccination / Immunization", 94.7),
            new("training", "Training Medical Fit", 97.4),
        ];

        var insight = Find(Inputs() with { Compliance = rates }, "compliance-risk");

        Assert.Equal("warning", insight.Kind);
        Assert.Equal("Vaccination / Immunization below 95% (94.7%)", insight.Text);
        Assert.Equal("(and 1 more area below target)", insight.Detail);
    }
}
