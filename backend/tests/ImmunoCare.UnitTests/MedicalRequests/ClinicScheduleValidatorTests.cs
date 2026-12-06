using ImmunoCare.Application.MedicalRequests;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleTestData;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The Step 3 rules in draft and advance mode (section 12.8), with the keys and messages of 12.10.</summary>
public sealed class ClinicScheduleValidatorTests
{
    internal static ClinicScheduleInput Input(
        string? mode = "advance",
        int? clinicId = ClinicId,
        DateOnly? date = null,
        string? time = "09:00",
        bool? acknowledged = null,
        uint? version = 5,
        bool noDate = false) =>
        new(version, mode, clinicId, noDate ? null : date ?? Monday, time, acknowledged);

    private static (ClinicScheduleCheck Check, FieldErrors Errors) Run(
        ClinicScheduleInput input,
        ClinicFacts? clinic = null,
        DraftScheduleFacts? draft = null,
        int bookings = 0,
        bool noClinic = false)
    {
        var errors = new FieldErrors();
        var parsed = ClinicScheduleValidator.CheckShape(input, errors);
        Assert.NotNull(parsed);
        var facts = new ClinicScheduleFacts(draft ?? Draft(), noClinic ? null : clinic ?? Clinic(), bookings);
        return (ClinicScheduleValidator.Check(parsed, facts, Now, Settings, errors), errors);
    }

    private static IReadOnlyDictionary<string, string[]> ShapeErrors(ClinicScheduleInput input)
    {
        var errors = new FieldErrors();
        Assert.Null(ClinicScheduleValidator.CheckShape(input, errors));
        return errors.ToDictionary();
    }

    private static void AssertError(FieldErrors errors, string key, string message) =>
        Assert.Contains(message, errors.ToDictionary()[key]);

    [Fact]
    public void Shape_NeedsAModeAndAVersion()
    {
        var errors = ShapeErrors(Input(mode: "submit", version: null));

        Assert.Equal([ClinicScheduleValidator.ChooseMode], errors[ClinicScheduleFields.Mode]);
        Assert.Equal([MedicalRequestDraftValidator.VersionRequired], errors[ClinicScheduleFields.Version]);
    }

    [Theory]
    [InlineData("9am")]
    [InlineData("9:00")]
    [InlineData("24:00")]
    [InlineData("09:00:00")]
    public void Shape_RefusesATimeThatIsNotHHmm(string time) =>
        Assert.Equal([ClinicScheduleValidator.EnterValidTime], ShapeErrors(Input(time: time))[ClinicScheduleFields.AppointmentStartTime]);

    [Fact]
    public void Shape_NeedsADateAndATimeTogether()
    {
        Assert.Equal([ClinicScheduleValidator.ChooseTime], ShapeErrors(Input(time: null))[ClinicScheduleFields.AppointmentStartTime]);
        Assert.Equal([ClinicScheduleValidator.ChooseDate], ShapeErrors(Input(noDate: true))[ClinicScheduleFields.AppointmentDate]);
    }

    [Fact]
    public void Shape_NeedsAClinicForAnAppointment_EvenInDraftMode() =>
        Assert.Equal([ClinicScheduleValidator.ChooseClinic], ShapeErrors(Input(mode: "draft", clinicId: null))[ClinicScheduleFields.ClinicId]);

    [Fact]
    public void Shape_RefusesAnInvalidClinicId() =>
        Assert.Equal([ClinicScheduleValidator.ClinicUnavailable], ShapeErrors(Input(clinicId: 0))[ClinicScheduleFields.ClinicId]);

    [Fact]
    public void Draft_AllowsAnEmptyStep3()
    {
        var (check, errors) = Run(Input(mode: "draft", clinicId: null, noDate: true, time: null), noClinic: true);

        Assert.True(errors.IsEmpty);
        Assert.Equal(new Domain.Medical.ClinicScheduleDetails(null, null, null, null, false), check.Details);
    }

