using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleTestData;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleValidatorTests;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The Step 3 save and view, availability, the schedule recommendation stub and the clinic query.</summary>
public sealed class ClinicScheduleServiceTests
{
    private const int DraftId = 1913;

    private sealed class FakeStore : IClinicScheduleStore
    {
        public DraftScheduleFacts? Draft { get; set; } = ClinicScheduleTestData.Draft();

        public List<ClinicFacts> Clinics { get; } = [Clinic()];

        public SlotBookings Bookings { get; set; } = SlotBookings.None;

        public StoredClinicSchedule? Stored { get; set; }

        public DraftUpdateOutcome UpdateOutcome { get; set; } = new(DraftSaveOutcome.Saved, new DraftSaved(DraftId, "MR-2026-001913", MedicalRequestStage.Draft, 6));

        public ClinicScheduleDetails? Saved { get; private set; }

        public uint? SavedVersion { get; private set; }

        public List<(DateOnly From, DateOnly To, int? Exclude)> BookingQueries { get; } = [];

        public Task<DraftScheduleFacts?> GetDraftFactsAsync(int draftId, CancellationToken cancellationToken) => Task.FromResult(Draft);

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

        public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ClinicScheduleDetails details, CancellationToken cancellationToken)
        {
            SavedVersion = version;
            Saved = details;
            return Task.FromResult(UpdateOutcome);
        }

