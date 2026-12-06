using ImmunoCare.Application.MedicalRequests;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleTestData;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Slot and day availability: hours, closures, capacity, the past, the joining date and time zones.</summary>
public sealed class ClinicAvailabilityTests
{
    [Fact]
    public void Slots_FollowTheDaysHours_WithTheLunchBreak()
    {
        var slots = ClinicAvailabilityCalculator.Slots(ClinicId, Calendar(), Monday, SlotBookings.None, ManilaNow);

        Assert.Equal(16, slots.Count);
        Assert.DoesNotContain(slots, s => s.StartTime is { Hour: 12 });
        Assert.All(slots, s => Assert.Equal(SlotStatus.Available, s.Status));
    }

    [Fact]
    public void Slots_AreEmpty_OnAClosedWeekday_AndOnAClosure()
    {
        Assert.Empty(ClinicAvailabilityCalculator.Slots(ClinicId, Calendar(), Sunday, SlotBookings.None, ManilaNow));
        Assert.Empty(ClinicAvailabilityCalculator.Slots(ClinicId, Calendar(), ClosureDay, SlotBookings.None, ManilaNow));
    }

    [Fact]
    public void Slots_AreFull_OnceBookingsReachTheCapacity()
    {
        var nine = new TimeOnly(9, 0);
        var ten = new TimeOnly(10, 0);
        var bookings = Bookings((Monday, nine, 2), (Monday, ten, 1));

        var slots = ClinicAvailabilityCalculator.Slots(ClinicId, Calendar(), Monday, bookings, ManilaNow);

        Assert.Equal(SlotStatus.Full, slots.Single(s => s.StartTime == nine).Status);
        Assert.Equal(SlotStatus.Available, slots.Single(s => s.StartTime == ten).Status);
    }

    [Fact]
    public void Slots_OnlyCountTheirOwnClinicsBookings()
    {
        var nine = new TimeOnly(9, 0);
        var otherClinic = new SlotBookings(new Dictionary<(int, DateOnly, TimeOnly), int> { [(ClinicId + 1, Monday, nine)] = 5 });

        var slots = ClinicAvailabilityCalculator.Slots(ClinicId, Calendar(), Monday, otherClinic, ManilaNow);

        Assert.Equal(SlotStatus.Available, slots.Single(s => s.StartTime == nine).Status);
    }

    [Fact]
    public void Slots_ThatHaveStartedToday_ArePast()
    {
        var slots = ClinicAvailabilityCalculator.Slots(ClinicId, Calendar(), Friday, SlotBookings.None, ManilaNow);

        // It is 09:10 in Manila: 08:00, 08:30 and 09:00 have started.
        Assert.Equal(3, slots.Count(s => s.Status == SlotStatus.Past));
        Assert.Equal(SlotStatus.Available, slots.Single(s => s.StartTime == new TimeOnly(9, 30)).Status);
    }

    [Fact]
    public void Now_IsReadOnTheClinicsClock()
    {
        var manila = LocalNow.In(Manila, Now);
        var utc = LocalNow.In("UTC", Now);

        Assert.Equal(new LocalNow(Friday, new TimeOnly(9, 10)), manila);
        Assert.Equal(new LocalNow(Friday, new TimeOnly(1, 10)), utc);

        // The same instant: 08:00 has passed in Manila but not at a clinic on UTC.
        var eight = new TimeOnly(8, 0);
        Assert.Equal(SlotStatus.Past, ClinicAvailabilityCalculator.StatusOf(ClinicId, Calendar(), Friday, eight, SlotBookings.None, manila));
        Assert.Equal(SlotStatus.Available, ClinicAvailabilityCalculator.StatusOf(ClinicId, Calendar("UTC"), Friday, eight, SlotBookings.None, utc));
    }

    [Fact]
    public void Today_DependsOnTheClinicsZone_AroundMidnight()
    {
        // 16:00 UTC on Thursday is already midnight on Friday in Manila; at a UTC clinic, 16:30 is still to come.
        var instant = new DateTimeOffset(2026, 2, 19, 16, 0, 0, TimeSpan.Zero);
        var thursday = new DateOnly(2026, 2, 19);

        Assert.Equal(DayStatus.Past, ClinicAvailabilityCalculator.StatusOf(ClinicId, Calendar(), thursday, SlotBookings.None, LocalNow.In(Manila, instant), null));
        Assert.Equal(DayStatus.Available, ClinicAvailabilityCalculator.StatusOf(ClinicId, Calendar("UTC"), thursday, SlotBookings.None, LocalNow.In("UTC", instant), null));
    }

    [Fact]
    public void Month_GivesEveryDayItsStatus()
    {
        var firstOfMonth = new DateOnly(2026, 2, 1);
        var joining = new DateOnly(2026, 2, 26);
        var saturdayFull = Enumerable.Range(0, 8)
            .Select(i => (Saturday, new TimeOnly(8, 0).AddMinutes(30 * i), 2))
            .ToArray();

        var days = ClinicAvailabilityCalculator.Month(ClinicId, Calendar(), firstOfMonth, Bookings(saturdayFull), ManilaNow, joining)
            .ToDictionary(d => d.Date, d => d.Status);

        Assert.Equal(28, days.Count);
        Assert.Equal(DayStatus.Past, days[new DateOnly(2026, 2, 19)]);
        Assert.Equal(DayStatus.Available, days[Friday]);
        Assert.Equal(DayStatus.Full, days[Saturday]);
        Assert.Equal(DayStatus.Closed, days[Sunday]);
        Assert.Equal(DayStatus.Available, days[Monday]);
        Assert.Equal(DayStatus.Closed, days[ClosureDay]);
        Assert.Equal(DayStatus.Available, days[joining]);
        Assert.Equal(DayStatus.Unavailable, days[new DateOnly(2026, 2, 27)]);
    }

    [Fact]
    public void Today_IsFull_WhenEveryRemainingSlotIsTaken()
    {
        // From 09:30 on, every slot of today is booked; the earlier ones have passed.
        var remaining = ClinicAvailabilityCalculator.Slots(ClinicId, Calendar(), Friday, SlotBookings.None, ManilaNow)
            .Where(s => s.Status == SlotStatus.Available)
            .Select(s => (Friday, s.StartTime, 2))
            .ToArray();

        Assert.Equal(DayStatus.Full, ClinicAvailabilityCalculator.StatusOf(ClinicId, Calendar(), Friday, Bookings(remaining), ManilaNow, null));
    }

    [Theory]
    [InlineData(SlotStatus.Available, "available")]
    [InlineData(SlotStatus.Full, "full")]
    [InlineData(SlotStatus.Past, "past")]
    public void SlotStatus_HasTheContractsName(SlotStatus status, string name) =>
        Assert.Equal(name, ClinicAvailabilityCalculator.Name(status));

    [Fact]
    public void DayStatus_HasTheContractsNames() =>
        Assert.Equal(
            ["available", "full", "closed", "past", "unavailable"],
            Enum.GetValues<DayStatus>().Select(ClinicAvailabilityCalculator.Name));
}
