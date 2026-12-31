using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.AttachmentServiceTests;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleTestData;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The readiness rules one by one (pass and fail), how they combine, and the facts the service gathers.</summary>
public sealed class SubmissionReadinessTests
{
    private const int DraftId = 2001;
    private const int PackageId = 9;

    private static readonly IReadOnlyDictionary<string, string[]> NoErrors = new Dictionary<string, string[]>();

    private static IReadOnlyDictionary<string, string[]> Errors(params string[] keys) => keys.ToDictionary(k => k, _ => new[] { "x" });

    private static RequiredDocumentsView Documents(bool crewInfo = true, bool passport = true) =>
        new([new(CrewInfo.View, crewInfo), new(Passport.View, passport)], (crewInfo ? 1 : 0) + (passport ? 1 : 0), 2);

    /// <summary>Facts with every rule passing, to change one thing at a time.</summary>
    private static ReadinessFacts Ready() => new(
        NoErrors, NoErrors, NoErrors, Clinic(), [Peme], ChosenSlotStatus.Available, Documents(), "Send results to HR.");

    private static ReadinessRuleResult Rule(ReadinessFacts facts, string key) =>
        SubmissionReadiness.Evaluate(facts).Rules.Single(r => r.Key == key);

    [Fact]
    public void Every_rule_passes_on_a_complete_draft_and_the_request_is_ready()
    {
        var result = SubmissionReadiness.Evaluate(Ready());
        Assert.True(result.Ready);
        Assert.All(result.Rules, r => Assert.True(r.Passed, r.Key));
        Assert.All(result.Rules, r => Assert.Null(r.Message));
    }

    [Fact]
    public void The_rules_are_in_checklist_order_with_their_steps()
    {
        Assert.Equal(
            [
                (ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails),
                (ReadinessRuleKeys.ServiceCoverage, ReadinessSteps.ServiceCoverage),
                (ReadinessRuleKeys.ClinicSchedule, ReadinessSteps.ClinicSchedule),
                (ReadinessRuleKeys.ClinicActive, ReadinessSteps.ClinicSchedule),
                (ReadinessRuleKeys.RequiredDocuments, ReadinessSteps.ReviewAttach),
                (ReadinessRuleKeys.SlotAvailable, ReadinessSteps.ClinicSchedule),
                (ReadinessRuleKeys.CompanyRequirements, ReadinessSteps.ServiceCoverage),
                (ReadinessRuleKeys.RemarksLength, ReadinessSteps.ReviewAttach),
            ],
            SubmissionReadiness.Evaluate(Ready()).Rules.Select(r => (r.Key, r.Step)));
    }

    [Fact]
    public void Request_details_fail_with_any_step_1_error()
    {
        var rule = Rule(Ready() with { RequestDetailsErrors = Errors(MedicalRequestFields.TargetCompletionDate) }, ReadinessRuleKeys.RequestDetails);
        Assert.False(rule.Passed);
        Assert.Equal(RequestDetailsRule.Message, rule.Message);
    }

    [Fact]
    public void Service_coverage_fails_with_any_step_2_error()
    {
        Assert.False(Rule(Ready() with { ServiceCoverageErrors = Errors(ServiceCoverageFields.OtherServiceText) }, ReadinessRuleKeys.ServiceCoverage).Passed);
    }

    [Fact]
    public void Clinic_schedule_fails_with_a_step_3_error_but_not_for_step_2_being_incomplete()
    {
        Assert.False(Rule(Ready() with { ClinicScheduleErrors = Errors(ClinicScheduleFields.ScheduleWarningsAcknowledged) }, ReadinessRuleKeys.ClinicSchedule).Passed);
        Assert.True(Rule(Ready() with { ClinicScheduleErrors = Errors(ClinicScheduleFields.ServiceTypeIds) }, ReadinessRuleKeys.ClinicSchedule).Passed);
    }

    [Fact]
    public void Clinic_active_passes_only_for_an_active_accredited_clinic_offering_every_service()
    {
        Assert.True(Rule(Ready(), ReadinessRuleKeys.ClinicActive).Passed);
        Assert.Equal(ClinicActiveRule.NoClinic, Rule(Ready() with { Clinic = null }, ReadinessRuleKeys.ClinicActive).Message);
        Assert.False(Rule(Ready() with { Clinic = Clinic(active: false) }, ReadinessRuleKeys.ClinicActive).Passed);
        Assert.False(Rule(Ready() with { Clinic = Clinic(accredited: false) }, ReadinessRuleKeys.ClinicActive).Passed);
        Assert.Equal(ClinicActiveRule.Unavailable, Rule(Ready() with { ServiceTypeIds = [Peme, 99] }, ReadinessRuleKeys.ClinicActive).Message);
    }

