using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>Request Record Update: ask, cancel and fulfil (crew-medical-records.md, decision 11), in memory.</summary>
public sealed class RecordUpdateServiceTests
{
    private const int Me = 7;
    private const int Colleague = 9;
    private const int Ana = 21;
    private const int NotAssignable = 22;
    private const int Ben = 23;
    private static readonly DateOnly Today = new(2026, 12, 29);

    private static RecordUpdateInput Input(string? reason = "certificate-expiring", DateOnly? due = null, int? assignee = Ana) => new(reason, due, assignee);

    [Fact]
    public async Task Create_SavesAnOpenRequest_AndTellsTheAssignee_WithIdsOnly()
    {
        var world = new World();

        var result = await world.Create(Input(due: Today));

        var request = Assert.Single(world.Requests);
        Assert.Equal((RecordUpdateOutcome.Done, (int?)request.Id), (result.Outcome, result.Id));
        Assert.Equal((CrewRecordWorld.Crew, "certificate-expiring", (DateOnly?)Today, Me, Ana, RecordUpdateStatus.Open),
            (request.CrewMemberId, request.ReasonCode, request.DueDate, request.RequestedBy, request.AssigneeUserId, request.Status));
        var (assignee, outbox) = Assert.Single(world.Notified);
        Assert.Equal((Ana, "CrewRecordUpdateRequested", 1), (assignee, outbox.Type, outbox.PayloadVersion));
        Assert.Equal(["clientId", "crewMemberId", "updateRequestId", "assigneeUserId"],
            JsonDocument.Parse(outbox.Payload).RootElement.EnumerateObject().Select(p => p.Name));
        Assert.True(world.Committed);
    }

    [Fact]
    public async Task ARetry_AnswersTheSame_AndAnotherRequestWithTheKeyIsRefused()
    {
        var world = new World();
        var key = Guid.NewGuid().ToString();
        var first = await world.Create(Input(), key);

        var retry = await world.Create(Input(), key);
        var other = await world.Create(Input("other"), key);

        Assert.Equal((RecordUpdateOutcome.Replayed, first.Id), (retry.Outcome, retry.Id));
        Assert.Equal((RecordUpdateOutcome.Conflict, RecordUpdateCodes.KeyReused), (other.Outcome, other.Code));
        Assert.Single(world.Requests);
        Assert.Single(world.Notified);
    }

    [Fact]
    public async Task OnlyOneRequest_IsOpenPerCrewMember()
    {
        var world = new World();
        var first = await world.Create(Input());

        var second = await world.Create(Input("other"));
        Assert.Equal((RecordUpdateOutcome.Conflict, RecordUpdateCodes.AlreadyOpen), (second.Outcome, second.Code));

        await world.Service().CancelAsync(first.Id!.Value, 1, CancellationToken.None);
        Assert.Equal(RecordUpdateOutcome.Done, (await world.Create(Input("other"))).Outcome);
    }

    [Fact]
    public async Task Create_ChecksEveryField()
    {
        var world = new World();

        async Task<string> Fields(RecordUpdateInput input, string? key = "ok")
        {
            var result = await world.Service().CreateAsync(CrewRecordWorld.Crew, input, key == "ok" ? Guid.NewGuid().ToString() : key, CancellationToken.None);
            Assert.Equal(RecordUpdateOutcome.Invalid, result.Outcome);
            return string.Join(",", result.Errors!.Keys.Order());
        }

        Assert.Equal("assigneeUserId,idempotencyKey,reasonCode", await Fields(new RecordUpdateInput(null, null, null), key: null));
        Assert.Equal("reasonCode", await Fields(Input("made-up")));
        Assert.Equal("dueDate", await Fields(Input(due: Today.AddDays(-1))));
        Assert.Equal("assigneeUserId", await Fields(Input(assignee: NotAssignable)));
        Assert.Empty(world.Requests);
        Assert.False(world.Committed);
    }

    [Fact]
    public async Task AnotherCompanysCrewMember_IsNotFound()
    {
        var result = await new World().Service().CreateAsync(999, Input(), Guid.NewGuid().ToString(), CancellationToken.None);

        Assert.Equal(RecordUpdateOutcome.NotFound, result.Outcome);
    }

