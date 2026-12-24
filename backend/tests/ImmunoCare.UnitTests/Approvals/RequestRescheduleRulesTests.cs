using System.Text.Json;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>A reschedule request's payload and impact check (medical-request-actions.md, Part 2, decisions 7 to 9).</summary>
public sealed class RequestRescheduleRulesTests
{
    private const int OwnClinic = 5;
    private const int OtherClinic = 6;

    /// <summary>Monday 28 December 2026, 09:00 in Manila; Friday 1 January is a holiday.</summary>
    private static readonly DateTimeOffset Now = new(2026, 12, 28, 9, 0, 0, TimeSpan.FromHours(8));
    private static readonly WorkingCalendar Calendar = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), [new DateOnly(2027, 1, 1)]);
    private static readonly OpeningInterval[] Day = [new(new(8, 0), new(12, 0))];

    private static ClinicFacts Clinic(int id) => new(
        id, $"Clinic {id}", "Pasay City", true, true, [1],
        new ClinicCalendarFacts(
            "Asia/Manila", 30, 2,
            Enum.GetValues<DayOfWeek>().Where(d => d != DayOfWeek.Sunday).ToDictionary(d => d, IReadOnlyList<OpeningInterval> (_) => Day),
            new HashSet<DateOnly> { new(2027, 1, 1) }));

    private static ReschedulableRequest Request(
        MedicalRequestStage stage = MedicalRequestStage.Scheduled, DateOnly? joining = null, int count = 0, bool confirmed = true, int? slaTarget = 5, bool appointment = true) => new(
        new SchedulingState(
            100, stage, 7, 1, 458, OwnClinic, appointment ? new DateOnly(2026, 12, 29) : null, appointment ? new TimeOnly(9, 0) : null,
            appointment ? "Asia/Manila" : null, confirmed && stage == MedicalRequestStage.Scheduled, count, 3, [1], joining),
        "Clinic 5", 1, slaTarget, Now.AddDays(-4), Now.AddDays(-5),
        [
            new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Now.AddDays(-4)),
            new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, Now.AddHours(-1)),
            .. stage == MedicalRequestStage.Scheduled ? [new StatusChangeView(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, Now.AddMinutes(-30))] : Array.Empty<StatusChangeView>(),
        ],
        null);

    private static Dictionary<string, ImpactCheckView> Check(
        ReschedulableRequest request, DateOnly date, string time = "09:00", int clinicId = OwnClinic, int bookings = 0, IReadOnlyList<StepMedian>? medians = null) =>
        RescheduleRules.Evaluate(new RescheduleImpactFacts(
            request, new AppointmentSlot(clinicId, date, TimeOnly.Parse(time)), Clinic(clinicId), bookings, Calendar, medians ?? [],
            SlaPerformanceSettings.Default, new SchedulingSettings(), Now)).ToDictionary(c => c.Key);

    [Fact]
    public void AGoodSlot_PassesEveryCheck_InTheirOrder()
    {
        var checks = Check(Request(), new DateOnly(2026, 12, 30));

        Assert.Equal(["notice", "slot-available", "joining-date", "sla-impact", "reschedule-count", "clinic-change"], checks.Keys);
        Assert.All(checks.Values, c => Assert.Equal(ImpactStatus.Pass, c.Status));
        Assert.True(RescheduleRules.CanSubmit(checks.Values));
    }

    [Theory]
    [InlineData("2026-12-28", ImpactStatus.Fail)]
    [InlineData("2026-12-29", ImpactStatus.Pass)]
    public void Notice_IsOneWorkingDayAfterToday(string date, ImpactStatus expected)
    {
        var check = Check(Request(), DateOnly.Parse(date))["notice"];

        Assert.Equal((expected, "1", "2026-12-29"), (check.Status, check.Params["days"], check.Params["earliest"]));
    }

    [Fact]
    public void Notice_SkipsWeekendsAndHolidays()
    {
        // From Thursday 31 December the next working day is Monday 4 January.
        var thursday = new DateTimeOffset(2026, 12, 31, 9, 0, 0, TimeSpan.FromHours(8));

        Assert.Equal(new DateOnly(2027, 1, 4), RescheduleRules.EarliestDate(Calendar, new SchedulingSettings(), thursday));
    }

    [Theory]
    [InlineData("2026-12-30", "09:00", 2, "full")]
    [InlineData("2027-01-01", "09:00", 0, "closed")]
    [InlineData("2027-01-03", "09:00", 0, "closed")]
    [InlineData("2026-12-28", "08:00", 0, "past")]
    [InlineData("2026-12-21", "09:00", 0, "past")]
    [InlineData("2026-12-30", "09:10", 0, "not-a-slot")]
    public void SlotAvailable_FailsWithWhy(string date, string time, int bookings, string reason)
    {
        var check = Check(Request(), DateOnly.Parse(date), time, bookings: bookings)["slot-available"];

        Assert.Equal((ImpactStatus.Fail, reason), (check.Status, check.Params["reason"]));
    }

    [Theory]
    [InlineData("2027-01-08", ImpactStatus.Fail)]
    [InlineData("2027-01-07", ImpactStatus.Warn)]
    [InlineData("2027-01-05", ImpactStatus.Warn)]
    [InlineData("2027-01-04", ImpactStatus.Pass)]
    public void JoiningDate_FailsAfterIt_AndWarnsWithinTwoWorkingDays(string date, ImpactStatus expected)
    {
        var checks = Check(Request(joining: new DateOnly(2027, 1, 7)), DateOnly.Parse(date));

        Assert.Equal((expected, "2027-01-07"), (checks["joining-date"].Status, checks["joining-date"].Params["joining"]));

        // Its own line: a free slot after the joining date still reads as free.
        Assert.Equal(ImpactStatus.Pass, checks["slot-available"].Status);
    }

    [Fact]
    public void SlaImpact_WarnsOnceTheStepsAfterTheExaminationEndPastTheDueDate()
    {
        // Approved on 28 December with 5 working days: due 5 January, New Year's Day not counted.
        var early = Check(Request(), new DateOnly(2027, 1, 4))["sla-impact"];
        Assert.Equal((ImpactStatus.Pass, "2027-01-05", "2027-01-05"), (early.Status, early.Params["projected"], early.Params["due"]));

        var late = Check(Request(), new DateOnly(2027, 1, 5))["sla-impact"];
        Assert.Equal((ImpactStatus.Warn, "2027-01-06"), (late.Status, late.Params["projected"]));

        // The company's own median replaces the results step's target once it has enough samples.
        Assert.Equal(ImpactStatus.Warn, Check(Request(), new DateOnly(2027, 1, 4), medians: [new("results-clearance", 2m, 10)])["sla-impact"].Status);
        Assert.Equal(ImpactStatus.Pass, Check(Request(), new DateOnly(2027, 1, 4), medians: [new("results-clearance", 2m, 9)])["sla-impact"].Status);
        Assert.True(RescheduleRules.CanSubmit([late]));
    }

    [Theory]
    [InlineData(0, ImpactStatus.Pass)]
    [InlineData(1, ImpactStatus.Warn)]
    [InlineData(2, ImpactStatus.Warn)]
    [InlineData(3, ImpactStatus.Fail)]
    public void RescheduleCount_WarnsFromTheSecond_AndFailsAtTheLimit(int done, ImpactStatus expected)
    {
        var check = Check(Request(count: done), new DateOnly(2026, 12, 30))["reschedule-count"];

        Assert.Equal((expected, done.ToString(), "3"), (check.Status, check.Params["count"], check.Params["max"]));
    }

    [Fact]
    public void AnotherClinic_Warns() =>
        Assert.Equal(ImpactStatus.Warn, Check(Request(), new DateOnly(2026, 12, 30), clinicId: OtherClinic)["clinic-change"].Status);

    [Theory]
    [InlineData(SlotCheck.Ok, null)]
    [InlineData(SlotCheck.Full, "slot-taken")]
    [InlineData(SlotCheck.Closed, "slot-taken")]
    [InlineData(SlotCheck.TimePast, "slot-taken")]
    [InlineData(SlotCheck.DateInPast, "slot-taken")]
    [InlineData(SlotCheck.DateAfterJoining, "cannot-apply")]
    [InlineData(SlotCheck.ClinicUnavailable, "cannot-apply")]
    [InlineData(SlotCheck.ClinicMissingServices, "cannot-apply")]
    public void AtApproval_ASlotThatIsGone_IsTaken_AndAnythingElseCannotApply(SlotCheck check, string? code) =>
        Assert.Equal(code, RescheduleRules.CannotTake(check));

    [Fact]
    public void OnlyAnAppointment_ApprovedOrConfirmed_CanBeMoved()
    {
        Assert.NotNull(Request().Held);
        Assert.NotNull(Request(MedicalRequestStage.Approved).Held);
        Assert.Null(Request(confirmed: false).Held);
        Assert.Null(Request(MedicalRequestStage.Approved, appointment: false).Held);
        Assert.Equal(
            [MedicalRequestStage.Approved, MedicalRequestStage.Scheduled],
            Enum.GetValues<MedicalRequestStage>().Where(MedicalRequest.CanMoveAppointment));
    }

    private static (RescheduleChange? Change, IEnumerable<string> Fields) Parse(string json)
    {
        var errors = new FieldErrors();
        return (RescheduleChange.Parse(JsonDocument.Parse(json).RootElement, errors), errors.ToDictionary().Keys);
    }

    [Fact]
    public void ThePayload_ReadsBackAsItWasStored_AndADraftMayBeIncomplete()
    {
        var (full, _) = Parse("""{"clinicId":6,"appointmentDate":"2027-01-05","appointmentStartTime":"09:30"}""");
        Assert.Equal(new RescheduleChange(6, new DateOnly(2027, 1, 5), new TimeOnly(9, 30)), full);
        Assert.Equal(full, Parse(full!.ToJson()).Change);
        Assert.Equal(new RescheduleChange(null, null, null), Parse("{}").Change);
        Assert.Equal(new RescheduleChange(null, null, null), Parse(new RescheduleChange(null, null, null).ToJson()).Change);
    }

    [Theory]
    [InlineData("""{"clinicId":0}""", "clinicId")]
    [InlineData("""{"clinicId":"6"}""", "clinicId")]
    [InlineData("""{"appointmentDate":"05/01/2027"}""", "appointmentDate")]
    [InlineData("""{"appointmentStartTime":"25:00"}""", "appointmentStartTime")]
    [InlineData("""{"stage":"Approved"}""", "payload")]
    [InlineData("[]", "payload")]
    public void AMalformedPayload_IsRefusedByField(string json, string field)
    {
        var (change, fields) = Parse(json);

        Assert.Null(change);
        Assert.Equal([field], fields);
    }
}
