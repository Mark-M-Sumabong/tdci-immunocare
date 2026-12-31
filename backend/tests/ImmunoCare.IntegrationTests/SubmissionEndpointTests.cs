using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Api.Controllers;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Create Medical Request Step 5, Module 3: the submit and confirmation endpoints with the real submission service
/// over an in-memory submission store (row and slot locks as semaphores; no database), permission checks, the access
/// log of refusals and views, and the post-submit lock of the draft endpoints. The real locks and rows are covered by
/// the database tests (SubmissionTests).
/// </summary>
public sealed class SubmissionEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Owner = 7;
    private const int Client = 1;
    private const int DraftId = 2001;
    private const int OtherDraftId = 2002;
    private const int CrewMemberId = FakeAttachmentStore.CrewMember;
    private const uint Version = 884213;

    private static readonly SubmissionKeys Slot = new(7, new DateOnly(2027, 2, 20), new TimeOnly(9, 0));

    private readonly SubmissionWorld world = new();
    private readonly FakeAttachmentStore attachments = new(DraftId) { IsDraft = false };

    private WebApplicationFactory<Program> Host() =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<ISubmissionStore>(sp => new WorldSubmissionStore(
                world, sp.GetRequiredService<ICurrentUser>(), sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<ISubmissionConfirmationStore>(sp => new WorldConfirmationStore(
                world, sp.GetRequiredService<ICurrentUser>(), sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<ISubmissionReadiness>(_ => new WorldReadiness(world));
            services.AddScoped<IMedicalRequestDraftStore>(_ => new NoDrafts());
            services.AddScoped<IAttachmentStore>(_ => attachments);
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient Submitter(WebApplicationFactory<Program> host, int userId = Owner, int clientId = Client) =>
        host.CreateClient().SignedInAs(
            userId, clientId, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsSubmit);

    private static Task<HttpResponseMessage> Submit(HttpClient client, int id = DraftId, Guid? key = null, uint version = Version, bool? attested = true, string? duplicateReason = null)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, $"{Base}/drafts/{id}/submit")
        {
            Content = JsonContent.Create(new { version, attested, duplicateReason }),
        };
        if (key is { } value)
        {
            message.Headers.Add("Idempotency-Key", value.ToString());
        }

        return client.SendAsync(message);
    }

    private static async Task<JsonElement> Body(HttpResponseMessage response, HttpStatusCode status)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Dictionary<string, string[]> Errors(JsonElement problem) =>
        problem.GetProperty("errors").EnumerateObject()
            .ToDictionary(e => e.Name, e => e.Value.EnumerateArray().Select(m => m.GetString()!).ToArray());

    private void ReadyDraft(int id = DraftId, int owner = Owner) => world.Add(id, owner, Client, Slot);

    [Fact]
    public async Task Submit_Succeeds_WithTheFinalNumber_History_AndOneOutboxMessage()
    {
        ReadyDraft();
        using var host = Host();
        using var client = Submitter(host);

        var body = await Body(await Submit(client, key: Guid.NewGuid()), HttpStatusCode.OK);

        Assert.Equal(DraftId, body.GetProperty("id").GetInt32());
        Assert.Equal("IMC-REQ-2026-000001", body.GetProperty("requestNumber").GetString());
        Assert.Equal($"MR-2026-{DraftId:000000}", body.GetProperty("draftNumber").GetString());
        Assert.Equal("PendingApproval", body.GetProperty("status").GetString());
        Assert.Equal(Version + 1, body.GetProperty("version").GetUInt32());
        var readiness = body.GetProperty("readiness");
        Assert.True(readiness.GetProperty("ready").GetBoolean());
        Assert.Equal(1, readiness.GetProperty("schemaVersion").GetInt32());

        var request = world.Get(DraftId);
        Assert.Equal(MedicalRequestStage.PendingApproval, request.Stage);
        var change = Assert.Single(request.History);
        Assert.Equal((MedicalRequestStage?)MedicalRequestStage.Draft, change.FromStatus);
        Assert.Equal(MedicalRequestStage.PendingApproval, change.ToStatus);
        var message = Assert.Single(world.Outbox);
        Assert.Equal(DraftId, message.MedicalRequestId);
        Assert.Equal(CrewMemberId, message.CrewMemberId);
        Assert.Equal(Owner, message.SubmittedBy);
        Assert.Equal([31, 32], message.AttachmentIds);
        // A success is audited by the change history in its transaction, not as a refusal.
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.SubmitRefused);
    }

    [Fact]
    public async Task NotReady_Is400_WithEveryRule_SavesNothing_AndIsLogged()
    {
        ReadyDraft();
        world.MissingDocuments = true;
        using var host = Host();
        using var client = Submitter(host);

        var problem = await Body(await Submit(client, key: Guid.NewGuid()), HttpStatusCode.BadRequest);

        Assert.Equal(SubmissionCodes.NotReady, problem.GetProperty("code").GetString());
        Assert.Equal([RequiredDocumentsMessage()], Errors(problem)[SubmissionFields.Readiness]);
        var rules = problem.GetProperty("readiness").GetProperty("rules").EnumerateArray().ToList();
        Assert.Contains(rules, r => r.GetProperty("key").GetString() == ReadinessRuleKeys.RequiredDocuments && !r.GetProperty("passed").GetBoolean());
        Assert.Contains(rules, r => r.GetProperty("key").GetString() == ReadinessRuleKeys.RequestDetails && r.GetProperty("passed").GetBoolean());
        AssertNothingSaved();
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.SubmitRefused, entry.Event);
        Assert.Equal($"draft {DraftId}: not-ready (required-documents)", entry.Detail);
    }

    [Fact]
    public async Task SlotTakenSinceStep3_Is409_OnTheTime_AndIsLogged()
    {
        ReadyDraft();
        world.BookElsewhere(Slot);
        using var host = Host();
        using var client = Submitter(host);

        var problem = await Body(await Submit(client, key: Guid.NewGuid()), HttpStatusCode.Conflict);

        Assert.Equal(SubmissionCodes.SlotTaken, problem.GetProperty("code").GetString());
        Assert.Equal([SubmitMedicalRequestService.SlotTakenMessage], Errors(problem)[SubmissionFields.AppointmentStartTime]);
        Assert.False(problem.GetProperty("readiness").GetProperty("ready").GetBoolean());
        AssertNothingSaved();
        Assert.Equal($"draft {DraftId}: slot-taken", Assert.Single(Log(host).Entries).Detail);
    }

    [Fact]
    public async Task TwoDrafts_ForTheLastPlace_OnlyOneIsSubmitted()
    {
        ReadyDraft(DraftId);
        ReadyDraft(OtherDraftId);
        world.HoldSlotLock = true;
        using var host = Host();
        using var first = Submitter(host);
        using var second = Submitter(host);

        var submits = new[] { Submit(first, DraftId, Guid.NewGuid()), Submit(second, OtherDraftId, Guid.NewGuid()) };
        var responses = await Task.WhenAll(submits);

        Assert.Equal(
            [HttpStatusCode.OK, HttpStatusCode.Conflict],
            responses.Select(r => r.StatusCode).Order());
        Assert.Single(world.Outbox);
        Assert.Equal(1, world.BookedFor(Slot));
    }

    [Fact]
    public async Task TheSameKey_AnswersTheFirstResultAgain_WithoutSubmittingTwice()
    {
        ReadyDraft();
        using var host = Host();
        using var client = Submitter(host);
        var key = Guid.NewGuid();

        var first = await (await Submit(client, key: key)).Content.ReadAsStringAsync();
        // A replay's body no longer matters: the old version and no attestation are ignored.
        var again = await Submit(client, key: key, attested: false);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("true", Assert.Single(again.Headers.GetValues(SubmissionController.ReplayedHeader)));
        Assert.Equal(first, await again.Content.ReadAsStringAsync());
        Assert.Single(world.Outbox);
        Assert.Single(world.Get(DraftId).History);
    }

    [Fact]
    public async Task ANewKey_AfterSubmission_IsNotADraft()
    {
        ReadyDraft();
        using var host = Host();
        using var client = Submitter(host);
        await Submit(client, key: Guid.NewGuid());

        var problem = await Body(await Submit(client, key: Guid.NewGuid(), version: Version + 1), HttpStatusCode.Conflict);

        Assert.Equal(MedicalRequestsController.NotADraftCode, problem.GetProperty("code").GetString());
        Assert.Single(world.Outbox);
    }

    [Fact]
    public async Task AStaleVersion_Is409_AndSavesNothing()
    {
        ReadyDraft();
        using var host = Host();
        using var client = Submitter(host);

        var problem = await Body(await Submit(client, key: Guid.NewGuid(), version: Version - 1), HttpStatusCode.Conflict);

        Assert.Equal(MedicalRequestsController.StaleVersionCode, problem.GetProperty("code").GetString());
        AssertNothingSaved();
    }

    [Fact]
    public async Task WithoutAKey_Is400()
    {
        ReadyDraft();
        using var host = Host();
        using var client = Submitter(host);

        var problem = await Body(await Submit(client), HttpStatusCode.BadRequest);

        Assert.Equal(SubmissionCodes.IdempotencyKey, problem.GetProperty("code").GetString());
        Assert.Contains(SubmissionFields.IdempotencyKey, Errors(problem).Keys);
        AssertNothingSaved();
    }

    [Fact]
    public async Task WithoutTheAttestation_Is400_AndIsLogged()
    {
        ReadyDraft();
        using var host = Host();
        using var client = Submitter(host);

        var problem = await Body(await Submit(client, key: Guid.NewGuid(), attested: false), HttpStatusCode.BadRequest);

        Assert.Equal(SubmissionCodes.AttestationRequired, problem.GetProperty("code").GetString());
        Assert.Equal([SubmitMedicalRequestService.AttestationRequired], Errors(problem)[SubmissionFields.Attested]);
        AssertNothingSaved();
        Assert.Equal($"draft {DraftId}: attestation-required", Assert.Single(Log(host).Entries).Detail);
    }

    [Fact]
    public async Task AnotherOpenRequest_Is409_WithWhatIsOpen_AndTheReasonSubmits()
    {
        ReadyDraft();
        world.Open = new OpenRequests([new(77, "IMC-REQ-2026-000077", MedicalRequestStage.InProgress, "HealthFirst", new DateOnly(2027, 1, 4), new TimeOnly(9, 0))], 1);
        using var host = Host();
        using var client = Submitter(host);

        var problem = await Body(await Submit(client, key: Guid.NewGuid()), HttpStatusCode.Conflict);

        Assert.Equal(SubmissionCodes.DuplicateRequest, problem.GetProperty("code").GetString());
        Assert.Equal([SubmitMedicalRequestService.DuplicateReasonRequired], Errors(problem)[SubmissionFields.DuplicateReason]);
        var duplicates = problem.GetProperty("duplicates");
        Assert.Equal(1, duplicates.GetProperty("hidden").GetInt32());
        var open = Assert.Single(duplicates.GetProperty("requests").EnumerateArray());
        Assert.Equal((77, "IMC-REQ-2026-000077", "InProgress"), (open.GetProperty("id").GetInt32(), open.GetProperty("requestNumber").GetString(), open.GetProperty("status").GetString()));
        AssertNothingSaved();
        Assert.Equal($"draft {DraftId}: duplicate-request", Assert.Single(Log(host).Entries).Detail);

        Assert.Equal(HttpStatusCode.OK, (await Submit(client, key: Guid.NewGuid(), duplicateReason: "The first will be cancelled.")).StatusCode);
    }

    [Fact]
    public async Task ARefusal_ThatCanNotBeLogged_IsStillTheAnswer()
    {
        ReadyDraft();
        world.MissingDocuments = true;
        using var host = Host();
        using var client = Submitter(host);
        Log(host).FailWith = new InvalidOperationException("The access log is unreachable.");

        var response = await Submit(client, key: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        AssertNothingSaved();
    }

    public static TheoryData<string> DraftReads => new()
    {
        $"{Base}/drafts/{DraftId}",
        $"{Base}/drafts/{DraftId}/readiness",
        $"{Base}/drafts/{DraftId}/attachments",
        $"{Base}/drafts/{DraftId}/required-documents",
        $"{Base}/drafts/{DraftId}/attachments/31/content",
    };

    [Theory]
    [MemberData(nameof(DraftReads))]
    public async Task AfterSubmission_TheDraftReads_Are409_WithTheRequest(string path)
    {
        ReadyDraft();
        using var host = Host();
        using var client = Submitter(host);
        await Submit(client, key: Guid.NewGuid());

        var problem = await Body(await client.GetAsync(path), HttpStatusCode.Conflict);

        Assert.Equal(MedicalRequestsController.NotADraftCode, problem.GetProperty("code").GetString());
        Assert.Equal(409, problem.GetProperty("status").GetInt32());
        var request = problem.GetProperty("request");
        Assert.Equal(DraftId, request.GetProperty("id").GetInt32());
        Assert.Equal("PendingApproval", request.GetProperty("status").GetString());
        // Nothing of the submitted request was served or logged as viewed.
        Assert.DoesNotContain(Log(host).Entries, e => e.Event != AccessEvents.SubmitRefused);
    }

    [Theory]
    [MemberData(nameof(DraftReads))]
    public async Task AnotherUsersSubmittedRequest_StaysNotFound(string path)
    {
        ReadyDraft();
        using var host = Host();
        await Submit(Submitter(host), key: Guid.NewGuid());
        using var colleague = Submitter(host, userId: 8);

        var response = await colleague.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task AnotherCompany_CanNeitherSubmit_NorSeeTheConfirmation()
    {
        ReadyDraft();
        using var host = Host();
        // The same user id in another client: the query filter hides the request.
        using var stranger = Submitter(host, clientId: 2);

        Assert.Equal(HttpStatusCode.NotFound, (await Submit(stranger, key: Guid.NewGuid())).StatusCode);
        await Submit(Submitter(host), key: Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync($"{Base}/{DraftId}/confirmation")).StatusCode);
        Assert.Single(world.Outbox);
    }

    [Fact]
    public async Task WithoutSubmit_IsForbidden_Logged_AndTouchesNothing()
    {
        ReadyDraft();
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(Owner, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

        var response = await Submit(client, key: Guid.NewGuid());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(0, world.Calls);
        var entry = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, entry.Event);
        Assert.EndsWith("needs medical-requests.submit", entry.Detail);
    }

    [Fact]
    public async Task WithoutCreate_SubmitIsForbidden()
    {
        ReadyDraft();
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(Owner, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsSubmit);

        Assert.Equal(HttpStatusCode.Forbidden, (await Submit(client, key: Guid.NewGuid())).StatusCode);
        Assert.Equal(0, world.Calls);
    }

    [Fact]
    public async Task WithoutView_TheConfirmationIsForbidden()
    {
        using var host = Host();
        using var client = host.CreateClient().SignedInAs(Owner, Client, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsSubmit);

        var response = await client.GetAsync($"{Base}/{DraftId}/confirmation");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.EndsWith("needs medical-requests.view", Assert.Single(Log(host).Entries).Detail);
    }

    [Fact]
    public async Task TheConfirmation_NeedsOnlyView_ShowsTheTimeline_AndIsLogged()
    {
        ReadyDraft();
        using var host = Host();
        await Submit(Submitter(host), key: Guid.NewGuid());
        using var viewer = host.CreateClient().SignedInAs(Owner, Client, Permissions.MedicalRequestsView);

        var body = await Body(await viewer.GetAsync($"{Base}/{DraftId}/confirmation"), HttpStatusCode.OK);

        Assert.Equal("IMC-REQ-2026-000001", body.GetProperty("requestNumber").GetString());
        Assert.Equal("PendingApproval", body.GetProperty("status").GetString());
        Assert.Equal(CrewMemberId, body.GetProperty("crewMember").GetProperty("id").GetInt32());
        Assert.Equal("09:00", body.GetProperty("appointment").GetProperty("startTime").GetString());
        var timeline = body.GetProperty("timeline").EnumerateArray()
            .Select(t => (t.GetProperty("key").GetString(), t.GetProperty("state").GetString(), t.GetProperty("at").ValueKind != JsonValueKind.Null))
            .ToList();
        Assert.Equal(
            [
                (RequestMilestones.Created, "completed", true),
                (RequestMilestones.Approved, "current", false),
                (RequestMilestones.ClinicScheduled, "upcoming", false),
                (RequestMilestones.MedicalExamination, "upcoming", false),
                (RequestMilestones.ResultsClearance, "upcoming", false),
                (RequestMilestones.FitToWork, "upcoming", false),
            ],
            timeline);
        Assert.Equal(WhatsNextItems.All, body.GetProperty("whatsNext").EnumerateArray().Select(k => k.GetString()!));
        Assert.True(body.GetProperty("readiness").GetProperty("ready").GetBoolean());
        var viewed = Assert.Single(Log(host).Entries, e => e.Event == AccessEvents.MedicalRequestViewed);
        Assert.Equal(SubjectTypes.CrewMember, viewed.SubjectType);
        Assert.Equal([CrewMemberId], viewed.SubjectIds!);
    }

    [Fact]
    public async Task TheConfirmation_OfADraft_IsNotFound()
    {
        ReadyDraft();
        using var host = Host();

        var response = await Submitter(host).GetAsync($"{Base}/{DraftId}/confirmation");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Empty(Log(host).Entries);
    }

    [Fact]
    public async Task TheConfirmation_IsNotShown_WhenItCanNotBeLogged()
    {
        ReadyDraft();
        using var host = Host();
        using var client = Submitter(host);
        await Submit(client, key: Guid.NewGuid());
        Log(host).FailWith = new InvalidOperationException("The access log is unreachable.");

        var response = await client.GetAsync($"{Base}/{DraftId}/confirmation");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("IMC-REQ", await response.Content.ReadAsStringAsync());
    }

    private void AssertNothingSaved()
    {
        Assert.All(world.All, r => Assert.Equal(MedicalRequestStage.Draft, r.Stage));
        Assert.All(world.All, r => Assert.Empty(r.History));
        Assert.Empty(world.Outbox);
    }

    private static string RequiredDocumentsMessage() =>
        SubmissionReadiness.Evaluate(WorldReadiness.Facts(ChosenSlotStatus.Available, documentsReady: false))
            .Failed.Single().Message!;

    // ---- The in-memory world -------------------------------------------------------------------------------

    private sealed record SubmissionKeys(int ClinicId, DateOnly Date, TimeOnly Time);

    private sealed class StoredRequest(int id, int owner, int clientId, SubmissionKeys slot)
    {
        public int Id { get; } = id;
        public int Owner { get; } = owner;
        public int ClientId { get; } = clientId;
        public SubmissionKeys Slot { get; } = slot;
        public SemaphoreSlim RowLock { get; } = new(1, 1);
        public MedicalRequestStage Stage { get; set; } = MedicalRequestStage.Draft;
        public uint Version { get; set; } = SubmissionEndpointTests.Version;
        public Guid? Key { get; set; }
        public string? Number { get; set; }
        public DateTimeOffset? SubmittedAt { get; set; }
        public string? Snapshot { get; set; }
        public List<StatusChangeView> History { get; } = [];

        public string DraftNumber => $"MR-2026-{Id:000000}";

        public SubmissionState State() => new(
            Id, DraftNumber, Stage, Version, Key, Number, SubmittedAt, Snapshot, Slot.ClinicId, Slot.Date, Slot.Time);
    }

    /// <summary>The requests, the slot's bookings (capacity 1), the outbox and the IMC-REQ counter.</summary>
    private sealed class SubmissionWorld
    {
        private readonly object gate = new();
        private readonly Dictionary<int, StoredRequest> requests = [];
        private readonly Dictionary<SubmissionKeys, int> bookedElsewhere = [];
        private readonly Dictionary<SubmissionKeys, SemaphoreSlim> slotLocks = [];
        private int counter;
        private int calls;

        public bool MissingDocuments { get; set; }

        /// <summary>Keeps the slot lock a moment, so a parallel submission really waits for it.</summary>
        public bool HoldSlotLock { get; set; }

        public List<MedicalRequestSubmittedEvent> Outbox { get; } = [];

        public int Calls => calls;

        public IReadOnlyList<StoredRequest> All
        {
            get
            {
                lock (gate)
                {
                    return [.. requests.Values];
                }
            }
        }

        public void Touch() => Interlocked.Increment(ref calls);

        public void Add(int id, int owner, int clientId, SubmissionKeys slot)
        {
            lock (gate)
            {
                requests[id] = new StoredRequest(id, owner, clientId, slot);
            }
        }

        public StoredRequest Get(int id)
        {
            lock (gate)
            {
                return requests[id];
            }
        }

        public StoredRequest? Visible(int id, int? userId, int? clientId)
        {
            lock (gate)
            {
                return requests.TryGetValue(id, out var request) && request.Owner == userId && request.ClientId == clientId ? request : null;
            }
        }

        public void BookElsewhere(SubmissionKeys slot)
        {
            lock (gate)
            {
                bookedElsewhere[slot] = bookedElsewhere.GetValueOrDefault(slot) + 1;
            }
        }

        public int BookedFor(SubmissionKeys slot, int? except = null)
        {
            lock (gate)
            {
                return bookedElsewhere.GetValueOrDefault(slot)
                    + requests.Values.Count(r => r.Slot == slot && r.Stage != MedicalRequestStage.Draft && r.Id != except);
            }
        }

        public SemaphoreSlim SlotLock(SubmissionKeys slot)
        {
            lock (gate)
            {
                if (!slotLocks.TryGetValue(slot, out var semaphore))
                {
                    slotLocks[slot] = semaphore = new SemaphoreSlim(1, 1);
                }

                return semaphore;
            }
        }

        public OpenRequests Open { get; set; } = OpenRequests.None;

        public string NextNumber(int year) => SubmissionNumber.Format(year, Interlocked.Increment(ref counter));

        public void Commit(StoredRequest request, SubmissionDetails details, MedicalRequestSubmittedEvent submitted)
        {
            lock (gate)
            {
                request.Stage = MedicalRequestStage.PendingApproval;
                request.Version++;
                request.Key = details.IdempotencyKey;
                request.Number = details.SubmissionNumber;
                request.SubmittedAt = details.SubmittedAt;
                request.Snapshot = details.ReadinessSnapshot;
                request.History.Add(new StatusChangeView(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, details.SubmittedAt));
                Outbox.Add(submitted);
            }
        }
    }

    private sealed class WorldSubmissionStore(SubmissionWorld world, ICurrentUser user, ICurrentClient client) : ISubmissionStore
    {
        public Task<SubmissionState?> FindAsync(int requestId, CancellationToken cancellationToken)
        {
            world.Touch();
            return Task.FromResult(world.Visible(requestId, user.UserId, client.ClientId)?.State());
        }

        public async Task<ISubmissionSession?> BeginAsync(int requestId, CancellationToken cancellationToken)
        {
            world.Touch();
            if (world.Visible(requestId, user.UserId, client.ClientId) is not { } request)
            {
                return null;
            }

            await request.RowLock.WaitAsync(cancellationToken);
            return new Session(world, request);
        }

        private sealed class Session(SubmissionWorld world, StoredRequest request) : ISubmissionSession
        {
            private SemaphoreSlim? slotLock;

            public SubmissionState State { get; } = request.State();

            public async Task LockSlotAsync(int clinicId, DateOnly date, TimeOnly startTime, CancellationToken cancellationToken)
            {
                slotLock = world.SlotLock(new SubmissionKeys(clinicId, date, startTime));
                await slotLock.WaitAsync(cancellationToken);
                if (world.HoldSlotLock)
                {
                    await Task.Delay(50, cancellationToken);
                }
            }

            public Task<OpenRequests> OtherOpenRequestsAsync(CancellationToken cancellationToken) => Task.FromResult(world.Open);

            public Task<string> NextSubmissionNumberAsync(int year, CancellationToken cancellationToken) => Task.FromResult(world.NextNumber(year));

            public Task<IReadOnlyList<int>> IncludedAttachmentIdsAsync(CancellationToken cancellationToken) =>
                Task.FromResult<IReadOnlyList<int>>([31, 32]);

            public Task<(int ClientId, int CrewMemberId)> OwnerAsync(CancellationToken cancellationToken) =>
                Task.FromResult((request.ClientId, CrewMemberId));

            public Task<uint> CommitAsync(SubmissionDetails details, MedicalRequestSubmittedEvent submitted, CancellationToken cancellationToken)
            {
                world.Commit(request, details, submitted);
                return Task.FromResult(request.Version);
            }

            public ValueTask DisposeAsync()
            {
                slotLock?.Release();
                request.RowLock.Release();
                return ValueTask.CompletedTask;
            }
        }
    }

    /// <summary>The real rules on facts from the world: the slot is full when someone else holds its one place.</summary>
    private sealed class WorldReadiness(SubmissionWorld world) : ISubmissionReadiness
    {
        public Task<ReadinessResult?> CheckAsync(int draftId, CancellationToken cancellationToken) => CheckAsync(draftId, null, cancellationToken);

        public Task<ReadinessResult?> CheckAsync(int draftId, string? remarks, CancellationToken cancellationToken)
        {
            var request = world.All.SingleOrDefault(r => r.Id == draftId && r.Stage == MedicalRequestStage.Draft);
            if (request is null)
            {
                return Task.FromResult<ReadinessResult?>(null);
            }

            var slot = world.BookedFor(request.Slot, except: draftId) >= 1 ? ChosenSlotStatus.Full : ChosenSlotStatus.Available;
            return Task.FromResult<ReadinessResult?>(SubmissionReadiness.Evaluate(Facts(slot, !world.MissingDocuments)));
        }

        public static ReadinessFacts Facts(ChosenSlotStatus slot, bool documentsReady)
        {
            var documents = new RequiredDocumentsView(
                [
                    new(new(1, "CREW_INFO_SHEET", "Crew Information Sheet"), true),
                    new(new(4, "VACCINATION_RECORD", "Vaccination Record"), documentsReady),
                ],
                documentsReady ? 2 : 1,
                2);
            return new ReadinessFacts(
                new Dictionary<string, string[]>(), new Dictionary<string, string[]>(), new Dictionary<string, string[]>(),
                new ClinicFacts(7, "HealthFirst Medical Center", "Pasay City", true, true, [1],
                    new ClinicCalendarFacts("Asia/Manila", 30, 1, new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>>(), new HashSet<DateOnly>())),
                [1], slot, documents, null);
        }
    }

    private sealed class WorldConfirmationStore(SubmissionWorld world, ICurrentUser user, ICurrentClient client) : ISubmissionConfirmationStore
    {
        public Task<ConfirmationData?> GetAsync(int requestId, CancellationToken cancellationToken)
        {
            var request = world.Visible(requestId, user.UserId, client.ClientId);
            return Task.FromResult(request is null || request.Stage == MedicalRequestStage.Draft
                ? null
                : new ConfirmationData(
                    request.Id, request.Number, request.DraftNumber, request.Stage, request.SubmittedAt,
                    new CrewReference(CrewMemberId, "Santos, Jhiron D.", "CR-10456"),
                    new NamedReference(1, "PEME (Pre-Employment Medical Examination)"),
                    [new NamedReference(1, "PEME")],
                    new NamedReference(3, "Standard PEME Package"),
                    new ClinicReference(7, "HealthFirst Medical Center", "Pasay City"),
                    request.Slot.Date, request.Slot.Time, "Asia/Manila",
                    CoverageType.CompanyCovered, null,
                    request.Snapshot,
                    [.. request.History]));
        }
    }

    /// <summary>Step 1's store: no draft is visible as a draft here (they are all submitted or someone else's).</summary>
    private sealed class NoDrafts : IMedicalRequestDraftStore
    {
        public Task<DateOnly> GetClientTodayAsync(CancellationToken cancellationToken) => Task.FromResult(new DateOnly(2026, 12, 7));

        public Task<DraftReferenceFacts> CheckReferencesAsync(ParsedDraft draft, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DraftSaved> CreateAsync(MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<DraftUpdateOutcome> UpdateAsync(
            int id, uint version, MedicalRequestDraftDetails details, DateOnly clientToday, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<MedicalRequestDraftView?> GetAsync(int id, CancellationToken cancellationToken) => Task.FromResult<MedicalRequestDraftView?>(null);

        public Task<DraftDiscardOutcome> DiscardAsync(int id, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