    [Fact]
    public async Task EachCommand_NeedsItsPermission()
    {
        var world = new World();
        var id = (await world.Create(Input())).Id!.Value;

        var create = await world.Service(Me, Permissions.CrewRecordsView).CreateAsync(CrewRecordWorld.Crew, Input(), Guid.NewGuid().ToString(), CancellationToken.None);
        Assert.Equal((RecordUpdateOutcome.Refused, Permissions.CrewRecordsRequestUpdate), (create.Outcome, create.MissingPermission));

        // The requester can cancel their own but not mark it fulfilled; a colleague without edit can do neither.
        var mine = world.Service(Me, Permissions.CrewRecordsView);
        var theirs = world.Service(Colleague, Permissions.CrewRecordsView);
        foreach (var refused in new[]
        {
            await mine.FulfilAsync(id, 1, CancellationToken.None),
            await theirs.CancelAsync(id, 1, CancellationToken.None),
            await theirs.FulfilAsync(id, 1, CancellationToken.None),
        })
        {
            Assert.Equal((RecordUpdateOutcome.Refused, Permissions.CrewRecordsEdit), (refused.Outcome, refused.MissingPermission));
        }

        Assert.True(world.Requests[0].IsOpen);
        Assert.Equal(RecordUpdateOutcome.Done, (await mine.CancelAsync(id, 1, CancellationToken.None)).Outcome);
        Assert.Equal((RecordUpdateStatus.Cancelled, (int?)Me), (world.Requests[0].Status, world.Requests[0].ClosedBy));
    }

    [Fact]
    public async Task Fulfil_ClosesIt_Once_AndChecksTheVersion()
    {
        var world = new World();
        var id = (await world.Create(Input())).Id!.Value;
        var editor = world.Service(Colleague, Permissions.CrewRecordsView, Permissions.CrewRecordsEdit);

        Assert.Equal(RecordUpdateOutcome.Invalid, (await editor.FulfilAsync(id, null, CancellationToken.None)).Outcome);
        Assert.Equal(RecordUpdateCodes.StaleVersion, (await editor.FulfilAsync(id, 5, CancellationToken.None)).Code);
        Assert.Equal(RecordUpdateOutcome.NotFound, (await editor.FulfilAsync(4040, 1, CancellationToken.None)).Outcome);
        Assert.Equal(RecordUpdateOutcome.Done, (await editor.FulfilAsync(id, 1, CancellationToken.None)).Outcome);
        Assert.Equal((RecordUpdateStatus.Fulfilled, (int?)Colleague), (world.Requests[0].Status, world.Requests[0].ClosedBy));
        Assert.Equal(RecordUpdateCodes.Closed, (await editor.CancelAsync(id, 1, CancellationToken.None)).Code);
        Assert.Throws<InvalidOperationException>(() => world.Requests[0].Fulfil(Me, DateTimeOffset.UnixEpoch, 5));
    }

    [Fact]
    public async Task Reassign_GivesItToSomeoneElse_AndTellsOnlyThem()
    {
        var world = new World();
        var id = (await world.Create(Input(due: Today))).Id!.Value;
        var mine = world.Service(Me, Permissions.CrewRecordsView);

        Assert.Equal(RecordUpdateOutcome.Done, (await mine.ReassignAsync(id, new RecordUpdateReassignInput(Ben, Today.AddDays(3), 1), CancellationToken.None)).Outcome);

        var request = world.Requests[0];
        Assert.Equal((Ben, (DateOnly?)Today.AddDays(3), Me, RecordUpdateStatus.Open), (request.AssigneeUserId, request.DueDate, request.RequestedBy, request.Status));
        Assert.Equal([Ana, Ben], world.Notified.Select(n => n.Assignee));

        // Only the date: nobody is told. No date clears it.
        Assert.Equal(RecordUpdateOutcome.Done, (await mine.ReassignAsync(id, new RecordUpdateReassignInput(Ben, null, 1), CancellationToken.None)).Outcome);
        Assert.Null(request.DueDate);
        Assert.Equal(2, world.Notified.Count);
    }