        public Task<StoredClinicSchedule?> GetStoredAsync(int draftId, CancellationToken cancellationToken) => Task.FromResult(Stored);
    }

    private static ClinicScheduleDraftService Drafts(FakeStore store) => new(store, new FixedClock(), Settings);

    private static StoredClinicSchedule Stored(
        ClinicFacts? clinic = null,
        DateOnly? date = null,
        TimeOnly? time = null,
        DraftScheduleFacts? draft = null,
        bool noSchedule = false) =>
        new(noSchedule ? null : clinic ?? Clinic(),
            noSchedule ? null : date ?? Monday,
            noSchedule ? null : time ?? new TimeOnly(9, 0),
            noSchedule ? null : Manila,
            false,
            draft ?? Draft());

    [Fact]
    public async Task Update_SavesValidValues_WithTheVersion()
    {
        var store = new FakeStore();

        var result = await Drafts(store).UpdateAsync(DraftId, Input(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Saved, result.Result.Outcome);
        Assert.Equal(6u, result.Result.Saved!.Version);
        Assert.Equal(5u, store.SavedVersion);
        Assert.Equal(new ClinicScheduleDetails(ClinicId, Monday, new TimeOnly(9, 0), Manila, false), store.Saved);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task Update_CountsTheSlotsBookings_WithoutTheDraftItself()
    {
        var store = new FakeStore { Bookings = Bookings((Monday, new TimeOnly(9, 0), 2)) };

        var result = await Drafts(store).UpdateAsync(DraftId, Input(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Result.Outcome);
        Assert.Equal([ClinicScheduleValidator.SlotTaken], result.Result.Errors![ClinicScheduleFields.AppointmentStartTime]);
        Assert.Equal((Monday, Monday, (int?)DraftId), Assert.Single(store.BookingQueries));
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task Update_InDraftMode_DoesNotCountBookings()
    {
        var store = new FakeStore { Bookings = Bookings((Monday, new TimeOnly(9, 0), 2)) };

        var result = await Drafts(store).UpdateAsync(DraftId, Input(mode: "draft"), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Saved, result.Result.Outcome);
        Assert.Empty(store.BookingQueries);
    }

    [Fact]
    public async Task Update_ReturnsTheWarnings_WithTheErrors()
    {
        var store = new FakeStore { Draft = Draft(target: new DateOnly(2026, 2, 27)) };

        var result = await Drafts(store).UpdateAsync(DraftId, Input(date: Tuesday), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Result.Outcome);
        Assert.Contains(ClinicScheduleFields.ScheduleWarningsAcknowledged, result.Result.Errors!.Keys);
        Assert.Equal(ScheduleWarnings.TurnaroundAfterTarget, Assert.Single(result.Warnings).Code);
    }

    [Fact]
    public async Task Update_ReturnsTheWarnings_OnSuccess()
    {
        var store = new FakeStore { Draft = Draft(target: new DateOnly(2026, 2, 27)) };

        var result = await Drafts(store).UpdateAsync(DraftId, Input(date: Tuesday, acknowledged: true), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Saved, result.Result.Outcome);
        Assert.Single(result.Warnings);
        Assert.True(store.Saved!.WarningsAcknowledged);
    }

    [Fact]
    public async Task Update_OfAnUnknownDraft_IsNotFound()
    {
        var store = new FakeStore { Draft = null };

        var result = await Drafts(store).UpdateAsync(DraftId, Input(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.NotFound, result.Result.Outcome);
        Assert.Null(store.Saved);
    }

    [Fact]
    public async Task Update_PassesOnAStaleVersion()
    {
        var store = new FakeStore { UpdateOutcome = new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion) };

        var result = await Drafts(store).UpdateAsync(DraftId, Input(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.StaleVersion, result.Result.Outcome);
    }

    [Fact]
    public async Task Update_WithAMalformedInput_LooksNothingUp()
    {
        var store = new FakeStore();

        var result = await Drafts(store).UpdateAsync(DraftId, Input(time: "9am"), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Result.Outcome);
        Assert.Empty(store.BookingQueries);
    }

    [Fact]
    public async Task View_FormatsTheTime_AndWorksOutWarningsAndCompleteness()
    {
        var store = new FakeStore { Stored = Stored(date: Tuesday, draft: Draft(target: new DateOnly(2026, 2, 27))) };

        var view = await Drafts(store).GetAsync(DraftId, CancellationToken.None);

        Assert.Equal(new ClinicReference(ClinicId, "HealthFirst Medical Center", "Pasay City"), view!.Clinic);
        Assert.Equal("09:00", view.AppointmentStartTime);
        Assert.Equal(Manila, view.AppointmentTimeZoneId);
        Assert.Single(view.ScheduleWarnings);
        // The warning isn't acknowledged, so Step 3 isn't complete.
        Assert.False(view.ClinicScheduleComplete);
    }

    [Fact]
    public void View_OfACompleteSchedule_IsComplete() =>
        Assert.True(ClinicScheduleDraftService.ViewOf(Stored(), Now, Settings).ClinicScheduleComplete);

    [Fact]
    public void View_WithoutASchedule_IsEmpty()
    {
        var view = ClinicScheduleDraftService.ViewOf(Stored(noSchedule: true), Now, Settings);

        Assert.Equal(ClinicScheduleView.Empty, view with { ScheduleWarnings = [] });
        Assert.Empty(view.ScheduleWarnings);
    }

    [Fact]
    public async Task View_OfAnUnknownDraft_IsNull() => Assert.Null(await Drafts(new FakeStore()).GetAsync(DraftId, CancellationToken.None));

    [Fact]
    public async Task Month_GivesTheDaysOfAnOfferedClinic()
    {
        var store = new FakeStore();

        var month = await new ClinicAvailabilityService(store, new FixedClock()).GetMonthAsync(ClinicId, new DateOnly(2026, 2, 1), null, CancellationToken.None);

        Assert.Equal("2026-02", month!.Month);
        Assert.Equal(28, month.Days.Count);
        Assert.Equal("closed", month.Days.Single(d => d.Date == Sunday).Status);
        Assert.Equal((new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), (int?)null), Assert.Single(store.BookingQueries));
    }

    [Fact]
    public async Task Month_WithADraft_StopsAtItsJoiningDate_AndLeavesOutItsBooking()
    {
        var store = new FakeStore { Draft = Draft(joining: Monday) };

        var month = await new ClinicAvailabilityService(store, new FixedClock()).GetMonthAsync(ClinicId, new DateOnly(2026, 2, 1), DraftId, CancellationToken.None);

        Assert.Equal("unavailable", month!.Days.Single(d => d.Date == Tuesday).Status);
        Assert.Equal(DraftId, Assert.Single(store.BookingQueries).Exclude);
    }

    [Fact]
    public async Task Availability_IsNull_ForAClinicThatIsNotOffered_OrAnUnknownDraft()
    {
        var store = new FakeStore();
        store.Clinics[0] = Clinic(accredited: false);
        var service = new ClinicAvailabilityService(store, new FixedClock());

        Assert.Null(await service.GetSlotsAsync(ClinicId, Monday, null, CancellationToken.None));
        Assert.Null(await service.GetSlotsAsync(ClinicId + 1, Monday, null, CancellationToken.None));

        store.Clinics[0] = Clinic();
        store.Draft = null;
        Assert.Null(await service.GetSlotsAsync(ClinicId, Monday, DraftId, CancellationToken.None));
    }

    [Fact]
    public async Task Slots_GiveTimesAndStatuses()
    {
        var store = new FakeStore { Bookings = Bookings((Monday, new TimeOnly(8, 30), 2)) };

        var day = await new ClinicAvailabilityService(store, new FixedClock()).GetSlotsAsync(ClinicId, Monday, null, CancellationToken.None);

        Assert.Equal(new SlotView("08:00", "available"), day!.Slots[0]);
        Assert.Equal(new SlotView("08:30", "full"), day.Slots[1]);
    }

    [Fact]
    public void Recommendation_IsEmpty_UntilStep2IsComplete() =>
        Assert.Equal(
            ScheduleRecommendation.Empty,
            ScheduleRecommendationRules.For(Stored(draft: Draft(serviceCoverageComplete: false)), [Clinic()], SlotBookings.None, Now, Settings));

    [Fact]
    public void Recommendation_WithoutASchedule_SuggestsTheEarliestSlot()
    {
        var recommendation = ScheduleRecommendationRules.For(Stored(noSchedule: true), [Clinic()], SlotBookings.None, Now, Settings);

        Assert.False(recommendation.Optimal);
        Assert.Empty(recommendation.Checks);
        // It is 09:10 on Friday in Manila: the next slot is 09:30 today.
        Assert.Equal(new ScheduleSuggestion(Clinic().Reference, Friday, "09:30", ScheduleRecommendationRules.SuggestionExplanation), recommendation.Suggestion);
    }

    [Fact]
    public void Recommendation_IsOptimal_ForTheEarliestSlotWithoutWarnings()
    {
        var recommendation = ScheduleRecommendationRules.For(Stored(date: Friday, time: new TimeOnly(9, 30)), [Clinic()], SlotBookings.None, Now, Settings);

        Assert.True(recommendation.Optimal);
        Assert.Equal(
            [(ScheduleRecommendationRules.ShortestWait, true, "Shortest waiting time"),
             (ScheduleRecommendationRules.AccreditedForServices, true, "Accredited for PEME"),
             (ScheduleRecommendationRules.WithinTarget, true, "Within target completion date (Mar 31, 2026)")],
            recommendation.Checks.Select(c => (c.Code, c.Ok, c.Text)));
        Assert.Null(recommendation.Suggestion);
    }

    [Fact]
    public void Recommendation_FlagsALaterDate_AndSuggestsAnEarlierOne()
    {
        var recommendation = ScheduleRecommendationRules.For(Stored(date: Tuesday), [Clinic()], SlotBookings.None, Now, Settings);

        Assert.False(recommendation.Optimal);
        Assert.False(recommendation.Checks.Single(c => c.Code == ScheduleRecommendationRules.ShortestWait).Ok);
        Assert.Equal(Friday, recommendation.Suggestion!.Date);
    }

    [Fact]
    public void Recommendation_FlagsAClinicThatIsNotOffered()
    {
        var unaccredited = Clinic(id: 8, name: "Old Clinic", accredited: false);

        var recommendation = ScheduleRecommendationRules.For(Stored(clinic: unaccredited, date: Friday, time: new TimeOnly(9, 30)), [Clinic()], SlotBookings.None, Now, Settings);

        Assert.False(recommendation.Checks.Single(c => c.Code == ScheduleRecommendationRules.AccreditedForServices).Ok);
        Assert.Equal(ClinicId, recommendation.Suggestion!.Clinic.Id);
    }

    [Fact]
    public void Recommendation_SkipsSlotsThatRaiseWarnings()
    {
        // Target Thursday 26 February, 4 working days: Monday 23rd ends on Friday 27th (a warning); today, Friday
        // 20th, ends on Thursday 26th, in time.
        var draft = Draft(target: new DateOnly(2026, 2, 26));

        var recommendation = ScheduleRecommendationRules.For(Stored(date: Monday, draft: draft), [Clinic()], SlotBookings.None, Now, Settings);

        Assert.False(recommendation.Checks.Single(c => c.Code == ScheduleRecommendationRules.WithinTarget).Ok);
        Assert.Equal(Friday, recommendation.Suggestion!.Date);
    }

    [Fact]
    public void Recommendation_PrefersTheEarliestClinic_ThenTheName()
    {
        // Clinic A is full today; Clinic B has a slot at 09:30.
        var full = Enumerable.Range(0, 16).Select(i => new TimeOnly(9, 30).AddMinutes(30 * i))
            .ToDictionary(t => (1, Friday, t), _ => 2);
        var bookings = new SlotBookings(full);
        var clinicA = Clinic(id: 1, name: "A Clinic");
        var clinicB = Clinic(id: 2, name: "B Clinic");

        var recommendation = ScheduleRecommendationRules.For(Stored(noSchedule: true), [clinicB, clinicA], bookings, Now, Settings);

        Assert.Equal(2, recommendation.Suggestion!.Clinic.Id);
        Assert.Equal("09:30", recommendation.Suggestion.StartTime);
    }

    [Fact]
    public void Recommendation_HasNoSuggestion_WhenNoClinicQualifies() =>
        Assert.Null(ScheduleRecommendationRules.For(Stored(noSchedule: true), [], SlotBookings.None, Now, Settings).Suggestion);

    [Fact]
    public async Task RecommendationService_IsNull_ForAnUnknownDraft() =>
        Assert.Null(await new ScheduleRecommendationService(new FakeStore(), new FixedClock(), Settings).GetAsync(DraftId, CancellationToken.None));

    [Fact]
    public async Task RecommendationService_CountsBookingsOverTheHorizon_WithoutTheDraft()
    {
        var store = new FakeStore { Stored = Stored(noSchedule: true) };

        var recommendation = await new ScheduleRecommendationService(store, new FixedClock(), Settings).GetAsync(DraftId, CancellationToken.None);

        Assert.NotNull(recommendation!.Suggestion);
        var query = Assert.Single(store.BookingQueries);
        Assert.Equal(DraftId, query.Exclude);
        Assert.True(query.To >= Friday.AddDays(ScheduleRecommendationRules.HorizonDays));
    }

    [Fact]
    public void ClinicQuery_HasDefaults()
    {
        var query = ClinicQuery.Create("  health ", null, " DOH ", [1, 1, 4], 3, null, null, new FieldErrors())!;

        Assert.Equal(("health", (string?)null, "DOH", 3, 1, ClinicQuery.DefaultPageSize), (query.Search, query.City, query.Accreditation, query.PackageId!.Value, query.Page, query.PageSize));
        Assert.Equal([1, 4], query.ServiceTypeIds);
    }

    [Fact]
    public void ClinicQuery_RefusesBadParameters()
    {
        var errors = new FieldErrors();

        Assert.Null(ClinicQuery.Create(new string('x', 101), null, null, [0], 0, 0, 51, errors));

        var keys = errors.ToDictionary().Keys;
        Assert.Equal(
            [ClinicScheduleFields.PackageId, ClinicScheduleFields.Page, ClinicScheduleFields.PageSize, ClinicScheduleFields.Search, ClinicScheduleFields.ServiceTypeIds],
            keys.Order(StringComparer.Ordinal));
    }
}