    [Fact]
    public void Draft_AllowsAClinicWithoutASchedule()
    {
        var (check, _) = Run(Input(mode: "draft", noDate: true, time: null));

        Assert.Equal(ClinicId, check.Details!.ClinicId);
        Assert.Null(check.Details.TimeZoneId);
    }

    [Fact]
    public void Draft_OnlyChecksThatTheClinicExists()
    {
        // Inactive, unaccredited, closed on Sunday, a time off the grid, and full: all fine for a draft.
        var (check, errors) = Run(
            Input(mode: "draft", date: Sunday, time: "08:15"),
            clinic: Clinic(active: false, accredited: false),
            bookings: 9);

        Assert.True(errors.IsEmpty);
        Assert.Equal(Manila, check.Details!.TimeZoneId);
    }

    [Fact]
    public void Draft_RefusesAClinicOutsideTheClient()
    {
        var (check, errors) = Run(Input(mode: "draft"), noClinic: true);

        Assert.Null(check.Details);
        AssertError(errors, ClinicScheduleFields.ClinicId, ClinicScheduleValidator.ClinicUnavailable);
    }

    [Fact]
    public void Advance_SavesAnOpenAvailableSlot_WithTheClinicsZone()
    {
        var (check, errors) = Run(Input());

        Assert.True(errors.IsEmpty);
        Assert.Equal(new Domain.Medical.ClinicScheduleDetails(ClinicId, Monday, new TimeOnly(9, 0), Manila, false), check.Details);
        Assert.Empty(check.Warnings);
    }

    [Fact]
    public void Advance_NeedsAClinicADateAndATime()
    {
        var (_, errors) = Run(Input(clinicId: null, noDate: true, time: null), noClinic: true);

        AssertError(errors, ClinicScheduleFields.ClinicId, ClinicScheduleValidator.ChooseClinic);
        AssertError(errors, ClinicScheduleFields.AppointmentDate, ClinicScheduleValidator.ChooseDate);
        AssertError(errors, ClinicScheduleFields.AppointmentStartTime, ClinicScheduleValidator.ChooseTime);
    }