    [Fact]
    public async Task Reassign_ChecksWhatChanges_AndNothingElse()
    {
        var world = new World();
        var id = (await world.Create(Input())).Id!.Value;
        var request = world.Requests[0];
        // A date that has passed since, and an assignee who has lost the role since.
        request.Reassign(NotAssignable, Today.AddDays(-4));
        var editor = world.Service(Colleague, Permissions.CrewRecordsView, Permissions.CrewRecordsEdit);
        async Task<string> Refused(int? assignee, DateOnly? due, uint? version = 1)
        {
            var result = await editor.ReassignAsync(id, new RecordUpdateReassignInput(assignee, due, version), CancellationToken.None);
            return result.Errors is { } errors ? string.Join(",", errors.Keys.Order()) : $"{result.Outcome} {result.Code}".Trim();
        }

        Assert.Equal("assigneeUserId", await Refused(null, Today));
        Assert.Equal("version", await Refused(Ana, Today, version: null));
        Assert.Equal("assigneeUserId,dueDate", await Refused(Colleague, Today.AddDays(-1)));
        Assert.Equal("Conflict stale-version", await Refused(Ana, Today, version: 2));
        Assert.Equal((NotAssignable, (DateOnly?)Today.AddDays(-4)), (request.AssigneeUserId, request.DueDate));

        Assert.Equal("Done", await Refused(Ana, Today.AddDays(-4)));
        request.Reassign(NotAssignable, null);
        Assert.Equal("Done", await Refused(NotAssignable, Today));

        var stranger = await world.Service(Colleague, Permissions.CrewRecordsView).ReassignAsync(id, new RecordUpdateReassignInput(Ana, null, 1), CancellationToken.None);
        Assert.Equal((RecordUpdateOutcome.Refused, Permissions.CrewRecordsEdit), (stranger.Outcome, stranger.MissingPermission));
        Assert.Equal(RecordUpdateOutcome.NotFound, (await editor.ReassignAsync(4040, new RecordUpdateReassignInput(Ana, null, 1), CancellationToken.None)).Outcome);
        await editor.CancelAsync(id, 1, CancellationToken.None);
        Assert.Equal("Conflict update-request-closed", await Refused(Ana, Today));
        Assert.Throws<InvalidOperationException>(() => request.Reassign(Ana, null));
    }

    private sealed class World : IRecordUpdateStore, IRecordUpdateSession, IWorkingCalendars
    {
        public List<RecordUpdateRequest> Requests { get; } = [];

        public List<(int Assignee, OutboxEvent Outbox)> Notified { get; } = [];

        public bool Committed { get; private set; }

        public Task<RecordUpdateResult> Create(RecordUpdateInput input, string? key = null) =>
            Service().CreateAsync(CrewRecordWorld.Crew, input, key ?? Guid.NewGuid().ToString(), CancellationToken.None);

        public RecordUpdateService Service() => Service(Me, Permissions.CrewRecordsView, Permissions.CrewRecordsRequestUpdate);

        public RecordUpdateService Service(int user, params string[] permissions)
        {
            var viewer = new Viewer(user, permissions);
            // 01:00 on the 29th in Manila is still the 28th in UTC.
            return new RecordUpdateService(this, this, viewer, viewer, new FixedClock(new DateTimeOffset(2026, 12, 28, 17, 0, 0, TimeSpan.Zero)));
        }

        public Task<IRecordUpdateSession> BeginAsync(CancellationToken cancellationToken) => Task.FromResult<IRecordUpdateSession>(this);

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []));

        public Task<int?> LockCrewAsync(int crewMemberId, CancellationToken cancellationToken) =>
            Task.FromResult<int?>(crewMemberId == CrewRecordWorld.Crew ? CrewRecordWorld.Client : null);

        public Task<RecordUpdateRequest?> ByKeyAsync(Guid key, CancellationToken cancellationToken) =>
            Task.FromResult(Requests.SingleOrDefault(r => r.IdempotencyKey == key));

        public Task<RecordUpdateRequest?> OpenAsync(int crewMemberId, CancellationToken cancellationToken) =>
            Task.FromResult(Requests.SingleOrDefault(r => r.CrewMemberId == crewMemberId && r.IsOpen));

        public Task<RecordUpdateRequest?> FindAsync(int id, CancellationToken cancellationToken) => Task.FromResult(Requests.SingleOrDefault(r => r.Id == id));

        public Task<bool> IsActiveReasonAsync(string code, CancellationToken cancellationToken) =>
            Task.FromResult(StandardCrewRecords.UpdateReasons.Any(r => r.Code == code));

        public Task<bool> AssignableAsync(int userId, CancellationToken cancellationToken) => Task.FromResult(userId is Ana or Ben);

        public Task AddAsync(RecordUpdateRequest request, CancellationToken cancellationToken)
        {
            request.Id = 500 + Requests.Count;
            request.Version = 1;
            Requests.Add(request);
            return Task.CompletedTask;
        }

        public Task NotifyAsync(RecordUpdateRequest request, OutboxEvent outbox, int by, DateTimeOffset at, CancellationToken cancellationToken)
        {
            Notified.Add((request.AssigneeUserId, outbox));
            return Task.CompletedTask;
        }

        public Task<bool> CommitAsync(CancellationToken cancellationToken)
        {
            Committed = true;
            return Task.FromResult(true);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class Viewer(int userId, string[] permissions) : ICurrentUser, ICurrentPermissions
    {
        public int? UserId => userId;

        public bool Has(string permission) => permissions.Contains(permission);
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
