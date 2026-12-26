using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// The Process Tracking tab, Module 3 (medical-request-detail.md, section 15.3): the endpoint with the real service and
/// permission claims over in-memory stores, a fixed clock and a calendar with a holiday. Requests in every status, the
/// ended ones, the targets, Due Today and Overdue, no clinical text, cross-client and draft answers, and the access log.
/// </summary>
public sealed class ProcessTrackingEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int Requester = 7;
    private const int MedicalOfficer = 9;
    private const int CrewMemberId = 458;
    private const string Secret = "SECRET-CLINICAL-TEXT";

    private const int PendingId = 2001;
    private const int ApprovedId = 2002;
    private const int ScheduledId = 2003;
    private const int InProgressId = 2004;
    private const int ForReviewId = 2005;
    private const int CompletedId = 2006;
    private const int RejectedId = 2007;
    private const int CancelledId = 2008;
    private const int NotClearedId = 2009;
    private const int DraftId = 2010;

    private static readonly TimeSpan Manila = TimeSpan.FromHours(8);

    // Draft Monday 7 December 2026 08:30, submitted 09:30, approved 11:30 (Manila). Tuesday 8 is a seeded holiday.
    private static readonly DateTimeOffset DraftCreated = new(2026, 12, 7, 8, 30, 0, Manila);
    private static readonly DateTimeOffset Submitted = DraftCreated.AddHours(1);
    private static readonly DateTimeOffset Approved = Submitted.AddHours(2);
    private static readonly DateOnly Holiday = new(2026, 12, 8);

    /// <summary>Wednesday noon: the first working day after approval, so Clinic Scheduling is due today.</summary>
    private static readonly DateTimeOffset Wednesday = new(2026, 12, 9, 12, 0, 0, Manila);

    /// <summary>Thursday noon: Clinic Scheduling is overdue, Medical Examination due today.</summary>
    private static readonly DateTimeOffset Thursday = new(2026, 12, 10, 12, 0, 0, Manila);

    private WebApplicationFactory<Program> Host(DateTimeOffset? now = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestDetailStore>(sp => new WorldStore(sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<IProcessTrackingStore>(_ => new WorldTracking());
            services.AddScoped<IWorkingCalendars>(_ => new CalendarWithHoliday());
            services.AddSingleton<TimeProvider>(new FixedClock(now ?? Wednesday));
            services.AddScoped<IRequestViewHistory>(sp => new LoggedViews(sp.GetRequiredService<RecordingAccessLog>()));
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsRequester(WebApplicationFactory<Program> host, int client = Client) =>
        host.CreateClient().SignedInAs(Requester, client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static HttpClient AsClearanceViewer(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            MedicalOfficer, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsApprove,
            Permissions.MedicalRequestsViewClearance, Permissions.MedicalRequestsViewClinicalDocuments);

    private static async Task<JsonElement> Tab(HttpClient client, int id)
    {
        var response = await client.GetAsync($"{Base}/{id}/process-tracking");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static JsonElement Section(JsonElement tab, string type) =>
        tab.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("type").GetString() == type).GetProperty("data");

    private static string[] Statuses(JsonElement tab) =>
        [.. Section(tab, "processTrackingDetails").GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("status").GetString()!)];

    private static string[] MilestoneStatuses(JsonElement tab) =>
        [.. Section(tab, "keyMilestones").GetProperty("rows").EnumerateArray().Select(r => r.GetProperty("status").GetString()!)];

    // ---- Every status ----

    [Theory]
    [InlineData(PendingId, "Completed,InProgress,Pending,Pending,Pending,Pending", 1)]
    [InlineData(ApprovedId, "Completed,Completed,InProgress,Pending,Pending,Pending", 2)]
    [InlineData(ScheduledId, "Completed,Completed,Completed,InProgress,Pending,Pending", 3)]
    [InlineData(InProgressId, "Completed,Completed,Completed,Completed,InProgress,Pending", 4)]
    [InlineData(ForReviewId, "Completed,Completed,Completed,Completed,Completed,InProgress", 5)]
    [InlineData(CompletedId, "Completed,Completed,Completed,Completed,Completed,Completed", 6)]
    public async Task EachOpenOrCompletedStatus_HasItsSteps_AndEverySection(int id, string expected, int completed)
    {
        await using var host = Host();

        var tab = await Tab(AsRequester(host), id);

        Assert.Equal("default", tab.GetProperty("layout").GetString());
        Assert.Equal(
            ["workflowProgress", "processTrackingDetails", "currentStepDetails", "keyMilestones"],
            tab.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString()));
        Assert.All(tab.GetProperty("sections").EnumerateArray(), s => Assert.False(s.TryGetProperty("error", out _)));
        Assert.Equal(expected, string.Join(",", Statuses(tab)));
        Assert.Equal(completed, Section(tab, "workflowProgress").GetProperty("completed").GetInt32());
        Assert.Equal(6, Section(tab, "workflowProgress").GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task ACompletedStep_NamesWhoDidIt_AndAPendingOne_ItsResponsibleRole()
    {
        await using var host = Host();

        var rows = Section(await Tab(AsRequester(host), ApprovedId), "processTrackingDetails").GetProperty("rows");

        Assert.Equal(("person", "Ana Reyes", "HR – Manning & Deployment"), Owner(rows[0]));
        Assert.Equal(("person", "Dr. Cruz", "Medical Officer"), Owner(rows[1]));
        Assert.Equal(("responsible", null, "Clinic / Medical Provider"), Owner(rows[2]));
        Assert.Equal("events.approved", rows[1].GetProperty("remark").GetProperty("key").GetString());
        Assert.Equal("waiting.clinic-scheduled", rows[2].GetProperty("remark").GetProperty("key").GetString());

        static (string?, string?, string?) Owner(JsonElement row)
        {
            var owner = row.GetProperty("owner");
            return (owner.GetProperty("kind").GetString(), owner.GetProperty("person").GetString(), owner.GetProperty("role").GetString());
        }
    }

    [Fact]
    public async Task TheCurrentStep_HasTheConfirmedAppointment_AndWhatComesNext()
    {
        await using var host = Host();

        var current = Section(await Tab(AsRequester(host), ScheduledId), "currentStepDetails");

        Assert.Equal("medical-examination", current.GetProperty("step").GetProperty("key").GetString());
        Assert.Equal("2026-12-15", current.GetProperty("scheduledDate").GetProperty("date").GetString());
        Assert.Equal("10:15", current.GetProperty("scheduledDate").GetProperty("time").GetString());
        Assert.Equal("HealthFirst Medical Center", current.GetProperty("clinic").GetString());
        Assert.Equal("Results & Clearance", current.GetProperty("next").GetProperty("name").GetString());
    }

    // ---- Ended requests ----

    [Theory]
    [InlineData(RejectedId, "Completed,Cancelled,Skipped,Skipped,Skipped,Skipped", "events.rejected")]
    [InlineData(CancelledId, "Completed,Completed,Completed,Cancelled,Skipped,Skipped", "events.cancelled")]
    public async Task AnEndedRequest_HasCancelledAndSkippedSteps_AndSaysWhy(int id, string expected, string reason)
    {
        await using var host = Host(new DateTimeOffset(2027, 3, 1, 12, 0, 0, Manila));

        var tab = await Tab(AsRequester(host), id);

        Assert.Equal(expected, string.Join(",", Statuses(tab)));
        Assert.DoesNotContain("Overdue", MilestoneStatuses(tab));
        var closed = Section(tab, "currentStepDetails").GetProperty("closed");
        Assert.Equal(("ended", reason), (closed.GetProperty("kind").GetString(), closed.GetProperty("reason").GetProperty("key").GetString()));
    }

    [Fact]
    public async Task NotCleared_CompletesEveryStep_AndOnlyAClearanceViewerSeesTheOutcome()
    {
        await using var host = Host();

        var plain = await Tab(AsRequester(host), NotClearedId);
        var clearance = await Tab(AsClearanceViewer(host), NotClearedId);

        Assert.All(Statuses(plain), s => Assert.Equal("Completed", s));
        Assert.Equal("events.fit-to-work", Section(plain, "processTrackingDetails").GetProperty("rows")[5].GetProperty("remark").GetProperty("key").GetString());
        var outcome = Section(clearance, "processTrackingDetails").GetProperty("rows")[5].GetProperty("remark");
        Assert.Equal(("events.fit-to-work-outcome", "not-cleared"),
            (outcome.GetProperty("key").GetString(), outcome.GetProperty("params").GetProperty("outcome").GetString()));
    }

    // ---- Targets and the clock ----

    [Fact]
    public async Task TheTargets_FollowTheCalendar_SkippingItsHolidayAndTheWeekend()
    {
        await using var host = Host();

        var rows = Section(await Tab(AsRequester(host), ApprovedId), "keyMilestones").GetProperty("rows");

        // From creation (Monday): +1 and +2 working days, Tuesday being a holiday. From approval (Monday): +1 to +4.
        Assert.Equal(
            ["2026-12-09", "2026-12-10", "2026-12-09", "2026-12-10", "2026-12-11", "2026-12-14"],
            rows.EnumerateArray().Select(r => r.GetProperty("targetDate").GetString()));
        Assert.Equal("on-time", rows[0].GetProperty("timing").GetString());
    }

    [Fact]
    public async Task OnItsTargetDate_AMilestoneIsDueToday_AndTheDayAfter_Overdue()
    {
        await using (var wednesday = Host(Wednesday))
        {
            Assert.Equal(
                ["Completed", "Completed", "DueToday", "Pending", "Pending", "Pending"],
                MilestoneStatuses(await Tab(AsRequester(wednesday), ApprovedId)));
        }

        await using var thursday = Host(Thursday);
        Assert.Equal(
            ["Completed", "Completed", "Overdue", "DueToday", "Pending", "Pending"],
            MilestoneStatuses(await Tab(AsRequester(thursday), ApprovedId)));
    }

    [Fact]
    public async Task BeforeApproval_TheLaterTargetsAreEmpty()
    {
        await using var host = Host();

        var rows = Section(await Tab(AsRequester(host), PendingId), "keyMilestones").GetProperty("rows");

        Assert.Equal(JsonValueKind.String, rows[1].GetProperty("targetDate").ValueKind);
        Assert.All(rows.EnumerateArray().Skip(2), r => Assert.Equal(JsonValueKind.Null, r.GetProperty("targetDate").ValueKind));
    }

    // ---- No clinical text ----

    [Theory]
    [InlineData(ForReviewId)]
    [InlineData(NotClearedId)]
    [InlineData(RejectedId)]
    [InlineData(CancelledId)]
    public async Task NoNoteOrClinicalText_ReachesAnyViewer(int id)
    {
        await using var host = Host();

        foreach (var client in new[] { AsRequester(host), AsClearanceViewer(host) })
        {
            var json = (await Tab(client, id)).GetRawText();

            Assert.DoesNotContain(Secret, json, StringComparison.Ordinal);
            Assert.DoesNotContain("Unfit", json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Restriction", json, StringComparison.OrdinalIgnoreCase);
        }

        Assert.DoesNotContain("outcome", (await Tab(AsRequester(host), id)).GetRawText(), StringComparison.Ordinal);
    }

    // ---- Access ----

    [Fact]
    public async Task AnotherClientsRequest_ADraft_AndAnUnknownRequest_AreNotFound_AndNotLogged()
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.NotFound, (await AsRequester(host, client: 2).GetAsync($"{Base}/{ApprovedId}/process-tracking")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AsRequester(host).GetAsync($"{Base}/{DraftId}/process-tracking")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AsRequester(host).GetAsync($"{Base}/9999/process-tracking")).StatusCode);
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.MedicalRequestViewed);
    }

    [Fact]
    public async Task WithoutTheViewPermission_TheTabIsForbidden_AndTheDenialLogged()
    {
        await using var host = Host();
        var client = host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsCreate);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{ApprovedId}/process-tracking")).StatusCode);
        var denial = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, denial.Event);
        Assert.Contains("process-tracking", denial.Detail, StringComparison.Ordinal);
        Assert.Contains(Permissions.MedicalRequestsView, denial.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain(ApprovedId.ToString(System.Globalization.CultureInfo.InvariantCulture), denial.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpeningTheTab_IsLoggedOnce_AndNotAgainAfterThePageFrame()
    {
        await using var alone = Host();
        var client = AsRequester(alone);
        await Tab(client, ApprovedId);
        await Tab(client, ApprovedId);

        var entry = Assert.Single(Log(alone).Entries);
        Assert.Equal((AccessEvents.MedicalRequestViewed, $"request {ApprovedId}: process-tracking"), (entry.Event, entry.Detail));
        Assert.Equal([CrewMemberId], entry.SubjectIds!);

        await using var afterFrame = Host();
        var viewer = AsRequester(afterFrame);
        Assert.Equal(HttpStatusCode.OK, (await viewer.GetAsync($"{Base}/{ApprovedId}")).StatusCode);
        await Tab(viewer, ApprovedId);
        Assert.Equal($"request {ApprovedId}: detail", Assert.Single(Log(afterFrame).Entries).Detail);
    }

    [Fact]
    public async Task IfTheLogCantBeWritten_NothingIsServed()
    {
        await using var host = Host();
        Log(host).FailWith = new InvalidOperationException("The database is unreachable.");

        var response = await AsRequester(host).GetAsync($"{Base}/{ApprovedId}/process-tracking");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("Ana Reyes", text);
        Assert.DoesNotContain("clinic-scheduling", text);
    }

    // ---- The world ----

    private static StatusChangeView To(MedicalRequestStage from, MedicalRequestStage to, DateTimeOffset at, int by = MedicalOfficer, string? note = Secret) =>
        new(from, to, at, by, note);

    /// <summary>The history of the way to <paramref name="stage"/>: submitted, approved, scheduled Wednesday, checked in, results, completed.</summary>
    private static List<StatusChangeView> Path(MedicalRequestStage stage)
    {
        var path = new List<StatusChangeView> { new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester) };
        var steps = new (MedicalRequestStage To, DateTimeOffset At)[]
        {
            (MedicalRequestStage.Approved, Approved),
            (MedicalRequestStage.Scheduled, Approved.AddDays(1)),
            (MedicalRequestStage.InProgress, Approved.AddDays(2)),
            (MedicalRequestStage.ForReview, Approved.AddDays(2).AddHours(5)),
            (MedicalRequestStage.Completed, Approved.AddDays(3)),
        };
        var from = MedicalRequestStage.PendingApproval;
        foreach (var (to, at) in steps.Take(RequestMilestones.Rank(stage)))
        {
            path.Add(To(from, to, at));
            from = to;
        }

        return path;
    }

    private static ResultsData Results(MedicalClearance clearance) => new(
        clearance == MedicalClearance.NotCleared ? MedicalResult.Unfit : MedicalResult.FitToWork, clearance, Secret, Approved.AddDays(2).AddHours(4), null,
        Approved.AddDays(2).AddHours(5), MedicalOfficer, [], null);

    private static RequestDetailData Request(int id, MedicalRequestStage stage, IReadOnlyList<StatusChangeView>? history = null) => new(
        id, stage, "MR-2026-002000", stage == MedicalRequestStage.Draft ? null : "IMC-REQ-2026-002000",
        Requester, stage == MedicalRequestStage.Draft ? null : Requester,
        new CrewSummaryData(CrewMemberId, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
        new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), null, [new NamedReference(1, "PEME")],
        null, "HR – Manning & Deployment", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Standard, CoverageType.CompanyCovered, null,
        stage == MedicalRequestStage.Draft ? null : Submitted, new DateOnly(2027, 2, 26), new DateOnly(2026, 12, 15), "HealthFirst Medical Center", 3,
        null, null, history ?? (stage == MedicalRequestStage.Draft ? [] : Path(stage)),
        new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard"));

    private static readonly Dictionary<int, RequestDetailData> Requests = new()
    {
        [PendingId] = Request(PendingId, MedicalRequestStage.PendingApproval),
        [ApprovedId] = Request(ApprovedId, MedicalRequestStage.Approved),
        [ScheduledId] = Request(ScheduledId, MedicalRequestStage.Scheduled),
        [InProgressId] = Request(InProgressId, MedicalRequestStage.InProgress),
        [ForReviewId] = Request(ForReviewId, MedicalRequestStage.ForReview) with { Results = Results(MedicalClearance.NotCleared) },
        [CompletedId] = Request(CompletedId, MedicalRequestStage.Completed) with { Results = Results(MedicalClearance.Cleared), CompletedAt = Approved.AddDays(3) },
        [RejectedId] = Request(RejectedId, MedicalRequestStage.Rejected,
            [new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester),
             To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected, Approved)]),
        [CancelledId] = Request(CancelledId, MedicalRequestStage.Cancelled,
            [.. Path(MedicalRequestStage.Scheduled), To(MedicalRequestStage.Scheduled, MedicalRequestStage.Cancelled, Approved.AddDays(2), Requester)]) with
        {
            Cancellation = new CancellationData(Approved.AddDays(2), Requester, "crew-unavailable", "Crew member unavailable"),
        },
        [NotClearedId] = Request(NotClearedId, MedicalRequestStage.Completed) with
        {
            Results = Results(MedicalClearance.NotCleared),
            CompletedAt = Approved.AddDays(3),
            Finalization = new FinalizationData(Approved.AddDays(3), MedicalOfficer, Secret, "Replacement requested", "Planning & Deployment"),
        },
        [DraftId] = Request(DraftId, MedicalRequestStage.Draft),
    };

    /// <summary>Client 1's requests, opened by their creator or an approver (decision 8); another client sees none.</summary>
    private sealed class WorldStore(ICurrentClient currentClient) : IRequestDetailStore
    {
        public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
            Task.FromResult(
                currentClient.ClientId == Client
                && Requests.TryGetValue(requestId, out var data)
                && (data.CreatedBy == viewer.UserId || (viewer.CanApprove && data.Stage != MedicalRequestStage.Draft))
                    ? data
                    : null);

        public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RequestDocumentData>>([]);

        public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScheduledProcedureView>>([]);

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult<IncludedDocumentFile?>(null);

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [Requester] = "Ana Reyes", [MedicalOfficer] = "Dr. Cruz" });

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApproverRole>>([new ApproverRole(SystemRoles.MedicalOfficer, "Medical Officer")]);

        public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(["Medical Officer"]);

        public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult(new RequestDetailsExtras("Demo Maritime Services", null, null, null, []));
    }

    /// <summary>Every request's snapshot is the standard definition; the officer holds Medical Officer, the requester no role.</summary>
    /// <summary>The hub's preview (medical-request-tracking.md, section 4.2) shows this tab's rows that have a time, and nothing more.</summary>
    [Theory]
    [InlineData(PendingId)]
    [InlineData(ForReviewId)]
    [InlineData(CompletedId)]
    [InlineData(NotClearedId)]
    [InlineData(CancelledId)]
    public async Task ThePreview_IsTheTabsRowsWithATime(int id)
    {
        await using var host = Host();
        foreach (var client in new[] { AsRequester(host), AsClearanceViewer(host) })
        {
            static JsonElement Rows(JsonElement body) => body.GetProperty("sections").EnumerateArray()
                .Single(s => s.GetProperty("type").GetString() == ProcessTrackingSectionTypes.ProcessTrackingDetails).GetProperty("data").GetProperty("rows");
            var full = Rows(await client.GetFromJsonAsync<JsonElement>($"{Base}/{id}/process-tracking"));
            var body = await client.GetFromJsonAsync<JsonElement>($"{Base}/{id}/preview");

            Assert.Equal("tracking", body.GetProperty("tab").GetString());
            Assert.Equal(1, body.GetProperty("sections").GetArrayLength());
            Assert.Equal(
                full.EnumerateArray().Where(r => r.GetProperty("at").ValueKind != JsonValueKind.Null).Select(r => r.GetRawText()),
                Rows(body).EnumerateArray().Select(r => r.GetRawText()));
            Assert.NotEmpty(Rows(body).EnumerateArray());
            Assert.DoesNotContain(Secret, body.GetRawText());
        }
    }

    private sealed class WorldTracking : IProcessTrackingStore
    {
        public Task<ProcessTrackingData?> ReadAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<ProcessTrackingData?>(new(DraftCreated, ProcessSnapshotJson.Write(StandardProcessDefinition.Steps)));

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRoleNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, IReadOnlyList<string>>>(new Dictionary<int, IReadOnlyList<string>> { [MedicalOfficer] = ["Medical Officer"] });
    }

    private sealed class CalendarWithHoliday : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), [Holiday]));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now.ToUniversalTime();
    }

    private sealed class LoggedViews(RecordingAccessLog log) : IRequestViewHistory
    {
        public Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken) =>
            Task.FromResult(log.Entries.Any(e =>
                e.Event == AccessEvents.MedicalRequestViewed && e.Detail?.StartsWith($"request {requestId}:", StringComparison.Ordinal) == true));
    }
}