    [Theory]
    [InlineData(ChosenSlotStatus.Available, true, null)]
    [InlineData(ChosenSlotStatus.NotChosen, false, SlotAvailableRule.NotChosen)]
    [InlineData(ChosenSlotStatus.Full, false, SlotAvailableRule.Full)]
    [InlineData(ChosenSlotStatus.Past, false, SlotAvailableRule.Past)]
    [InlineData(ChosenSlotStatus.NotASlot, false, SlotAvailableRule.NotASlot)]
    public void Slot_available_follows_the_chosen_slot(ChosenSlotStatus slot, bool passed, string? message)
    {
        var rule = Rule(Ready() with { Slot = slot }, ReadinessRuleKeys.SlotAvailable);
        Assert.Equal(passed, rule.Passed);
        Assert.Equal(message, rule.Message);
    }

    [Fact]
    public void Required_documents_report_the_counts_and_what_is_missing()
    {
        var passed = Rule(Ready(), ReadinessRuleKeys.RequiredDocuments);
        Assert.True(passed.Passed);
        Assert.Equal((2, 2), (passed.Attached, passed.Required));

        var failed = Rule(Ready() with { RequiredDocuments = Documents(passport: false) }, ReadinessRuleKeys.RequiredDocuments);
        Assert.False(failed.Passed);
        Assert.Equal((1, 2), (failed.Attached, failed.Required));
        Assert.Equal([Passport.Code], failed.Missing);
        Assert.Equal("Attach the required documents: Valid ID / Passport.", failed.Message);
    }

    [Fact]
    public void Nothing_required_passes()
    {
        Assert.True(Rule(Ready() with { RequiredDocuments = RequiredDocumentsView.None }, ReadinessRuleKeys.RequiredDocuments).Passed);
    }

    [Theory]
    [InlineData(ServiceCoverageFields.PackageId, false)]
    [InlineData(ServiceCoverageFields.CoverageType, false)]
    [InlineData(ServiceCoverageFields.CompanySharePercent, false)]
    [InlineData(ServiceCoverageFields.OtherServiceText, true)]
    public void Company_requirements_follow_the_package_and_coverage_rules_only(string field, bool passed)
    {
        Assert.Equal(passed, Rule(Ready() with { ServiceCoverageErrors = Errors(field) }, ReadinessRuleKeys.CompanyRequirements).Passed);
    }

    [Fact]
    public void Remarks_up_to_500_characters_pass_and_longer_fail()
    {
        Assert.True(Rule(Ready() with { Remarks = new string('x', 500) }, ReadinessRuleKeys.RemarksLength).Passed);
        Assert.True(Rule(Ready() with { Remarks = null }, ReadinessRuleKeys.RemarksLength).Passed);
        Assert.True(Rule(Ready() with { Remarks = "  " + new string('x', 500) + "  " }, ReadinessRuleKeys.RemarksLength).Passed);
        Assert.False(Rule(Ready() with { Remarks = new string('x', 501) }, ReadinessRuleKeys.RemarksLength).Passed);
    }

    [Fact]
    public void One_failed_rule_makes_the_request_not_ready()
    {
        var result = SubmissionReadiness.Evaluate(Ready() with { Slot = ChosenSlotStatus.Full });
        Assert.False(result.Ready);
        Assert.Equal([ReadinessRuleKeys.SlotAvailable], result.Failed.Select(r => r.Key));
    }

    // The service: facts gathered from the saved draft with each step's own rules.

    private sealed class FakeDrafts : IMedicalRequestDraftStore
    {
        public MedicalRequestDraftView? View { get; set; } = new(
            DraftId, "MR-2026-002001", MedicalRequestStage.Draft, 12, MedicalRequestKind.MedicalService, null,
            new CrewReference(55, "Santos, Jhiron D."), new NamedReference(Peme, "PEME"), null, MedicalRequestPriority.Standard,
            new NamedReference(4, "Crewing"), new DateOnly(2026, 3, 31), "Saved remarks", Now, null);

