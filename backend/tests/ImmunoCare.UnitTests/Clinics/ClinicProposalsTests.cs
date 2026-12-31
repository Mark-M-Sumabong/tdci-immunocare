using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;

namespace ImmunoCare.UnitTests.Clinics;

/// <summary>A clinic as it would be after a change (clinic-management.md, section 3.3).</summary>
public sealed class ClinicProposalsTests
{
    private static readonly DateOnly Today = new(2031, 6, 16);

    private static readonly ClinicFacts Clinic = new(5, "Harbor", "Cebu", true, true, [1, 2], new ClinicCalendarFacts(
        "Asia/Manila", 60, 1,
        new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>> { [DayOfWeek.Monday] = [new(new(9, 0), new(11, 0))] },
        new HashSet<DateOnly> { Today.AddDays(1) }));

    [Fact]
    public void AWeek_IsReadPerDay_InOrder()
    {
        var errors = new FieldErrors();

        var after = ClinicProposals.WithSchedule(Clinic, [new("Friday", "13:00", "17:00"), new(" friday ", "08:00", "12:00")], 30, 2, errors);

        Assert.True(errors.IsEmpty);
        var day = Assert.Single(after.Calendar.Hours);
        Assert.Equal(DayOfWeek.Friday, day.Key);
        Assert.Equal([new OpeningInterval(new(8, 0), new(12, 0)), new OpeningInterval(new(13, 0), new(17, 0))], day.Value);
        Assert.Equal((30, 2, "Asia/Manila"), (after.Calendar.SlotLengthMinutes, after.Calendar.CapacityPerSlot, after.Calendar.TimeZoneId));
        Assert.Equal(Clinic.Calendar.Closures, after.Calendar.Closures);
    }

    [Theory]
    [InlineData("holiday", "08:00", "12:00")]
    [InlineData("1", "08:00", "12:00")]
    [InlineData(null, "08:00", "12:00")]
    [InlineData("monday", "8am", "12:00")]
    [InlineData("monday", "08:00", null)]
    [InlineData("monday", "12:00", "08:00")]
    public void AWrongPeriod_IsRefused(string? day, string? opens, string? closes)
    {
        var errors = new FieldErrors();
        ClinicProposals.WithSchedule(Clinic, [new(day, opens, closes)], 60, 1, errors);
        Assert.Equal([ClinicFields.Hours], errors.ToDictionary().Keys);
    }

    [Fact]
    public void LeavingOutThePartsOfASchedule_IsRefused_ButNoHoursAreAllowed()
    {
        var errors = new FieldErrors();
        ClinicProposals.WithSchedule(Clinic, null, null, null, errors);
        Assert.Equal([ClinicFields.Hours, ClinicFields.SlotLengthMinutes, ClinicFields.CapacityPerSlot], errors.ToDictionary().Keys);

        errors = new FieldErrors();
        Assert.Empty(ClinicProposals.WithSchedule(Clinic, [], 60, 1, errors).Calendar.Hours);
        Assert.True(errors.IsEmpty);
    }

    [Fact]
    public void AServiceNoLongerActive_MayStay_ButNotBeAdded()
    {
        var errors = new FieldErrors();
        Assert.Equal([2, 3], ClinicProposals.WithServices(Clinic, [2, 3, 3], new HashSet<int> { 1, 3 }, errors).ServiceTypeIds.Order());
        Assert.True(errors.IsEmpty);

        ClinicProposals.WithServices(Clinic, [4], new HashSet<int> { 1, 3 }, errors);
        Assert.True(errors.Has(ClinicFields.ServiceTypeIds));
    }

    [Fact]
    public void AClosure_AddsOnlyTheDaysThatWereOpen()
    {
        var errors = new FieldErrors();
        var (after, added) = ClinicProposals.WithClosure(Clinic, Today, Today.AddDays(2), Today, errors);

        Assert.True(errors.IsEmpty);
        Assert.Equal([Today, Today.AddDays(2)], added);
        Assert.Equal(3, after.Calendar.Closures.Count);
        Assert.Single(Clinic.Calendar.Closures);

        // One day when the last is left out, and nothing to do when it is closed.
        ClinicProposals.WithClosure(Clinic, Today.AddDays(1), null, Today, errors);
        Assert.Equal([ClinicScheduleRules.AlreadyClosed], errors.ToDictionary()[ClinicFields.From]);
    }
}
