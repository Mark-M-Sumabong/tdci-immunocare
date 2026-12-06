using ImmunoCare.Application.MedicalRequests;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The schedule warnings: the package's turnaround against the target date, and closeness to joining.</summary>
public sealed class ScheduleWarningsTests
{
    private static readonly DateOnly Monday = new(2026, 2, 23);
    private static readonly DateOnly Tuesday = new(2026, 2, 24);
    private static readonly DateOnly Friday = new(2026, 2, 27);

    [Theory]
    [InlineData("2026-02-20", 1, "2026-02-23")] // Friday + 1 is Monday
    [InlineData("2026-02-19", 4, "2026-02-25")] // Thursday + 4 skips the weekend
    [InlineData("2026-02-21", 1, "2026-02-23")] // from a Saturday, Monday is the first working day
    [InlineData("2026-02-23", 0, "2026-02-23")]
    [InlineData("2026-02-23", 10, "2026-03-09")]
    public void AddWorkingDays_SkipsWeekends(string start, int days, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), ScheduleWarnings.AddWorkingDays(DateOnly.Parse(start), days));

    [Fact]
    public void Turnaround_EndingOnTheTarget_IsFine() =>
        // Monday + 4 working days = Friday, the target.
        Assert.Empty(ScheduleWarnings.For(Monday, new ScheduleWarningFacts(Friday, 4, null), 3));

    [Fact]
    public void Turnaround_EndingAfterTheTarget_IsWarned()
    {
        var warning = Assert.Single(ScheduleWarnings.For(Tuesday, new ScheduleWarningFacts(Friday, 4, null), 3));

        Assert.Equal(ScheduleWarnings.TurnaroundAfterTarget, warning.Code);
        Assert.Equal(new DateOnly(2026, 3, 2), warning.Date);
        Assert.Equal(
            "With a typical turnaround of 4 working days, results are expected on Mar 2, 2026, after the target completion date (Feb 27, 2026).",
            warning.Message);
    }

    [Fact]
    public void Turnaround_IsNotWarned_WithoutAFigure() =>
        Assert.Empty(ScheduleWarnings.For(Friday, new ScheduleWarningFacts(Monday, null, null), 3));

    [Theory]
    [InlineData(0, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(10, false)]
    public void CloseToJoining_IsWarned_BelowTheMinimum(int daysBefore, bool warned)
    {
        var joining = Monday.AddDays(daysBefore);

        var warnings = ScheduleWarnings.For(Monday, new ScheduleWarningFacts(new DateOnly(2026, 12, 31), null, joining), 3);

        Assert.Equal(warned, warnings.Any(w => w.Code == ScheduleWarnings.CloseToJoining));
    }

    [Fact]
    public void CloseToJoining_UsesTheConfiguredMinimum()
    {
        var facts = new ScheduleWarningFacts(new DateOnly(2026, 12, 31), null, Monday.AddDays(4));

        Assert.Empty(ScheduleWarnings.For(Monday, facts, 3));
        var warning = Assert.Single(ScheduleWarnings.For(Monday, facts, 5));
        Assert.Equal("The appointment is less than 5 days before the joining date (Feb 27, 2026).", warning.Message);
        Assert.Equal(Monday.AddDays(4), warning.Date);
    }

    [Fact]
    public void AnAppointmentAfterJoining_IsNotAWarning() =>
        // The validator refuses it as an error instead.
        Assert.Empty(ScheduleWarnings.For(Friday, new ScheduleWarningFacts(new DateOnly(2026, 12, 31), null, Monday), 3));

    [Fact]
    public void BothWarnings_ComeInAFixedOrder()
    {
        var warnings = ScheduleWarnings.For(Tuesday, new ScheduleWarningFacts(Friday, 4, Tuesday.AddDays(1)), 3);

        Assert.Equal([ScheduleWarnings.TurnaroundAfterTarget, ScheduleWarnings.CloseToJoining], warnings.Select(w => w.Code));
    }

    [Fact]
    public void Settings_DefaultToThreeDays() => Assert.Equal(3, new ClinicScheduleSettings().MinDaysBeforeJoining);
}
