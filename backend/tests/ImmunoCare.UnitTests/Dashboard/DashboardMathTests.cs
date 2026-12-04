using ImmunoCare.Application.Dashboard;

namespace ImmunoCare.UnitTests.Dashboard;

public sealed class DashboardMathTests
{
    [Theory]
    [InlineData(982, 1248, 78.7)]
    [InlineData(1, 3, 33.3)]
    [InlineData(5, 5, 100.0)]
    [InlineData(0, 0, 0.0)]
    public void Percent_RoundsToOneDecimal(int part, int whole, double expected) =>
        Assert.Equal(expected, DashboardMath.Percent(part, whole));

    [Fact]
    public void Round1_RoundsHalvesAwayFromZero() =>
        Assert.Equal(78.7, DashboardMath.Round1(78.65));

    [Theory]
    [InlineData(1248, 1209.0, 3.2)]
    [InlineData(4.2, 5.1, -17.6)]
    public void ChangePercent_IsRelativeChange(double current, double previous, double expected) =>
        Assert.Equal(expected, DashboardMath.ChangePercent(current, previous));

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    public void ChangePercent_WithoutPrevious_IsNull(double? previous) =>
        Assert.Null(DashboardMath.ChangePercent(10, previous));

    [Theory]
    [InlineData(3.8, "+3.8")]
    [InlineData(-1.26, "−1.3")]
    [InlineData(0.0, "0.0")]
    [InlineData(-0.01, "0.0")]
    public void Signed_UsesPlusAndTrueMinus(double value, string expected) =>
        Assert.Equal(expected, DashboardMath.Signed(value));
}