        public DraftReferenceFacts References { get; set; } = new(true, MedicalRequestType.Peme, true, true);

        public Task<DateOnly> GetClientTodayAsync(CancellationToken cancellationToken) => Task.FromResult(Friday);

        public Task<DraftReferenceFacts> CheckReferencesAsync(ParsedDraft draft, CancellationToken cancellationToken) => Task.FromResult(References);

        public Task<DraftSaved> CreateAsync(MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DraftUpdateOutcome> UpdateAsync(int id, uint version, MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken) => Task.FromResult(View);

        public Task<DraftDiscardOutcome> DiscardAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeCoverage : IServiceCoverageStore
    {
        public ServiceCoverageView View { get; set; } = new(
            [new SelectedServiceView(Peme, "PEME", "PEME")], null, new NamedReference(PackageId, "Standard PEME Package"),
            CoverageType.CompanyCovered, null, false, true);

        public ServiceCoverageFacts Facts { get; set; } = new(
            Peme, new Dictionary<int, bool> { [Peme] = false }, new PackageFacts(PackageId, true, Peme, [Peme]), true, null);

        public Task<ServiceCoverageFacts?> GetFactsAsync(int draftId, ParsedServiceCoverage parsed, CancellationToken cancellationToken) =>
            Task.FromResult<ServiceCoverageFacts?>(Facts);

        public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ServiceCoverageDetails details, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ServiceCoverageView?> GetViewAsync(int draftId, CancellationToken cancellationToken) => Task.FromResult<ServiceCoverageView?>(View);
    }

    private sealed class FakeSchedule : IClinicScheduleStore
    {
        public StoredClinicSchedule? Stored { get; set; } = new(Clinic(), Monday, new TimeOnly(9, 0), Manila, false, Draft());

        public SlotBookings Bookings { get; set; } = SlotBookings.None;

        public Task<DraftScheduleFacts?> GetDraftFactsAsync(int draftId, CancellationToken cancellationToken) => Task.FromResult(Stored?.Draft);

        public Task<ClinicFacts?> GetClinicAsync(int clinicId, CancellationToken cancellationToken) => Task.FromResult(Stored?.Clinic);

        public Task<IReadOnlyList<ClinicFacts>> ListOfferedClinicsAsync(IReadOnlyCollection<int> serviceTypeIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<SlotBookings> CountBookingsAsync(
            IReadOnlyCollection<int> clinicIds, DateOnly from, DateOnly to, int? excludeDraftId, CancellationToken cancellationToken) => Task.FromResult(Bookings);

        public Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ClinicScheduleDetails details, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<StoredClinicSchedule?> GetStoredAsync(int draftId, CancellationToken cancellationToken) => Task.FromResult(Stored);
    }

    private sealed record Stores(FakeDrafts Drafts, FakeCoverage Coverage, FakeSchedule Schedule, FakeStore Attachments)
    {
        public SubmissionReadinessService Service => new(Drafts, Coverage, Schedule, Attachments, new FixedClock(), Settings);
    }

    private static Stores Complete()
    {
        var attachments = new FakeStore();
        attachments.Attach(CrewInfo);
        attachments.Attach(Passport);
        return new Stores(new FakeDrafts(), new FakeCoverage(), new FakeSchedule(), attachments);
    }

    [Fact]
    public async Task A_complete_saved_draft_is_ready()
    {
        var result = await Complete().Service.CheckAsync(DraftId, CancellationToken.None);
        Assert.NotNull(result);
        Assert.True(result.Ready, string.Join("; ", result.Failed.Select(r => $"{r.Key}: {r.Message}")));
    }

    [Fact]
    public async Task A_draft_that_isnt_visible_has_no_readiness()
    {
        var stores = Complete();
        stores.Drafts.View = null;
        Assert.Null(await stores.Service.CheckAsync(DraftId, CancellationToken.None));
    }

    [Fact]
    public async Task A_target_date_now_in_the_past_fails_the_request_details()
    {
        var stores = Complete();
        stores.Drafts.View = stores.Drafts.View! with { TargetCompletionDate = Friday.AddDays(-1) };
        var result = (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!;
        Assert.Equal([ReadinessRuleKeys.RequestDetails], result.Failed.Select(r => r.Key));
    }

    [Fact]
    public async Task A_crew_member_deactivated_since_fails_the_request_details()
    {
        var stores = Complete();
        stores.Drafts.References = stores.Drafts.References with { CrewMemberAvailable = false };
        Assert.Contains(ReadinessRuleKeys.RequestDetails, (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!.Failed.Select(r => r.Key));
    }

    [Fact]
    public async Task A_package_that_is_no_longer_active_fails_step_2_and_the_company_rules()
    {
        var stores = Complete();
        stores.Coverage.Facts = stores.Coverage.Facts with { Package = new PackageFacts(PackageId, false, Peme, [Peme]) };
        var failed = (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!.Failed.Select(r => r.Key).ToList();
        Assert.Contains(ReadinessRuleKeys.ServiceCoverage, failed);
        Assert.Contains(ReadinessRuleKeys.CompanyRequirements, failed);
    }

    [Fact]
    public async Task A_slot_booked_full_by_others_since_fails_only_the_slot_rule()
    {
        var stores = Complete();
        stores.Schedule.Bookings = Bookings((Monday, new TimeOnly(9, 0), 2));
        var result = (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!;
        Assert.Equal([ReadinessRuleKeys.SlotAvailable], result.Failed.Select(r => r.Key));
        Assert.Equal(SlotAvailableRule.Full, result.Failed.Single().Message);
    }

    [Fact]
    public async Task A_slot_on_a_day_now_past_fails_as_past()
    {
        var stores = Complete();
        stores.Schedule.Stored = stores.Schedule.Stored! with { AppointmentDate = Friday.AddDays(-3) };
        var result = (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!;
        Assert.Equal(SlotAvailableRule.Past, result.Rules.Single(r => r.Key == ReadinessRuleKeys.SlotAvailable).Message);
    }

    [Fact]
    public async Task A_time_the_clinic_no_longer_offers_fails_as_not_a_slot()
    {
        var stores = Complete();
        stores.Schedule.Stored = stores.Schedule.Stored! with { AppointmentStartTime = new TimeOnly(12, 30) };
        var result = (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!;
        Assert.Equal(SlotAvailableRule.NotASlot, result.Rules.Single(r => r.Key == ReadinessRuleKeys.SlotAvailable).Message);
    }

    [Fact]
    public async Task A_clinic_deactivated_since_fails_the_clinic_rule()
    {
        var stores = Complete();
        stores.Schedule.Stored = stores.Schedule.Stored! with { Clinic = Clinic(active: false) };
        Assert.Contains(ReadinessRuleKeys.ClinicActive, (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!.Failed.Select(r => r.Key));
    }

    [Fact]
    public async Task No_schedule_yet_fails_the_schedule_clinic_and_slot_rules()
    {
        var stores = Complete();
        stores.Schedule.Stored = new StoredClinicSchedule(null, null, null, null, false, Draft());
        var failed = (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!.Failed.Select(r => r.Key).ToList();
        Assert.Equal([ReadinessRuleKeys.ClinicSchedule, ReadinessRuleKeys.ClinicActive, ReadinessRuleKeys.SlotAvailable], failed);
    }

    [Fact]
    public async Task An_unacknowledged_warning_fails_the_schedule_rule()
    {
        var stores = Complete();
        // A target date before the results: the turnaround warning applies and isn't acknowledged.
        stores.Schedule.Stored = stores.Schedule.Stored! with { Draft = Draft(target: Monday) };
        Assert.Contains(ReadinessRuleKeys.ClinicSchedule, (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!.Failed.Select(r => r.Key));
    }

    [Fact]
    public async Task A_missing_required_document_fails_only_that_rule()
    {
        var stores = Complete();
        stores.Attachments.Attachments.RemoveAll(a => a.DocumentType.Id == Passport.Id);
        var result = (await stores.Service.CheckAsync(DraftId, CancellationToken.None))!;
        Assert.Equal([ReadinessRuleKeys.RequiredDocuments], result.Failed.Select(r => r.Key));
    }

    [Fact]
    public async Task Remarks_about_to_be_saved_are_judged_instead_of_the_saved_ones()
    {
        var stores = Complete();
        var result = (await stores.Service.CheckAsync(DraftId, new string('x', 501), CancellationToken.None))!;
        Assert.Equal([ReadinessRuleKeys.RemarksLength], result.Failed.Select(r => r.Key));
    }
}
