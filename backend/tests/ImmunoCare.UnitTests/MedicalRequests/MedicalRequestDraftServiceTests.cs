using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

public sealed class MedicalRequestDraftServiceTests
{
    private sealed class FakeStore : IMedicalRequestDraftStore
    {
        public DraftReferenceFacts Facts { get; set; } = MedicalRequestDraftValidatorTests.AllFound;

        public DraftUpdateOutcome UpdateOutcome { get; set; } = new(DraftSaveOutcome.Saved, new DraftSaved(7, "MR-2026-000007", MedicalRequestStage.Draft, 2));

        public MedicalRequestDraftDetails? Created { get; private set; }

        public uint? UpdatedVersion { get; private set; }

        public int ReferenceChecks { get; private set; }

        public Task<DateOnly> GetClientTodayAsync(CancellationToken cancellationToken) => Task.FromResult(MedicalRequestDraftTests.Today);

        public Task<DraftReferenceFacts> CheckReferencesAsync(ParsedDraft draft, CancellationToken cancellationToken)
        {
            ReferenceChecks++;
            return Task.FromResult(Facts);
        }

        public Task<DraftSaved> CreateAsync(MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken)
        {
            Created = details;
            return Task.FromResult(new DraftSaved(7, "MR-2026-000007", MedicalRequestStage.Draft, 1));
        }

        public Task<DraftUpdateOutcome> UpdateAsync(int id, uint version, MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken)
        {
            UpdatedVersion = version;
            return Task.FromResult(UpdateOutcome);
        }

        public Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken) => Task.FromResult<MedicalRequestDraftView?>(null);

        public DraftDiscardOutcome DiscardOutcome { get; set; } = new(DraftSaveOutcome.Saved, []);

        public Task<DraftDiscardOutcome> DiscardAsync(int id, CancellationToken cancellationToken) => Task.FromResult(DiscardOutcome);
    }

    [Fact]
    public async Task Discard_RemovesTheDeletedDraftsFiles_AndNothingWhenItIsRefused()
    {
        var storage = new AttachmentServiceTests.FakeStorage();
        var store = new FakeStore { DiscardOutcome = DraftDiscardOutcome.Refused(DraftSaveOutcome.NotADraft) };
        var service = new MedicalRequestDraftService(store, storage);

        Assert.Equal(DraftSaveOutcome.NotADraft, (await service.DiscardAsync(7, CancellationToken.None)).Outcome);
        Assert.Empty(storage.Deleted);

        store.DiscardOutcome = new DraftDiscardOutcome(DraftSaveOutcome.Saved, ["1/2026/12/a", "1/2026/12/b"]);
        Assert.Equal(DraftSaveOutcome.Saved, (await service.DiscardAsync(7, CancellationToken.None)).Outcome);
        Assert.Equal(["1/2026/12/a", "1/2026/12/b"], storage.Deleted);
    }

    [Fact]
    public async Task Create_SavesAValidDraft_WithThePurposesReportingType()
    {
        var store = new FakeStore { Facts = MedicalRequestDraftValidatorTests.AllFound with { PurposeReportingType = MedicalRequestType.SpecialExam } };

        var result = await new MedicalRequestDraftService(store, new AttachmentServiceTests.FakeStorage()).CreateAsync(MedicalRequestDraftValidatorTests.Valid(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Saved, result.Outcome);
        Assert.Equal("MR-2026-000007", result.Saved!.RequestNumber);
        Assert.Equal(MedicalRequestType.SpecialExam, store.Created!.ReportingType);
    }

    [Fact]
    public async Task Create_WithShapeErrors_DoesNotLookAnythingUp()
    {
        var store = new FakeStore();

        var result = await new MedicalRequestDraftService(store, new AttachmentServiceTests.FakeStorage()).CreateAsync(
            MedicalRequestDraftValidatorTests.Valid() with { Priority = null }, CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(MedicalRequestFields.Priority));
        Assert.Equal(0, store.ReferenceChecks);
        Assert.Null(store.Created);
    }

    [Fact]
    public async Task Create_WithAnUnavailableCrewMember_SavesNothing()
    {
        var store = new FakeStore { Facts = MedicalRequestDraftValidatorTests.AllFound with { CrewMemberAvailable = false } };

        var result = await new MedicalRequestDraftService(store, new AttachmentServiceTests.FakeStorage()).CreateAsync(MedicalRequestDraftValidatorTests.Valid(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
        Assert.Equal(MedicalRequestDraftValidator.CrewMemberUnavailable, Assert.Single(result.Errors![MedicalRequestFields.CrewMemberId]));
        Assert.Null(store.Created);
    }

    [Fact]
    public async Task Update_PassesTheVersion_AndReportsTheStoresOutcome()
    {
        var store = new FakeStore { UpdateOutcome = new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion) };

        var result = await new MedicalRequestDraftService(store, new AttachmentServiceTests.FakeStorage()).UpdateAsync(
            7, MedicalRequestDraftValidatorTests.Valid() with { Version = 884213 }, CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.StaleVersion, result.Outcome);
        Assert.Equal(884213u, store.UpdatedVersion);
    }

    [Fact]
    public async Task Update_WithoutAVersion_IsInvalid()
    {
        var store = new FakeStore();

        var result = await new MedicalRequestDraftService(store, new AttachmentServiceTests.FakeStorage()).UpdateAsync(7, MedicalRequestDraftValidatorTests.Valid(), CancellationToken.None);

        Assert.Equal(DraftSaveOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(MedicalRequestFields.Version));
        Assert.Null(store.UpdatedVersion);
    }
}
