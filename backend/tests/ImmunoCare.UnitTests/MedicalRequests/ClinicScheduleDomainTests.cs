using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>Step 3's guarantees in the domain: slot generation, what a clinic can deliver, and the request's invariants.</summary>
public sealed class ClinicScheduleDomainTests
{
    private static readonly TimeOnly Eight = new(8, 0);
    private static readonly TimeOnly Noon = new(12, 0);

    private static MedicalRequest Draft() =>
        MedicalRequest.CreateDraft("MR-2026-000123", MedicalRequestDraftTests.Details(), MedicalRequestDraftTests.Today);

    private static ClinicScheduleDetails Details(
        int? clinicId = 7,
        DateOnly? date = null,
        TimeOnly? time = null,
        string? timeZoneId = "Asia/Manila",
        bool acknowledged = false) =>
        new(clinicId, date ?? new DateOnly(2026, 2, 23), time ?? new TimeOnly(9, 0), timeZoneId, acknowledged);

    [Fact]
    public void StartTimes_CutsTheDayIntoSlots()
    {
        var starts = ClinicSlots.StartTimes([new OpeningInterval(Eight, Noon)], 30);

        Assert.Equal(8, starts.Count);
        Assert.Equal(Eight, starts[0]);
        Assert.Equal(new TimeOnly(11, 30), starts[^1]);
    }

    [Fact]
    public void StartTimes_SkipsTheLunchBreak()
    {
        var starts = ClinicSlots.StartTimes([new OpeningInterval(new(13, 0), new(14, 0)), new OpeningInterval(Eight, new(9, 0))], 30);

        Assert.Equal([Eight, new TimeOnly(8, 30), new TimeOnly(13, 0), new TimeOnly(13, 30)], starts);
    }

    [Fact]
    public void StartTimes_LeavesOutASlotThatWouldEndAfterClosing()
    {
        var starts = ClinicSlots.StartTimes([new OpeningInterval(Eight, new(9, 45))], 30);

        Assert.Equal([Eight, new TimeOnly(8, 30), new TimeOnly(9, 0)], starts);
    }

    [Fact]
    public void StartTimes_ReachesTheEndOfTheDay()
    {
        var starts = ClinicSlots.StartTimes([new OpeningInterval(new(23, 0), TimeOnly.MaxValue)], 30);

        // 23:30 would end at midnight, after the day ends.
        Assert.Equal([new TimeOnly(23, 0)], starts);
    }

    [Theory]
    [InlineData(9)]
    [InlineData(241)]
    public void StartTimes_RefusesAnUnsupportedSlotLength(int minutes) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ClinicSlots.StartTimes([new OpeningInterval(Eight, Noon)], minutes));

    [Fact]
    public void StartTimes_RefusesOverlappingIntervals() =>
        Assert.Throws<ArgumentException>(() =>
            ClinicSlots.StartTimes([new OpeningInterval(Eight, Noon), new OpeningInterval(new(11, 0), new(13, 0))], 30));

    [Fact]
    public void AreValid_AllowsTouchingIntervals_AndRefusesBackwardsOnes()
    {
        Assert.True(ClinicSlots.AreValid([new OpeningInterval(Eight, Noon), new OpeningInterval(Noon, new(13, 0))]));
        Assert.False(ClinicSlots.AreValid([new OpeningInterval(Noon, Eight)]));
        Assert.False(ClinicSlots.AreValid([new OpeningInterval(Eight, Eight)]));
    }

    [Fact]
    public void OffersAll_NeedsEverySelectedService()
    {
        Assert.True(Clinic.OffersAll([1, 4, 5], [1, 4]));
        Assert.False(Clinic.OffersAll([1], [1, 4]));
        Assert.False(Clinic.OffersAll([1, 4], []));
    }

    [Fact]
    public void UpdateClinicSchedule_SetsEveryValue()
    {
        var request = Draft();

        request.UpdateClinicSchedule(Details(acknowledged: true));

        Assert.Equal(7, request.ClinicId);
        Assert.Equal(new DateOnly(2026, 2, 23), request.AppointmentDate);
        Assert.Equal(new TimeOnly(9, 0), request.AppointmentStartTime);
        Assert.Equal("Asia/Manila", request.AppointmentTimeZoneId);
        Assert.True(request.ScheduleWarningsAcknowledged);
    }

    [Fact]
    public void UpdateClinicSchedule_AllowsAClinicWithoutAnAppointment_AndKeepsNoZoneOrAcknowledgement()
    {
        var request = Draft();

        request.UpdateClinicSchedule(new ClinicScheduleDetails(7, null, null, "Asia/Manila", true));

        Assert.Equal(7, request.ClinicId);
        Assert.Null(request.AppointmentDate);
        Assert.Null(request.AppointmentTimeZoneId);
        Assert.False(request.ScheduleWarningsAcknowledged);
    }

    [Fact]
    public void UpdateClinicSchedule_ClearsEverything()
    {
        var request = Draft();
        request.UpdateClinicSchedule(Details(acknowledged: true));

        request.UpdateClinicSchedule(new ClinicScheduleDetails(null, null, null, null, false));

        Assert.Null(request.ClinicId);
        Assert.Null(request.AppointmentDate);
        Assert.Null(request.AppointmentStartTime);
        Assert.Null(request.AppointmentTimeZoneId);
        Assert.False(request.ScheduleWarningsAcknowledged);
    }

    [Fact]
    public void UpdateClinicSchedule_NeedsBothADateAndATime()
    {
        var request = Draft();

        Assert.Throws<ArgumentException>(() => request.UpdateClinicSchedule(new ClinicScheduleDetails(7, new DateOnly(2026, 2, 23), null, "Asia/Manila", false)));
        Assert.Throws<ArgumentException>(() => request.UpdateClinicSchedule(new ClinicScheduleDetails(7, null, new TimeOnly(9, 0), "Asia/Manila", false)));
    }

    [Fact]
    public void UpdateClinicSchedule_NeedsAClinicAndAZoneForAnAppointment()
    {
        var request = Draft();

        Assert.Throws<ArgumentException>(() => request.UpdateClinicSchedule(Details(clinicId: null)));
        Assert.Throws<ArgumentException>(() => request.UpdateClinicSchedule(Details(timeZoneId: " ")));
    }

    [Fact]
    public void UpdateClinicSchedule_RefusesAnInvalidReference() =>
        Assert.Throws<ArgumentException>(() => Draft().UpdateClinicSchedule(Details(clinicId: 0)));

    [Fact]
    public void UpdateClinicSchedule_OnlyChangesDrafts()
    {
        var request = Draft();
        request.Stage = MedicalRequestStage.PendingApproval;

        Assert.Throws<InvalidOperationException>(() => request.UpdateClinicSchedule(Details()));
    }
}
