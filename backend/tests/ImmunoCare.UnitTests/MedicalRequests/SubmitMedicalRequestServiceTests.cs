using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>
/// The submission command (section 14.5) over a fake store: the order of its checks, the readiness gate, the
/// attestation, idempotent replays, and that a refused attempt commits nothing.
/// </summary>
public sealed class SubmitMedicalRequestServiceTests
{
    private const int DraftId = 1924;
    private const int UserId = 12;
    private const string Key = "3f0c8a52-9d1e-4b7a-a2f4-5c6d7e8f9a01";
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 9, 30, 12, TimeSpan.Zero);
    private static readonly DateOnly Date = new(2027, 2, 19);
    private static readonly TimeOnly Time = new(9, 0);

    private readonly FakeStore store = new();
    private readonly FakeReadiness readiness = new();

    public SubmitMedicalRequestServiceTests() => readiness.OnCheck = () => store.Session?.Steps.Add("readiness");

    private SubmitMedicalRequestService Service(int? userId = UserId) =>
        new(store, readiness, new FakeDrafts(), new FakeUser(userId), new ClinicScheduleTestData.FixedClock(Now));

    private Task<SubmitResult> Submit(uint? version = 5, bool? attested = true, string? key = Key, string? reason = null) =>
        Service().SubmitAsync(DraftId, new SubmitInput(version, attested, reason), key, CancellationToken.None);

    private static SubmissionState Draft() =>
        new(DraftId, "MR-2026-000231", MedicalRequestStage.Draft, 5, null, null, null, null, 7, Date, Time);

    private static SubmissionState Submitted(string key = Key) => Draft() with
    {
        Stage = MedicalRequestStage.PendingApproval,
        Version = 9,
        IdempotencyKey = Guid.Parse(key),
        SubmissionNumber = "IMC-REQ-2026-000001",
        SubmittedAt = Now,
        ReadinessSnapshot = SubmissionReadinessSnapshot.From(FakeReadiness.Ready(), Now).ToJson(),
    };

    [Fact]
    public async Task AReadyDraft_IsSubmitted_InOneCommit()
    {
        var result = await Submit();

        Assert.Equal(SubmitOutcome.Submitted, result.Outcome);
        var submitted = result.Submitted!;
        Assert.Equal(DraftId, submitted.Id);
        Assert.Equal("IMC-REQ-2026-000001", submitted.RequestNumber);
        Assert.Equal("MR-2026-000231", submitted.DraftNumber);
        Assert.Equal(MedicalRequestStage.PendingApproval, submitted.Status);
        Assert.Equal(Now, submitted.SubmittedAt);
        Assert.Equal(6u, submitted.Version);
        Assert.True(submitted.Readiness!.Ready);
        Assert.Null(result.Refusal);

        var session = store.Session!;
        Assert.Equal((7, Date, Time), session.LockedSlot);
        Assert.Equal(2026, session.NumberYear);
        Assert.True(session.Disposed);
        var (details, submittedEvent) = session.Committed!.Value;
        Assert.Equal(new SubmissionDetails("IMC-REQ-2026-000001", Now, UserId, true, Guid.Parse(Key), details.ReadinessSnapshot), details);
        Assert.Equal(submitted.Readiness.ToJson(), details.ReadinessSnapshot);
        Assert.Equal(
            new MedicalRequestSubmittedEvent(DraftId, 3, 7, 458, UserId, Now, [41, 42]).ToJson(), submittedEvent.ToJson());
    }

    [Fact]
    public async Task TheSlotIsLocked_BeforeReadinessCountsTheBookings()
    {
        await Submit();

        Assert.Equal(["lock-slot", "readiness", "duplicates", "number", "commit"], store.Session!.Steps);
    }

    [Fact]
    public async Task ADraftWithoutAnAppointment_TakesNoSlotLock_AndFailsReadiness()
    {
        store.State = Draft() with { ClinicId = null, AppointmentDate = null, AppointmentStartTime = null };
        readiness.Result = FakeReadiness.Failing((ReadinessRuleKeys.SlotAvailable, SlotAvailableRule.NotChosen), (ReadinessRuleKeys.ClinicActive, ClinicActiveRule.NoClinic));

        var result = await Submit();

        Assert.Equal(SubmitOutcome.NotReady, result.Outcome);
        Assert.Null(store.Session!.LockedSlot);
        Assert.Null(store.Session.Committed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-uuid")]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    public async Task TheIdempotencyKey_IsRequired(string? key)
    {
        var result = await Submit(key: key);

        Assert.Equal(SubmitOutcome.Invalid, result.Outcome);
        Assert.Equal(SubmissionCodes.IdempotencyKey, result.Code);
        Assert.Equal([SubmitMedicalRequestService.IdempotencyKeyRequired], result.Errors![SubmissionFields.IdempotencyKey]);
        Assert.Null(store.Session);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(null)]
    public async Task TheAttestation_IsRequired_AndARefusalIsReported(bool? attested)
    {
        var result = await Submit(attested: attested);

        Assert.Equal(SubmitOutcome.Invalid, result.Outcome);
        Assert.Equal(SubmissionCodes.AttestationRequired, result.Code);
        Assert.Equal([SubmitMedicalRequestService.AttestationRequired], result.Errors![SubmissionFields.Attested]);
        Assert.Equal("draft 1924: attestation-required", result.Refusal);
        Assert.Null(store.Session);
    }

    [Fact]
    public async Task TheVersion_IsRequired()
    {
        var result = await Submit(version: null);

        Assert.Equal(SubmitOutcome.Invalid, result.Outcome);
        Assert.True(result.Errors!.ContainsKey(SubmissionFields.Version));
        Assert.Null(store.Session);
    }

    [Fact]
    public async Task AStaleVersion_IsRefused_UnderTheLock()
    {
        var result = await Submit(version: 4);

        Assert.Equal(SubmitOutcome.StaleVersion, result.Outcome);
        Assert.Null(store.Session!.Committed);
        Assert.True(store.Session.Disposed);
        Assert.Empty(readiness.Calls);
    }

    [Fact]
    public async Task SomeoneElsesRequest_IsNotFound()
    {
        store.State = null;

        Assert.Equal(SubmitOutcome.NotFound, (await Submit()).Outcome);
    }

    [Fact]
    public async Task WithoutASignedInUser_NothingIsFound()
    {
        var result = await Service(userId: null).SubmitAsync(DraftId, new SubmitInput(5, true), Key, CancellationToken.None);

        Assert.Equal(SubmitOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task ARetryWithTheSameKey_GetsTheOriginalAnswer_WithoutLockingOrChecking()
    {
        var first = await Submit();
        store.State = Submitted();
        store.Session = null;

        // The retry's body no longer matters: not its version, not even its attestation.
        var replay = await Submit(version: 1, attested: false);

        Assert.Equal(SubmitOutcome.Replayed, replay.Outcome);
        var original = first.Submitted!;
        var again = replay.Submitted!;
        Assert.Equal(
            (original.Id, original.RequestNumber, original.DraftNumber, original.Status, original.SubmittedAt),
            (again.Id, again.RequestNumber, again.DraftNumber, again.Status, again.SubmittedAt));
        Assert.Equal(original.Readiness!.ToJson(), again.Readiness!.ToJson());
        Assert.Equal(9u, again.Version);
        Assert.Null(store.Session);
    }

    [Fact]
    public async Task ADoubleClick_ThatWaitedOnTheLock_IsAReplay()
    {
        store.LockedState = Submitted();

        var result = await Submit();

        Assert.Equal(SubmitOutcome.Replayed, result.Outcome);
        Assert.Equal("IMC-REQ-2026-000001", result.Submitted!.RequestNumber);
        Assert.Null(store.Session!.Committed);
        Assert.Empty(readiness.Calls);
    }

    [Fact]
    public async Task ADifferentKey_OnASubmittedRequest_IsNotADraft()
    {
        store.State = Submitted("9b2d4c6e-1a3f-4e5d-8c7b-6a5f4e3d2c1b");

        Assert.Equal(SubmitOutcome.NotADraft, (await Submit()).Outcome);
        Assert.Null(store.Session);
    }

    [Fact]
    public async Task ASecondTab_WithAnotherKey_IsNotADraft_UnderTheLock()
    {
        store.LockedState = Submitted("9b2d4c6e-1a3f-4e5d-8c7b-6a5f4e3d2c1b");

        Assert.Equal(SubmitOutcome.NotADraft, (await Submit()).Outcome);
        Assert.Null(store.Session!.Committed);
    }

    [Fact]
    public async Task ARequestPastDraft_WithoutAKey_IsNotADraft()
    {
        // Demo requests were never submitted through Step 5: they have no key.
        store.State = Draft() with { Stage = MedicalRequestStage.Scheduled };

        Assert.Equal(SubmitOutcome.NotADraft, (await Submit()).Outcome);
    }

    [Fact]
    public async Task FailedReadiness_SavesNothing_AndReportsEveryFailedRule()
    {
        readiness.Result = FakeReadiness.Failing(
            (ReadinessRuleKeys.RequiredDocuments, "Attach the required documents: Vaccination Record."),
            (ReadinessRuleKeys.SlotAvailable, SlotAvailableRule.Full));

        var result = await Submit();

        Assert.Equal(SubmitOutcome.NotReady, result.Outcome);
        Assert.Equal(SubmissionCodes.NotReady, result.Code);
        Assert.Equal(["Attach the required documents: Vaccination Record.", SlotAvailableRule.Full], result.Errors![SubmissionFields.Readiness]);
        Assert.Same(readiness.Result, result.Readiness);
        Assert.Equal("draft 1924: not-ready (required-documents, slot-available)", result.Refusal);
        Assert.Null(store.Session!.Committed);
        Assert.Null(store.Session.NumberYear);
        Assert.True(store.Session.Disposed);
    }

    [Fact]
    public async Task AFullSlot_Alone_IsSlotTaken()
    {
        readiness.Result = FakeReadiness.Failing((ReadinessRuleKeys.SlotAvailable, SlotAvailableRule.Full));

        var result = await Submit();

        Assert.Equal(SubmitOutcome.SlotTaken, result.Outcome);
        Assert.Equal(SubmissionCodes.SlotTaken, result.Code);
        Assert.Equal([SubmitMedicalRequestService.SlotTakenMessage], result.Errors![SubmissionFields.AppointmentStartTime]);
        Assert.Equal("draft 1924: slot-taken", result.Refusal);
        Assert.NotNull(result.Readiness);
        Assert.Null(store.Session!.Committed);
    }

    [Theory]
    [InlineData(SlotAvailableRule.Past)]
    [InlineData(SlotAvailableRule.NotASlot)]
    public async Task APastOrWithdrawnSlot_IsNotReady_NotSlotTaken(string message)
    {
        readiness.Result = FakeReadiness.Failing((ReadinessRuleKeys.SlotAvailable, message));

        Assert.Equal(SubmitOutcome.NotReady, (await Submit()).Outcome);
    }

    private static readonly OpenRequests OneOpen = new(
        [new(1900, "IMC-REQ-2026-000900", MedicalRequestStage.InProgress, "HealthFirst", Date, Time)], Hidden: 1);

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public async Task AnotherOpenRequest_WithoutAReason_IsADuplicate_AndSavesNothing(string? reason)
    {
        store.Open = OneOpen;

        var result = await Submit(reason: reason);

        Assert.Equal((SubmitOutcome.Duplicate, SubmissionCodes.DuplicateRequest), (result.Outcome, result.Code));
        Assert.Same(OneOpen, result.Duplicates);
        Assert.Equal([SubmitMedicalRequestService.DuplicateReasonRequired], result.Errors![SubmissionFields.DuplicateReason]);
        Assert.Equal("draft 1924: duplicate-request", result.Refusal);
        Assert.Null(store.Session!.Committed);
        Assert.Equal(["lock-slot", "readiness", "duplicates"], store.Session.Steps);
    }

    [Fact]
    public async Task AnotherOpenRequest_WithAReason_IsSubmitted_KeepingTheReason()
    {
        store.Open = OneOpen;

        Assert.Equal(SubmitOutcome.Submitted, (await Submit(reason: "  The first one will be cancelled.  ")).Outcome);
        Assert.Equal("The first one will be cancelled.", store.Session!.Committed!.Value.Details.DuplicateReason);
    }

    [Fact]
    public async Task AReason_WhenNothingElseIsOpen_IsNotKept()
    {
        Assert.Equal(SubmitOutcome.Submitted, (await Submit(reason: "Not needed")).Outcome);
        Assert.Null(store.Session!.Committed!.Value.Details.DuplicateReason);
    }

    [Fact]
    public async Task AReasonOver500Characters_IsInvalid()
    {
        var result = await Submit(reason: new string('x', 501));

        Assert.Equal(SubmitOutcome.Invalid, result.Outcome);
        Assert.Equal([SubmitMedicalRequestService.DuplicateReasonTooLong], result.Errors![SubmissionFields.DuplicateReason]);
        Assert.Null(store.Session);
    }

    [Fact]
    public async Task TheReadinessCheck_IsTheSavedDraftsOwn()
    {
        await Submit();

        Assert.Equal([DraftId], readiness.Calls);
    }

    [Fact]
    public void TheSnapshot_KeepsKeysAndCounts_NotMessages()
    {
        var check = new ReadinessResult(false,
        [
            ReadinessRuleResult.Pass(ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails),
            new(ReadinessRuleKeys.RequiredDocuments, ReadinessSteps.ReviewAttach, false, "Attach the required documents: Vaccination Record.")
            {
                Attached = 3, Required = 4, Missing = ["VACCINATION_RECORD"],
            },
        ]);

        var json = SubmissionReadinessSnapshot.From(check, Now).ToJson();

        Assert.DoesNotContain("Attach the required documents", json, StringComparison.Ordinal);
        Assert.DoesNotContain("VACCINATION_RECORD", json, StringComparison.Ordinal);
        Assert.Contains("\"schemaVersion\":1", json, StringComparison.Ordinal);
        var read = SubmissionReadinessSnapshot.FromJson(json)!;
        Assert.Equal(new ReadinessSnapshotRule(ReadinessRuleKeys.RequiredDocuments, ReadinessSteps.ReviewAttach, false, 3, 4), read.Rules[1]);
        Assert.Null(SubmissionReadinessSnapshot.FromJson("not json"));
        Assert.Null(SubmissionReadinessSnapshot.FromJson(null));
    }

    [Fact]
    public void TheOutboxEvent_CarriesIdsOnly()
    {
        var json = new MedicalRequestSubmittedEvent(DraftId, 3, 7, 458, UserId, Now, [41]).ToJson();

        Assert.Equal(
            "{\"medicalRequestId\":1924,\"clientId\":3,\"clinicId\":7,\"crewMemberId\":458,\"submittedBy\":12,"
            + "\"submittedAt\":\"2026-12-07T09:30:12+00:00\",\"attachmentIds\":[41]}",
            json);
    }

    private sealed class FakeStore : ISubmissionStore
    {
        public SubmissionState? State { get; set; } = Draft();

        /// <summary>What the row lock reads, when it differs from <see cref="State"/> (another submission won the race).</summary>
        public SubmissionState? LockedState { get; set; }

        public OpenRequests Open { get; set; } = OpenRequests.None;

        public FakeSession? Session { get; set; }

        public Task<SubmissionState?> FindAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult(requestId == DraftId ? State : null);

        public Task<ISubmissionSession?> BeginAsync(int requestId, CancellationToken cancellationToken)
        {
            if (requestId != DraftId || (LockedState ?? State) is not { } state)
            {
                return Task.FromResult<ISubmissionSession?>(null);
            }

            Session = new FakeSession(state, Open);
            return Task.FromResult<ISubmissionSession?>(Session);
        }
    }

    private sealed class FakeSession(SubmissionState state, OpenRequests open) : ISubmissionSession
    {
        public SubmissionState State { get; } = state;

        public List<string> Steps { get; } = [];

        public (int, DateOnly, TimeOnly)? LockedSlot { get; private set; }

        public int? NumberYear { get; private set; }

        public (SubmissionDetails Details, MedicalRequestSubmittedEvent Event)? Committed { get; private set; }

        public bool Disposed { get; private set; }

        public Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken)
        {
            Steps.Add("lock-slot");
            LockedSlot = (clinicId, date, startTime);
            return Task.CompletedTask;
        }

        public Task<OpenRequests> OtherOpenRequestsAsync(CancellationToken cancellationToken)
        {
            Steps.Add("duplicates");
            return Task.FromResult(open);
        }

        public Task<string> NextSubmissionNumberAsync(int year, CancellationToken cancellationToken)
        {
            Steps.Add("number");
            NumberYear = year;
            return Task.FromResult(SubmissionNumber.Format(year, 1));
        }

        public Task<IReadOnlyList<int>> IncludedAttachmentIdsAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<int>>([41, 42]);

        public Task<(int ClientId, int CrewMemberId)> OwnerAsync(CancellationToken cancellationToken) => Task.FromResult((3, 458));

        public Task<uint> CommitAsync(SubmissionDetails details, MedicalRequestSubmittedEvent submitted, CancellationToken cancellationToken)
        {
            Steps.Add("commit");
            Committed = (details, submitted);
            return Task.FromResult(State.Version + 1);
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class FakeReadiness : ISubmissionReadiness
    {
        public ReadinessResult Result { get; set; } = Ready();

        public List<int> Calls { get; } = [];

        public Action? OnCheck { get; set; }

        public static ReadinessResult Ready() => new(true,
        [
            ReadinessRuleResult.Pass(ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails),
            new(ReadinessRuleKeys.RequiredDocuments, ReadinessSteps.ReviewAttach, true, null) { Attached = 4, Required = 4, Missing = [] },
            ReadinessRuleResult.Pass(ReadinessRuleKeys.SlotAvailable, ReadinessSteps.ClinicSchedule),
        ]);

        public static ReadinessResult Failing(params (string Key, string Message)[] failures) => new(
            false,
            [
                ReadinessRuleResult.Pass(ReadinessRuleKeys.RequestDetails, ReadinessSteps.RequestDetails),
                .. failures.Select(f => new ReadinessRuleResult(f.Key, ReadinessSteps.ClinicSchedule, false, f.Message)),
            ]);

        public Task<ReadinessResult?> CheckAsync(int draftId, CancellationToken cancellationToken)
        {
            Calls.Add(draftId);
            OnCheck?.Invoke();
            return Task.FromResult<ReadinessResult?>(Result);
        }

        public Task<ReadinessResult?> CheckAsync(int draftId, string? remarks, CancellationToken cancellationToken) =>
            throw new NotSupportedException("Submission checks the saved remarks.");
    }

    private sealed class FakeDrafts : IMedicalRequestDraftStore
    {
        public Task<DateOnly> GetClientTodayAsync(CancellationToken cancellationToken) => Task.FromResult(new DateOnly(2026, 12, 7));

        public Task<DraftReferenceFacts> CheckReferencesAsync(ParsedDraft draft, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DraftSaved> CreateAsync(MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DraftUpdateOutcome> UpdateAsync(int id, uint version, MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DraftDiscardOutcome> DiscardAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeUser(int? userId) : ICurrentUser
    {
        public int? UserId => userId;
    }
}
