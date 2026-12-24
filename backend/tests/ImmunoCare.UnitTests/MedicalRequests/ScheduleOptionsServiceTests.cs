using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleTestData;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// GET schedule-options (medical-request-detail.md, section 10.3) and the Reschedule page's options. "Now" is Friday 20 February 2026, 09:10 in Manila;
/// the held slot is Monday 23 February at 10:00 at clinic 7.
/// </summary>
public sealed class ScheduleOptionsServiceTests
{
    private const int RequestId = 1949;
    private const int Scheduler = 23;
    private const int OtherClinicId = 9;
    private static readonly TimeOnly Ten = new(10, 0);

    private static ScheduleOptionsRequest Approved(DateOnly? date = null, DateOnly? joining = null) => new(
        RequestId, MedicalRequestStage.Approved, ScheduleConfirmed: false, ClinicId, date ?? Monday, Ten, Manila, [Peme],
        new ScheduleWarningFacts(new DateOnly(2026, 3, 31), 4, joining), RescheduleCount: 0);

    private static ScheduleOptionsRequest Confirmed(int count = 1) =>
        Approved() with { Stage = MedicalRequestStage.Scheduled, ScheduleConfirmed = true, RescheduleCount = count };

    private static (ScheduleOptionsService Service, FakeClinics Clinics, FakeStore Store) Service(
        ScheduleOptionsRequest? request, bool canSchedule = true, bool canApprove = false)
    {
        var store = new FakeStore(request);
        var clinics = new FakeClinics();
        var granted = new List<string>();
        if (canSchedule)
        {
            granted.Add(Permissions.MedicalRequestsSchedule);
        }

        if (canApprove)
        {
            granted.Add(Permissions.MedicalRequestsApprove);
        }

        var service = new ScheduleOptionsService(
            store, clinics, new FakeUser(Scheduler), new FakePermissions([.. granted]), new SchedulingSettings { MaxReschedules = 3 }, Settings, new FixedClock());
        return (service, clinics, store);
    }

    [Fact]
    public async Task AnApprovedRequest_GetsItsClinicsMonth_WithoutItsOwnBooking_AndNothingToReschedule()
    {
        var (service, clinics, store) = Service(Approved(), canApprove: true);
        // The request's own booking is left out by the store; the other booking fills 10:30.
        clinics.Bookings = Bookings((Monday, new TimeOnly(10, 30), 2));

        var result = await service.GetAsync(RequestId, null, null, CancellationToken.None);

        Assert.Equal(ScheduleOptionsOutcome.Found, result.Outcome);
        var view = result.View!;
        Assert.Equal(("confirm-schedule", "2026-02", ClinicId, Manila), (view.Action, view.Month, view.Clinic.Id, view.Clinic.TimeZoneId));
        Assert.Equal(new HeldSlotView(ClinicId, Monday, "10:00", Manila), view.Current);
        Assert.Equal([(new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), (int?)RequestId)], clinics.BookingQueries);
        Assert.Equal((Scheduler, true), store.AskedAs);
        Assert.Equal(28, view.Days.Count);

        var monday = view.Days.Single(d => d.Date == Monday);
        Assert.Equal("available", monday.Status);
        Assert.Equal("available", monday.Slots.Single(s => s.StartTime == "10:00").Status);
        Assert.Equal("full", monday.Slots.Single(s => s.StartTime == "10:30").Status);
        Assert.Empty(view.Days.Single(d => d.Date == Sunday).Slots);
        Assert.Equal("closed", view.Days.Single(d => d.Date == ClosureDay).Status);
        Assert.Equal("past", view.Days.Single(d => d.Date == new DateOnly(2026, 2, 19)).Status);

