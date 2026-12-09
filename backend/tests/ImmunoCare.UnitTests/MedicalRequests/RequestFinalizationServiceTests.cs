using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// Finalize &amp; Release and its options (medical-request-detail.md, section 13, F2, F3, F4, F8, F9): the checks,
/// their order and what is saved. Results recorded on 15 December 2026; "now" is 16 December, 10:00 Manila.
/// </summary>
public sealed class RequestFinalizationServiceTests
{
    private const int RequestId = 1949;
    private const int PurposeId = 2;
    private const int PackageId = 7;
    private const int Hr = 52;
    private const string KeyText = "9a8b7c6d-5e4f-4a3b-8c2d-1e0f9a8b7c6d";
    private static readonly Guid Key = Guid.Parse(KeyText);
    private static readonly DateTimeOffset Now = new(2026, 12, 16, 2, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly OneYear = new(2027, 12, 15);

    private const string Certificate = StandardDocumentTypes.ClearanceCertificateCode;
    private const string Assessment = StandardDocumentTypes.FitToWorkAssessmentCode;

    /// <summary>The PEME seed (F4): the certificate when cleared, the assessment for every outcome; and a package row.</summary>
    private static readonly FinalRequirementFacts[] Requirements =
    [
        new(PurposeId, null, Certificate, "Medical Clearance Certificate", ClearedOnly: true),
        new(PurposeId, null, Assessment, "Fit-to-Work Assessment", ClearedOnly: false),
        new(99, null, "VACCINATION_RECORD", "Vaccination Record", ClearedOnly: false),
    ];

    private static readonly FinalDocumentState[] AllDocuments =
    [
        new(501, StandardDocumentTypes.MedicalExamReportCode, DocumentStage.MedicalExamination, LinkedToResults: true),
        new(502, Certificate, DocumentStage.ResultsClearance, LinkedToResults: true),
        new(503, Assessment, DocumentStage.ResultsClearance, LinkedToResults: false),
    ];

    private static FinalizeState ForReview(MedicalClearance? clearance = MedicalClearance.Cleared, uint version = 45, IReadOnlyList<FinalDocumentState>? documents = null) => new(
        RequestId, MedicalRequestStage.ForReview, version, ClientId: 3, CrewMemberId: 458, PurposeId, PackageId, clearance,
        clearance is MedicalClearance.Cleared or MedicalClearance.ConditionallyCleared ? OneYear : null, documents ?? AllDocuments);

    private static (RequestFinalizationService Service, FakeStore Store) Service(
        FinalizeState? state, bool canFinalize = true, bool canViewClearance = true, bool clinical = false, bool canApprove = false)
    {
        var store = new FakeStore(state);
        var granted = new List<string>();
        if (canFinalize)
        {
            granted.Add(Permissions.MedicalRequestsFinalize);
        }

        if (canViewClearance)
        {
            granted.Add(Permissions.MedicalRequestsViewClearance);
        }

        if (clinical)
        {
            granted.Add(Permissions.MedicalRequestsViewClinicalDocuments);
        }

        if (canApprove)
        {
            granted.Add(Permissions.MedicalRequestsApprove);
        }

        return (new RequestFinalizationService(store, new FakeUser(Hr), new FakePermissions([.. granted]), new FixedClock(Now)), store);
    }

    private static Task<FinalizeCommandResult> Finalize(RequestFinalizationService service, FinalizeInput input, string? key = KeyText) =>
        service.FinalizeAsync(RequestId, input, key, CancellationToken.None);

    private static FinalizeInput Input(uint? version = 45, string? note = null, string? disposition = null) => new(version, note, disposition);

    // ---- Each outcome ----

    [Fact]
    public async Task Cleared_IsFinalized_WithAnOutboxEventOfIdsAndCodesOnly()
    {
        var (service, store) = Service(ForReview(), canApprove: true);

        var result = await Finalize(service, Input(note: "  Released to the crewing team.  "));

        Assert.Equal(FinalizeOutcome.Done, result.Outcome);
        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Completed, 46), result.Result);
        var (record, outbox) = store.FinalizedWith!.Value;
        Assert.Equal(new FinalizationRecord(Hr, Now, "Released to the crewing team.", null, Key), record);
        Assert.Equal((MedicalRequestCompletedEvent.Type, 1), (outbox.Type, outbox.PayloadVersion));
        Assert.Equal(
            """{"requestId":1949,"clientId":3,"crewMemberId":458,"clearance":"Cleared","validUntil":"2027-12-15","readiness":"ReadyForOnboarding","finalizedAt":"2026-12-16T02:00:00+00:00"}""",
            outbox.Payload);
        Assert.Equal((Hr, true), store.AskedAs);
    }

    [Fact]
    public async Task ConditionallyCleared_IsFinalized_ReadyWithRestrictions()
    {
        var (service, store) = Service(ForReview(MedicalClearance.ConditionallyCleared));

        var result = await Finalize(service, Input());

        Assert.Equal(FinalizeOutcome.Done, result.Outcome);
        Assert.Contains("\"readiness\":\"ReadyWithRestrictions\"", store.FinalizedWith!.Value.Outbox.Payload, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NotCleared_IsFinalized_WithItsDisposition_AndNeedsNoCertificate()
    {
        // Not Cleared needs only the assessment: the certificate row is cleared only.
        var (service, store) = Service(ForReview(MedicalClearance.NotCleared, documents: [AllDocuments[0], AllDocuments[2]]));

        var result = await Finalize(service, Input(disposition: "replacement-requested"));

        Assert.Equal(FinalizeOutcome.Done, result.Outcome);
        var (record, outbox) = store.FinalizedWith!.Value;
        Assert.Equal("replacement-requested", record.DispositionCode);
        Assert.Equal(
            """{"requestId":1949,"clientId":3,"crewMemberId":458,"clearance":"NotCleared","validUntil":null,"readiness":"NotReady","finalizedAt":"2026-12-16T02:00:00+00:00"}""",
            outbox.Payload);
    }

    [Fact]
    public async Task Pending_IsRefused_ResultsPending()
    {
        var (service, store) = Service(ForReview(MedicalClearance.Pending));

        var result = await Finalize(service, Input());

        Assert.Equal((FinalizeOutcome.ResultsPending, FinalizeCodes.ResultsPending), (result.Outcome, result.Code));
        Assert.Null(store.FinalizedWith);
    }

    // ---- Documents (F4) ----

    [Fact]
    public async Task AMissingFinalDocument_IsRefused_WithTheMissingTypes()
    {
        // The assessment isn't there; the certificate is, because it is linked to the results.
        var (service, store) = Service(ForReview(documents: [AllDocuments[0], AllDocuments[1]]));

        var result = await Finalize(service, Input());

        Assert.Equal((FinalizeOutcome.DocumentsMissing, FinalizeCodes.FinalDocumentsMissing), (result.Outcome, result.Code));
        Assert.Equal([Assessment], result.Missing);
        Assert.Null(store.FinalizedWith);
    }

    [Fact]
    public async Task ADocumentUploadedBeforeTheResults_AndNotLinked_DoesNotCount()
    {
        var early = new FinalDocumentState(504, Assessment, DocumentStage.MedicalExamination, LinkedToResults: false);
        var (service, _) = Service(ForReview(documents: [AllDocuments[0], AllDocuments[1], early]));

        var result = await Finalize(service, Input());

        Assert.Equal([Assessment], result.Missing);
    }

    // ---- Disposition and closing note (F9) ----

    [Fact]
    public async Task NotCleared_WithoutADisposition_IsInvalid()
    {
        var (service, store) = Service(ForReview(MedicalClearance.NotCleared));

        var result = await Finalize(service, Input());

        Assert.Equal(FinalizeOutcome.Invalid, result.Outcome);
        Assert.Equal([RequestFinalizationService.DispositionRequired], result.Errors![FinalizeFields.DispositionCode]);
        Assert.Null(store.FinalizedWith);
    }

    [Fact]
    public async Task ADisposition_ForAnotherOutcome_OrUnknown_IsInvalid()
    {
        var notApplicable = await Finalize(Service(ForReview()).Service, Input(disposition: "reassigned"));
        var unknown = await Finalize(Service(ForReview(MedicalClearance.NotCleared)).Service, Input(disposition: "fired"));

        Assert.Equal([RequestFinalizationService.DispositionNotApplicable], notApplicable.Errors![FinalizeFields.DispositionCode]);
        Assert.Equal([RequestFinalizationService.DispositionUnavailable], unknown.Errors![FinalizeFields.DispositionCode]);
    }

    [Fact]
    public async Task AClosingNoteOver500Characters_IsInvalid_BeforeTheLock()
    {
        var (service, store) = Service(ForReview());

        var result = await Finalize(service, Input(note: new string('a', 501)));

        Assert.Equal([RequestFinalizationService.ClosingNoteTooLong], result.Errors![FinalizeFields.ClosingNote]);
        Assert.False(store.Began);
    }

    // ---- The checks' order ----

    [Fact]
    public async Task AMissingKey_IsInvalid_BeforeAnythingElse()
    {
        var (service, store) = Service(ForReview(), canFinalize: false);

        var result = await Finalize(service, Input(version: null), key: "not-a-key");

        Assert.Equal((FinalizeOutcome.Invalid, SchedulingCodes.IdempotencyKey), (result.Outcome, result.Code));
        Assert.False(store.Began);
    }

    [Theory]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task WithoutThePermission_OrTheOutcome_ItIsForbidden(bool canFinalize, bool canViewClearance, bool clinical)
    {
        var (service, store) = Service(ForReview(), canFinalize, canViewClearance, clinical);

        var result = await Finalize(service, Input());

        Assert.Equal(FinalizeOutcome.Forbidden, result.Outcome);
        Assert.False(store.Began);
    }

    [Fact]
    public async Task ClinicalAccess_IncludesTheOutcome()
    {
        var (service, _) = Service(ForReview(), canViewClearance: false, clinical: true);

        Assert.Equal(FinalizeOutcome.Done, (await Finalize(service, Input())).Outcome);
    }

    [Fact]
    public async Task AnInvisibleRequest_IsNotFound()
    {
        var (service, _) = Service(null);

        Assert.Equal(FinalizeOutcome.NotFound, (await Finalize(service, Input())).Outcome);
    }

    [Fact]
    public async Task TheSameKey_OnTheFinalizedRequest_IsReplayed_BeforeTheClosedGuard()
    {
        var (service, store) = Service(ForReview(version: 46) with { Stage = MedicalRequestStage.Completed });
        store.Keys[Key] = KeyUse.Finalize;

        var result = await Finalize(service, Input());

        Assert.Equal(FinalizeOutcome.Replayed, result.Outcome);
        Assert.Equal(new DecisionResult(RequestId, MedicalRequestStage.Completed, 46), result.Result);
        Assert.Null(store.FinalizedWith);
    }

    [Fact]
    public async Task AKeyUsedForAnotherChange_IsReused()
    {
        var (service, store) = Service(ForReview());
        store.Keys[Key] = KeyUse.RecordResults;

        var result = await Finalize(service, Input());

        Assert.Equal((FinalizeOutcome.KeyReused, SchedulingCodes.IdempotencyKeyReused), (result.Outcome, result.Code));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed)]
    [InlineData(MedicalRequestStage.Rejected)]
    [InlineData(MedicalRequestStage.Cancelled)]
    public async Task AClosedRequest_IsRequestClosed_BeforeTheVersion(MedicalRequestStage stage)
    {
        var (service, store) = Service(ForReview(version: 50) with { Stage = stage });

        var result = await Finalize(service, Input());

        Assert.Equal((FinalizeOutcome.WrongStatus, ClosedRequests.Code, stage), (result.Outcome, result.Code, result.Status!.Value));
        Assert.Null(store.FinalizedWith);
    }

    [Fact]
    public async Task NotInResultsAndClearance_OrWithoutResults_IsNotForReview()
    {
        var inExamination = await Finalize(Service(ForReview() with { Stage = MedicalRequestStage.InProgress }).Service, Input());
        var older = await Finalize(Service(ForReview(clearance: null)).Service, Input());

        Assert.Equal((FinalizeOutcome.WrongStatus, FinalizeCodes.NotForReview, MedicalRequestStage.InProgress),
            (inExamination.Outcome, inExamination.Code, inExamination.Status!.Value));
        Assert.Equal((FinalizeOutcome.WrongStatus, FinalizeCodes.NotForReview), (older.Outcome, older.Code));
    }

    [Fact]
    public async Task TheVersion_IsCheckedBeforeTheOutcome_TheOutcomeBeforeTheDocuments_AndTheDocumentsBeforeTheDisposition()
    {
        var staleAndPending = await Finalize(Service(ForReview(MedicalClearance.Pending, version: 44)).Service, Input());
        var pendingAndMissing = await Finalize(Service(ForReview(MedicalClearance.Pending, documents: [])).Service, Input());
        var missingAndNoDisposition = await Finalize(Service(ForReview(MedicalClearance.NotCleared, documents: [])).Service, Input());

        Assert.Equal(FinalizeOutcome.StaleVersion, staleAndPending.Outcome);
        Assert.Equal(FinalizeOutcome.ResultsPending, pendingAndMissing.Outcome);
        Assert.Equal(FinalizeOutcome.DocumentsMissing, missingAndNoDisposition.Outcome);
    }

    // ---- Options ----

    [Fact]
    public async Task Options_ListTheRequirements_TheReasons_AndTheTeam()
    {
        var (service, _) = Service(ForReview(MedicalClearance.NotCleared, documents: [AllDocuments[0]]));

        var options = await service.OptionsAsync(RequestId, CancellationToken.None);

        Assert.NotNull(options);
        Assert.Equal([new FinalRequirementView(new DocumentTypeReference(Assessment, "Fit-to-Work Assessment"), false)], options.Requirements);
        Assert.Equal(["replacement-requested", "other"], options.DispositionReasons.Select(r => r.Code));
        Assert.Equal((ReceivingTeams.Default, true, 500), (options.ReceivingTeam, options.DispositionRequired, options.ClosingNoteMaxLength));
    }

    [Fact]
    public async Task Options_ForACleared_Request_MarkTheMetDocuments()
    {
        var (service, _) = Service(ForReview());

        var options = await service.OptionsAsync(RequestId, CancellationToken.None);

        Assert.Equal([(Certificate, true, (int?)502), (Assessment, true, 503)], options!.Requirements.Select(r => (r.DocumentType.Code, r.Met, r.DocumentId)));
        Assert.False(options.DispositionRequired);
    }

    [Fact]
    public async Task Options_WithoutThePermission_OrResults_AreNotFound()
    {
        Assert.Null(await Service(ForReview(), canFinalize: false).Service.OptionsAsync(RequestId, CancellationToken.None));
        Assert.Null(await Service(ForReview(), canViewClearance: false).Service.OptionsAsync(RequestId, CancellationToken.None));
        Assert.Null(await Service(ForReview(clearance: null)).Service.OptionsAsync(RequestId, CancellationToken.None));
    }

    private sealed class FakeStore(FinalizeState? state) : IRequestFinalizationStore, IRequestFinalizationSession
    {
        public bool Began { get; private set; }

        public (int UserId, bool CanApprove)? AskedAs { get; private set; }

        public Dictionary<Guid, KeyUse> Keys { get; } = [];

        public (FinalizationRecord Record, OutboxEvent Outbox)? FinalizedWith { get; private set; }

        public FinalizeState State => state!;

        public Task<IRequestFinalizationSession?> BeginAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Began = true;
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult<IRequestFinalizationSession?>(state?.Id == requestId ? this : null);
        }

        public Task<FinalizeOptionsData?> OptionsAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken) =>
            Task.FromResult(state?.Id == requestId
                ? new FinalizeOptionsData(
                    state.PurposeId, state.PackageId, state.Clearance, Requirements, state.Documents,
                    [new("replacement-requested", "Replacement requested"), new("other", "Other")], null)
                : null);

        public Task<KeyUse?> KeyUseAsync(Guid idempotencyKey, CancellationToken cancellationToken) =>
            Task.FromResult(Keys.TryGetValue(idempotencyKey, out var use) ? use : (KeyUse?)null);

        public Task<IReadOnlyList<FinalRequirementFacts>> RequirementsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FinalRequirementFacts>>(Requirements);

        public Task<bool> IsActiveDispositionAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(code is "replacement-requested" or "reassigned" or "contract-withdrawn" or "other");

        public Task<uint> FinalizeAsync(FinalizationRecord record, OutboxEvent outbox, CancellationToken cancellationToken)
        {
            FinalizedWith = (record, outbox);
            return Task.FromResult(state!.Version + 1);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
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