    [Fact]
    public void Advance_NeedsStep2Complete()
    {
        var (_, errors) = Run(Input(), draft: Draft(serviceCoverageComplete: false));

        AssertError(errors, ClinicScheduleFields.ServiceTypeIds, ClinicScheduleValidator.CompleteServiceCoverage);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Advance_RefusesAnInactiveOrUnaccreditedClinic(bool active, bool accredited)
    {
        var (_, errors) = Run(Input(), clinic: Clinic(active: active, accredited: accredited));

        Assert.Equal([ClinicScheduleValidator.ClinicUnavailable], errors.ToDictionary()[ClinicScheduleFields.ClinicId]);
    }

    [Fact]
    public void Advance_RefusesAClinicMissingASelectedService()
    {
        var (_, errors) = Run(Input(), clinic: Clinic(services: [Vaccination]));

        Assert.Equal([ClinicScheduleValidator.ClinicMissingServices], errors.ToDictionary()[ClinicScheduleFields.ClinicId]);
    }

    [Fact]
    public void Advance_RefusesAPastDate_OnTheClinicsCalendar()
    {
        var (_, errors) = Run(Input(date: Friday.AddDays(-1)));

        Assert.Equal([ClinicScheduleValidator.DateInPast], errors.ToDictionary()[ClinicScheduleFields.AppointmentDate]);
    }

    [Fact]
    public void Advance_RefusesADateAfterJoining()
    {
        var (_, errors) = Run(Input(date: Tuesday), draft: Draft(joining: Monday));

        Assert.Equal([ClinicScheduleValidator.DateAfterJoining], errors.ToDictionary()[ClinicScheduleFields.AppointmentDate]);
    }

    [Fact]
    public void Advance_RefusesAClosedDay_AndAClosure()
    {
        Assert.Equal([ClinicScheduleValidator.ClinicClosed], Run(Input(date: Sunday)).Errors.ToDictionary()[ClinicScheduleFields.AppointmentDate]);
        Assert.Equal([ClinicScheduleValidator.ClinicClosed], Run(Input(date: ClosureDay)).Errors.ToDictionary()[ClinicScheduleFields.AppointmentDate]);
    }

    [Theory]
    [InlineData("08:15")] // off the 30-minute grid
    [InlineData("12:00")] // lunch break
    [InlineData("17:00")] // closing time
    [InlineData("07:30")] // before opening
    public void Advance_RefusesATimeThatIsNotASlot(string time)
    {
        var (_, errors) = Run(Input(time: time));

        Assert.Equal([ClinicScheduleValidator.NotASlot], errors.ToDictionary()[ClinicScheduleFields.AppointmentStartTime]);
    }

    [Fact]
    public void Advance_RefusesAFullSlot()
    {
        var (_, errors) = Run(Input(), bookings: 2);

        Assert.Equal([ClinicScheduleValidator.SlotTaken], errors.ToDictionary()[ClinicScheduleFields.AppointmentStartTime]);
    }

    [Fact]
    public void Advance_AcceptsASlotWithRoomLeft() => Assert.True(Run(Input(), bookings: 1).Errors.IsEmpty);

    [Fact]
    public void Advance_RefusesASlotThatHasStartedToday()
    {
        // 09:10 in Manila: 09:00 has started, 09:30 hasn't.
        Assert.Equal([ClinicScheduleValidator.SlotTaken], Run(Input(date: Friday, time: "09:00")).Errors.ToDictionary()[ClinicScheduleFields.AppointmentStartTime]);
        Assert.True(Run(Input(date: Friday, time: "09:30")).Errors.IsEmpty);
    }

    [Fact]
    public void Advance_NeedsWarningsAcknowledged()
    {
        // Tuesday + 4 working days is after a Friday target.
        var draft = Draft(target: new DateOnly(2026, 2, 27));

        var (check, errors) = Run(Input(date: Tuesday), draft: draft);

        Assert.Null(check.Details);
        Assert.Equal([ClinicScheduleValidator.AcknowledgeWarnings], errors.ToDictionary()[ClinicScheduleFields.ScheduleWarningsAcknowledged]);
        Assert.Equal(ScheduleWarnings.TurnaroundAfterTarget, Assert.Single(check.Warnings).Code);
    }

    [Fact]
    public void Advance_SavesAcknowledgedWarnings()
    {
        var (check, errors) = Run(Input(date: Tuesday, acknowledged: true), draft: Draft(target: new DateOnly(2026, 2, 27)));

        Assert.True(errors.IsEmpty);
        Assert.True(check.Details!.WarningsAcknowledged);
        Assert.Single(check.Warnings);
    }

    [Fact]
    public void AnAcknowledgement_WithoutWarnings_IsNotStored()
    {
        var (check, _) = Run(Input(acknowledged: true));

        Assert.False(check.Details!.WarningsAcknowledged);
    }

    [Fact]
    public void Draft_ReturnsTheWarnings_WithoutNeedingThemAcknowledged()
    {
        var (check, errors) = Run(Input(mode: "draft", date: Tuesday), draft: Draft(target: new DateOnly(2026, 2, 27)));

        Assert.True(errors.IsEmpty);
        Assert.Single(check.Warnings);
        Assert.False(check.Details!.WarningsAcknowledged);
    }

    [Fact]
    public void IsComplete_IgnoresCapacity_ButNotTheOtherRules()
    {
        var stored = new ParsedClinicSchedule(ClinicScheduleMode.Draft, ClinicId, Monday, new TimeOnly(9, 0), false);

        Assert.True(ClinicScheduleValidator.IsComplete(stored, new ClinicScheduleFacts(Draft(), Clinic(), 99), Now, Settings));
        Assert.False(ClinicScheduleValidator.IsComplete(stored with { AppointmentDate = Sunday }, new ClinicScheduleFacts(Draft(), Clinic(), 0), Now, Settings));
        Assert.False(ClinicScheduleValidator.IsComplete(stored, new ClinicScheduleFacts(Draft(), Clinic(active: false), 0), Now, Settings));
    }
}
