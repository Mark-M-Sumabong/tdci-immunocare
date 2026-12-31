using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleTestData;

namespace ImmunoCare.UnitTests.Clinics;

/// <summary>What a change of a clinic's calendar does to its appointments (clinic-management.md, section 3.3).</summary>
public sealed class ClinicImpactTests
{
    private static readonly TimeOnly Nine = new(9, 0);

    private static ClinicAppointment At(int id, DateOnly date, TimeOnly time, MedicalRequestStage stage = MedicalRequestStage.Scheduled, params int[] services) =>
        new(id, stage, date, time, Manila, services.Length == 0 ? [Peme] : services);

    private static ClinicFacts Closing(params DateOnly[] days) =>
        Clinic(calendar: Calendar() with { Closures = Calendar().Closures.Concat(days).ToHashSet() });

    [Fact]
    public void ClosingADay_AffectsItsUpcomingAppointments_AndNoOther()
    {
        ClinicAppointment[] appointments =
        [
            At(4, Monday, new TimeOnly(13, 0), MedicalRequestStage.PendingApproval),
            At(1, Monday, Nine),
            At(2, Tuesday, Nine),
            At(3, Monday, Nine, MedicalRequestStage.Approved),
            // Their examination has begun or is over, or the request ended.
            At(5, Monday, Nine, MedicalRequestStage.InProgress),
            At(6, Monday, Nine, MedicalRequestStage.Completed),
            At(7, Monday, Nine, MedicalRequestStage.Cancelled),
        ];

        var impact = ClinicImpact.Of(Clinic(), Closing(Monday), appointments, Now);

        Assert.Equal([1, 3, 4], impact.Affected.Select(a => a.RequestId));
        Assert.Equal(AppointmentMisfit.Closed, ClinicImpact.MisfitOf(appointments[1], Closing(Monday)));
        Assert.Equal(0, impact.OverbookedSlots);
    }

    [Fact]
    public void TodaysAppointment_CountsUntilItStarts_OnTheClinicsClock()
    {
        // It is 09:10 in Manila.
        var impact = ClinicImpact.Of(Clinic(), Closing(Friday), [At(1, Friday, Nine), At(2, Friday, new TimeOnly(9, 30))], Now);

        Assert.Equal([2], impact.Affected.Select(a => a.RequestId));
    }

    [Fact]
    public void AnotherSlotLength_AffectsWhatIsntOnASlotAnyMore()
    {
        var hourly = Clinic(calendar: Calendar() with { SlotLengthMinutes = 60 });
        var half = At(2, Monday, new TimeOnly(9, 30));

        var impact = ClinicImpact.Of(Clinic(), hourly, [At(1, Monday, Nine), half], Now);

        Assert.Equal([2], impact.Affected.Select(a => a.RequestId));
        Assert.Equal(AppointmentMisfit.NotASlot, ClinicImpact.MisfitOf(half, hourly));
    }

    [Fact]
    public void ARemovedService_AffectsTheRequestsThatNeedIt()
    {
        var after = Clinic(services: [Vaccination]);

        var impact = ClinicImpact.Of(Clinic(), after, [At(1, Monday, Nine), At(2, Monday, Nine, services: Vaccination)], Now);

        Assert.Equal([1], impact.Affected.Select(a => a.RequestId));
        Assert.Equal(AppointmentMisfit.ServiceNotOffered, ClinicImpact.MisfitOf(impact.Affected[0], after));
    }

    [Fact]
    public void WhatDidntFitBefore_IsntAskedAboutAgain_ButStaysInTheAttention()
    {
        var onTheClosure = At(1, ClosureDay, Nine);

        Assert.Empty(ClinicImpact.Of(Clinic(), Closing(Monday), [onTheClosure], Now).Affected);
        Assert.Equal([1], ClinicImpact.Misfits(Clinic(), [onTheClosure, At(2, Monday, Nine)], Now).Select(a => a.RequestId));
    }