        Assert.Empty(view.Clinics);
        Assert.Empty(view.Reasons);
        Assert.Equal((new DateOnly(2026, 3, 31), (int?)4, (DateOnly?)null, Settings.MinDaysBeforeJoining, 0, 3),
            (view.TargetCompletionDate, view.TurnaroundWorkingDays, view.JoiningDate, view.MinDaysBeforeJoining, view.RescheduleCount, view.MaxReschedules));
    }

    [Fact]
    public async Task AReschedule_AlsoGetsTheClinicsOfferingItsServices_AndTheReasons()
    {
        var (service, clinics, _) = Service(Confirmed(count: 2));
        clinics.Clinics.Add(Clinic(OtherClinicId, "WellCare Medical Clinic"));
        clinics.Clinics.Add(Clinic(10, "No PEME Clinic", services: [Vaccination]));
        clinics.Clinics.Add(Clinic(11, "Closed Clinic", active: false));

        var view = (await service.ForRescheduleAsync(RequestId, OtherClinicId, "2026-03", CancellationToken.None)).View!;

        Assert.Equal(("reschedule", "2026-03", OtherClinicId), (view.Action, view.Month, view.Clinic.Id));
        Assert.Equal([ClinicId, OtherClinicId], view.Clinics.Select(c => c.Id));
        Assert.Equal(["crew-unavailable", "other"], view.Reasons.Select(r => r.Code));
        Assert.Equal(2, view.RescheduleCount);
        Assert.Equal(31, view.Days.Count);
    }

    [Fact]
    public async Task BeforeConfirmation_OnlyTheTimeCanChange()
    {
        var (service, clinics, _) = Service(Approved());
        clinics.Clinics.Add(Clinic(OtherClinicId));

        var result = await service.GetAsync(RequestId, OtherClinicId, null, CancellationToken.None);

        Assert.Equal(ScheduleOptionsOutcome.Invalid, result.Outcome);
        Assert.Equal([ScheduleOptionsService.OnlyTimeChanges], result.Errors![ScheduleOptionsFields.ClinicId]);
    }

    [Theory]
    [InlineData(10, ClinicScheduleValidator.ClinicMissingServices)]
    [InlineData(11, ClinicScheduleValidator.ClinicUnavailable)]
    [InlineData(99, ClinicScheduleValidator.ClinicUnavailable)]
    [InlineData(0, ClinicScheduleValidator.ClinicUnavailable)]
    public async Task ARescheduleTo_AClinicThatCantTakeTheRequest_IsAFieldError(int clinicId, string message)
    {
        var (service, clinics, _) = Service(Confirmed());
        clinics.Clinics.Add(Clinic(10, services: [Vaccination]));
        clinics.Clinics.Add(Clinic(11, accredited: false));

        var result = await service.ForRescheduleAsync(RequestId, clinicId, null, CancellationToken.None);

        Assert.Equal(ScheduleOptionsOutcome.Invalid, result.Outcome);
        Assert.Equal([message], result.Errors![ScheduleOptionsFields.ClinicId]);
    }

    [Fact]
    public async Task TheHeldClinic_IsShown_EvenIfItIsNoLongerOffered()
    {
        var (service, clinics, _) = Service(Approved());
        clinics.Clinics[0] = Clinic(active: false);

        Assert.Equal(ScheduleOptionsOutcome.Found, (await service.GetAsync(RequestId, null, null, CancellationToken.None)).Outcome);
    }

    [Fact]
    public async Task DaysAfterTheJoiningDate_AreUnavailable_WithNoSlots()
    {
        var (service, _, _) = Service(Approved(joining: Tuesday));

        var view = (await service.GetAsync(RequestId, null, null, CancellationToken.None)).View!;

        Assert.Equal("available", view.Days.Single(d => d.Date == Tuesday).Status);
        var after = view.Days.Single(d => d.Date == new DateOnly(2026, 2, 26));
        Assert.Equal(("unavailable", 0), (after.Status, after.Slots.Count));
        Assert.Equal(Tuesday, view.JoiningDate);
    }

    [Theory]
    [InlineData(2026, 3, 16, "2026-03")]
    [InlineData(2026, 1, 12, "2026-02")]
    public async Task TheDefaultMonth_IsTheHeldAppointments_UnlessItHasPassed(int year, int month, int day, string expected)
    {
        var (service, _, _) = Service(Approved(date: new DateOnly(year, month, day)));

        Assert.Equal(expected, (await service.GetAsync(RequestId, null, null, CancellationToken.None)).View!.Month);
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, false)]
    [InlineData(MedicalRequestStage.Scheduled, false)]
    [InlineData(MedicalRequestStage.Scheduled, true)]
    [InlineData(MedicalRequestStage.InProgress, true)]
    [InlineData(MedicalRequestStage.Rejected, false)]
    public async Task OtherStatuses_AreNotSchedulable(MedicalRequestStage stage, bool confirmed)
    {
        var (service, _, _) = Service(Approved() with { Stage = stage, ScheduleConfirmed = confirmed });

        var result = await service.GetAsync(RequestId, null, null, CancellationToken.None);

        Assert.Equal((ScheduleOptionsOutcome.WrongStatus, ScheduleOptionsService.NotSchedulable, (MedicalRequestStage?)stage),
            (result.Outcome, result.Code, result.Status));
    }

    [Fact]
    public async Task ARequestWithoutAClinic_MustBeGivenOne()
    {
        var (service, _, _) = Service(Approved() with { ClinicId = null, AppointmentDate = null, AppointmentStartTime = null, TimeZoneId = null });

        var result = await service.GetAsync(RequestId, null, null, CancellationToken.None);

        Assert.Equal([ScheduleOptionsService.NoClinic], result.Errors![ScheduleOptionsFields.ClinicId]);
    }

    [Fact]
    public async Task TheViewer_MustBeAbleToSchedule_AndToOpenTheRequest()
    {
        Assert.Equal(ScheduleOptionsOutcome.Forbidden, (await Service(Approved(), canSchedule: false).Service.GetAsync(RequestId, null, null, CancellationToken.None)).Outcome);
        Assert.Equal(ScheduleOptionsOutcome.NotFound, (await Service(null).Service.GetAsync(RequestId, null, null, CancellationToken.None)).Outcome);
    }

    [Theory]
    [InlineData("2026-13")]
    [InlineData("02-2026")]
    [InlineData("1999-12")]
    [InlineData("")]
    public async Task AnInvalidMonth_IsAFieldError(string month)
    {
        var (service, _, store) = Service(Approved());

        var result = await service.GetAsync(RequestId, null, month, CancellationToken.None);

        Assert.Equal([ScheduleOptionsService.EnterValidMonth], result.Errors![ScheduleOptionsFields.Month]);
        Assert.Null(store.AskedAs);
    }

    private sealed class FakeStore(ScheduleOptionsRequest? request) : IScheduleOptionsStore
    {
        public (int UserId, bool CanApprove)? AskedAs { get; private set; }

        public Task<ScheduleOptionsRequest?> GetRequestAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult(request?.Id == requestId ? request : null);
        }

        public Task<IReadOnlyList<RescheduleReasonView>> ListReasonsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RescheduleReasonView>>([new("crew-unavailable", "Crew unavailable"), new("other", "Other")]);
    }

    private sealed class FakeClinics : IClinicScheduleStore
    {
        public List<ClinicFacts> Clinics { get; } = [Clinic()];

        public SlotBookings Bookings { get; set; } = SlotBookings.None;

        public List<(DateOnly From, DateOnly To, int? Exclude)> BookingQueries { get; } = [];

        public Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken) =>
            Task.FromResult(Clinics.Find(c => c.Id == clinicId));

        public Task<IReadOnlyList<ClinicFacts>> ListOfferedClinicsAsync(IReadOnlyCollection<int> serviceTypeIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ClinicFacts>>(Clinics.Where(c => c.IsOffered && Domain.Clinics.Clinic.OffersAll(c.ServiceTypeIds, serviceTypeIds)).ToList());

        public Task<SlotBookings> CountBookingsAsync(
            IReadOnlyCollection<int> clinicIds, DateOnly from, DateOnly to, int? excludeDraftId, CancellationToken cancellationToken)
        {
            BookingQueries.Add((from, to, excludeDraftId));
            return Task.FromResult(Bookings);
        }

        public Task<DraftScheduleFacts?> GetDraftFactsAsync(int draftId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ClinicScheduleDetails details, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<StoredClinicSchedule?> GetStoredAsync(int draftId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }

    private sealed class FakePermissions(params string[] granted) : ICurrentPermissions
    {
        public bool Has(string permission) => granted.Contains(permission);
    }
}