    [Fact]
    public void ALowerCapacity_CountsTheSlotsThatBecomeOverbooked()
    {
        ClinicAppointment[] appointments =
        [
            At(1, Monday, Nine), At(2, Monday, Nine),
            At(3, Tuesday, Nine),
            // Overbooked before already.
            At(4, Tuesday, new TimeOnly(10, 0)), At(5, Tuesday, new TimeOnly(10, 0)), At(6, Tuesday, new TimeOnly(10, 0)),
        ];

        var impact = ClinicImpact.Of(Clinic(), Clinic(calendar: Calendar(capacity: 1)), appointments, Now);

        Assert.Empty(impact.Affected);
        Assert.Equal(1, impact.OverbookedSlots);
    }

    [Fact]
    public void TheTimeZone_CantChangeWhileAnAppointmentIsToCome()
    {
        Assert.False(ClinicImpact.MayChangeTimeZone([At(1, Monday, Nine)], Now));
        Assert.True(ClinicImpact.MayChangeTimeZone([At(1, Friday, Nine), At(2, Monday, Nine, MedicalRequestStage.Cancelled)], Now));
    }

    [Fact]
    public void ASchedule_NeedsPeriodsThatHoldASlot()
    {
        static FieldErrors Check(int slot, int capacity, params OpeningInterval[] periods)
        {
            var errors = new FieldErrors();
            ClinicScheduleRules.CheckSchedule(new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>> { [DayOfWeek.Monday] = periods }, slot, capacity, errors);
            return errors;
        }

        var morning = new OpeningInterval(new(8, 0), new(12, 0));
        Assert.True(Check(30, 4, morning, new(new(12, 0), new(17, 0))).IsEmpty);
        Assert.True(Check(30, 4).IsEmpty);
        Assert.True(Check(9, 4, morning).Has(ClinicFields.SlotLengthMinutes));
        Assert.True(Check(30, 0, morning).Has(ClinicFields.CapacityPerSlot));
        Assert.True(Check(30, 101, morning).Has(ClinicFields.CapacityPerSlot));
        Assert.Equal([ClinicScheduleRules.Overlapping(DayOfWeek.Monday)], Check(30, 4, morning, new(new(11, 0), new(13, 0))).ToDictionary()[ClinicFields.Hours]);
        Assert.Equal([ClinicScheduleRules.ShorterThanASlot(DayOfWeek.Monday)], Check(30, 4, new OpeningInterval(new(8, 0), new(8, 20))).ToDictionary()[ClinicFields.Hours]);
        Assert.Equal(
            [ClinicScheduleRules.TooManyPeriods(DayOfWeek.Monday)],
            Check(30, 4, [.. Enumerable.Range(8, 5).Select(h => new OpeningInterval(new(h, 0), new(h, 30)))]).ToDictionary()[ClinicFields.Hours]);
    }

    [Fact]
    public void AClosure_CoversUpToSixtyDays_AndKeepsDaysThatAreClosed()
    {
        static FieldErrors Check(DateOnly from, DateOnly to)
        {
            var errors = new FieldErrors();
            ClinicScheduleRules.CheckClosure(from, to, Friday, errors);
            return errors;
        }

        Assert.True(Check(Friday, Friday).IsEmpty);
        Assert.True(Check(Friday, Friday.AddDays(59)).IsEmpty);
        Assert.True(Check(Friday, Friday.AddDays(60)).Has(ClinicFields.To));
        Assert.True(Check(Friday.AddDays(-1), Friday).Has(ClinicFields.From));
        Assert.True(Check(Monday, Friday).Has(ClinicFields.To));
        Assert.True(Check(Friday.AddYears(3), Friday.AddYears(3)).Has(ClinicFields.To));
        Assert.Equal([Tuesday, ClosureDay.AddDays(1)], ClinicScheduleRules.NewClosureDays(Tuesday, ClosureDay.AddDays(1), Calendar().Closures));
    }

    [Theory]
    [InlineData("Asia/Manila", true)]
    [InlineData("Europe/Athens", true)]
    [InlineData("Singapore Standard Time", false)]
    [InlineData("Asia/Nowhere", false)]
    [InlineData("", false)]
    public void ATimeZone_IsAnIanaName(string id, bool valid)
    {
        var errors = new FieldErrors();
        ClinicScheduleRules.CheckTimeZone(id, errors);
        Assert.Equal(valid, errors.IsEmpty);
    }
}
