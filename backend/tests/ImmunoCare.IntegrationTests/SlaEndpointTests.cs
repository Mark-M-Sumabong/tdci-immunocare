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
/// The SLA &amp; Performance tab, Module 3 (medical-request-detail.md, section 16.4): the endpoint with the real service
/// and permission claims over in-memory stores, a fixed clock and a calendar with a holiday. Open, overdue, Met and
/// Breached requests, the same SLA as the page's strip, Section B with and without the permission, the minimum sample,
/// no clinical text, cross-client and draft answers, and the access log. The outcome writes and their rollback are
/// checked against a real database (DatabaseTests).
/// </summary>
public sealed class SlaEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private const string Base = "/api/medical-requests";
    private const int Client = 1;
    private const int OtherClient = 2;
    private const int Requester = 7;
    private const int MedicalOfficer = 9;
    private const int CrewMemberId = 458;
    private const string Secret = "SECRET-CLINICAL-TEXT";

    private const int PendingId = 3001;
    private const int ApprovedId = 3002;
    private const int ForReviewId = 3003;
    private const int CompletedId = 3004;
    private const int LateId = 3005;
    private const int RejectedId = 3006;
    private const int CancelledId = 3007;
    private const int DraftId = 3008;

    private static readonly TimeSpan Manila = TimeSpan.FromHours(8);

    // Draft Monday 7 December 2026 08:30, submitted 09:30, approved 11:30 (Manila). Tuesday 8 is a seeded holiday, so
    // the SLA (5 working days) is due Tuesday 15 December.
    private static readonly DateTimeOffset DraftCreated = new(2026, 12, 7, 8, 30, 0, Manila);
    private static readonly DateTimeOffset Submitted = DraftCreated.AddHours(1);
    private static readonly DateTimeOffset Approved = Submitted.AddHours(2);
    private static readonly DateOnly Holiday = new(2026, 12, 8);

    /// <summary>Wednesday noon: 4.5 working days left.</summary>
    private static readonly DateTimeOffset Wednesday = new(2026, 12, 9, 12, 0, 0, Manila);

    /// <summary>Thursday 17 December noon: 1.5 working days past the due time.</summary>
    private static readonly DateTimeOffset LateThursday = new(2026, 12, 17, 12, 0, 0, Manila);

    private WebApplicationFactory<Program> Host(DateTimeOffset? now = null, bool failAnalytics = false) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestDetailStore>(sp => new WorldStore(sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<IProcessTrackingStore>(_ => new WorldTracking());
            services.AddScoped<ISlaPerformanceStore>(sp => new WorldFigures(sp.GetRequiredService<ICurrentClient>(), failAnalytics));
            services.AddScoped<IWorkingCalendars>(_ => new CalendarWithHoliday());
            services.AddSingleton<TimeProvider>(new FixedClock(now ?? Wednesday));
            services.AddScoped<IRequestViewHistory>(sp => new LoggedViews(sp.GetRequiredService<RecordingAccessLog>()));
        }));

    private static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    private static HttpClient AsRequester(WebApplicationFactory<Program> host, int client = Client) =>
        host.CreateClient().SignedInAs(Requester, client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate);

    private static HttpClient AsAnalyst(WebApplicationFactory<Program> host) =>
        host.CreateClient().SignedInAs(
            Requester, Client, Permissions.MedicalRequestsView, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewSlaAnalytics);

    private static async Task<JsonElement> Tab(HttpClient client, int id)
    {
        var response = await client.GetAsync($"{Base}/{id}/sla");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] Types(JsonElement tab) =>
        [.. tab.GetProperty("sections").EnumerateArray().Select(s => s.GetProperty("type").GetString()!)];

    private static JsonElement Section(JsonElement tab, string type) =>
        tab.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("type").GetString() == type).GetProperty("data");

    private static readonly string[] SectionA = ["slaSummary", "slaProgress", "stepPerformance", "slaInsights", "slaCountdown", "slaRequestPerformance"];

    private static readonly string[] SectionB = ["slaTrend", "performanceMetricsYtd", "relatedPerformance"];

    // ---- Every status ----

    [Theory]
    [InlineData(PendingId, "NotStarted", "not-started")]
    [InlineData(ApprovedId, "OnTrack", "running")]
    [InlineData(ForReviewId, "Met", "closed")]
    [InlineData(CompletedId, "Met", "closed")]
    [InlineData(LateId, "Breached", "closed")]
    [InlineData(RejectedId, "NotApplicable", "not-applicable")]
    [InlineData(CancelledId, "NotApplicable", "not-applicable")]
    public async Task EachStatus_HasSectionA_WithItsSlaAndCountdown(int id, string status, string countdown)
    {
        await using var host = Host();

        var tab = await Tab(AsRequester(host), id);

        Assert.Equal("default", tab.GetProperty("layout").GetString());
        Assert.Equal(SectionA, Types(tab));
        Assert.All(tab.GetProperty("sections").EnumerateArray(), s => Assert.False(s.TryGetProperty("error", out _)));
        Assert.Equal(status, Section(tab, "slaSummary").GetProperty("status").GetString());
        Assert.Equal(countdown, Section(tab, "slaCountdown").GetProperty("kind").GetString());
        Assert.Equal(6, Section(tab, "stepPerformance").GetProperty("rows").GetArrayLength());
    }

    [Theory]
    [InlineData(PendingId)]
    [InlineData(ApprovedId)]
    [InlineData(ForReviewId)]
    [InlineData(CompletedId)]
    [InlineData(LateId)]
    [InlineData(RejectedId)]
    [InlineData(CancelledId)]
    public async Task TheSla_IsTheSameAsThePagesStrip(int id)
    {
        await using var host = Host();
        var client = AsRequester(host);

        var frame = await (await client.GetAsync($"{Base}/{id}")).Content.ReadFromJsonAsync<JsonElement>();
        var strip = frame.GetProperty("sla");
        var summary = Section(await Tab(client, id), "slaSummary");

        foreach (var field in new[] { "status", "targetWorkingDays", "startedAt", "dueDate", "remaining" })
        {
            Assert.Equal(strip.GetProperty(field).GetRawText(), summary.GetProperty(field).GetRawText());
        }
    }

    [Fact]
    public async Task AnOpenRequest_CountsDown_WithItsProjectionAndRisk()
    {
        await using var host = Host();

        var tab = await Tab(AsRequester(host), ApprovedId);

        var countdown = Section(tab, "slaCountdown");
        Assert.Equal((4.5m, "2026-12-15"), (countdown.GetProperty("days").GetDecimal(), countdown.GetProperty("dueDate").GetString()));
        var performance = Section(tab, "slaRequestPerformance");
        Assert.Equal("Low", performance.GetProperty("risk").GetString());
        Assert.Equal(JsonValueKind.Null, performance.GetProperty("projectedDelayDays").ValueKind);
        Assert.False(performance.GetProperty("usesCompanyHistory").GetBoolean());
        Assert.Equal(JsonValueKind.String, performance.GetProperty("projectedCompletion").ValueKind);
        var current = Section(tab, "stepPerformance").GetProperty("rows")[2];
        Assert.Equal(("clinic-scheduled", "InProgress", true), (current.GetProperty("key").GetString(), current.GetProperty("timeliness").GetString(), current.GetProperty("inProgress").GetBoolean()));
    }

    [Fact]
    public async Task AnOverdueRequest_IsBreached_WithHighRisk()
    {
        await using var host = Host(LateThursday);

        var tab = await Tab(AsRequester(host), ApprovedId);

        var countdown = Section(tab, "slaCountdown");
        Assert.Equal(("overdue", 1.5m, "Breached"), (countdown.GetProperty("kind").GetString(), countdown.GetProperty("days").GetDecimal(), countdown.GetProperty("status").GetString()));
        Assert.Equal("High", Section(tab, "slaRequestPerformance").GetProperty("risk").GetString());
        Assert.Equal("breached-open", Section(tab, "slaInsights").GetProperty("items")[0].GetProperty("key").GetString());
    }

    [Fact]
    public async Task ACompletedRequest_SaysMetOrBreached_WithoutAProjection()
    {
        await using var host = Host();
        var client = AsRequester(host);

        var met = await Tab(client, CompletedId);
        Assert.Equal("closed-met", Section(met, "slaInsights").GetProperty("items")[0].GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, Section(met, "slaRequestPerformance").GetProperty("risk").ValueKind);

        var late = await Tab(client, LateId);
        var item = Section(late, "slaInsights").GetProperty("items")[0];
        Assert.Equal("closed-breached", item.GetProperty("key").GetString());
        Assert.Equal(JsonValueKind.Null, Section(late, "slaRequestPerformance").GetProperty("projectedCompletion").ValueKind);
    }

    // ---- Section B ----

    [Fact]
    public async Task WithoutTheAnalyticsPermission_SectionBIsAbsent()
    {
        await using var host = Host();

        var tab = await Tab(AsRequester(host), ApprovedId);

        Assert.DoesNotContain(Types(tab), SectionB.Contains);
    }

    [Fact]
    public async Task WithTheAnalyticsPermission_SectionBHasTheClientsFigures_AndTheMinimumSample()
    {
        await using var host = Host();

        var tab = await Tab(AsAnalyst(host), ApprovedId);

        Assert.Equal([.. SectionA, .. SectionB], Types(tab));
        Assert.All(tab.GetProperty("sections").EnumerateArray(), s => Assert.False(s.TryGetProperty("error", out _)));

        // July to December 2026; December has 3 completed requests, below the minimum of 5.
        var months = Section(tab, "slaTrend").GetProperty("months");
        Assert.Equal(["2026-07", "2026-08", "2026-09", "2026-10", "2026-11", "2026-12"], months.EnumerateArray().Select(m => m.GetProperty("month").GetString()));
        Assert.Equal(92, months[0].GetProperty("compliancePercent").GetInt32());
        Assert.Equal((3, JsonValueKind.Null, true), (months[5].GetProperty("completed").GetInt32(), months[5].GetProperty("compliancePercent").ValueKind, months[5].GetProperty("notEnoughData").GetBoolean()));

        var ytd = Section(tab, "performanceMetricsYtd");
        Assert.Equal((140, 91, 3.8m, 13), (ytd.GetProperty("totalRequests").GetInt32(), ytd.GetProperty("compliancePercent").GetInt32(),
            ytd.GetProperty("averageCycleDays").GetDecimal(), ytd.GetProperty("delayed").GetInt32()));

        var related = Section(tab, "relatedPerformance");
        Assert.Equal(("HealthFirst Medical Center", 1.2m), (related.GetProperty("clinic").GetProperty("name").GetString(), related.GetProperty("clinic").GetProperty("averageDays").GetDecimal()));
        Assert.True(related.GetProperty("overallCycle").GetProperty("notEnoughData").GetBoolean());
        Assert.Equal(4, related.GetProperty("overallCycle").GetProperty("sample").GetInt32());
    }

    [Fact]
    public async Task SectionB_IsAggregatesOnly_WithNoRequestOrCrewMember()
    {
        await using var host = Host();

        var tab = await Tab(AsAnalyst(host), ApprovedId);

        var sectionB = string.Join("", tab.GetProperty("sections").EnumerateArray()
            .Where(s => SectionB.Contains(s.GetProperty("type").GetString())).Select(s => s.GetRawText()));
        Assert.DoesNotContain("Santos", sectionB, StringComparison.Ordinal);
        Assert.DoesNotContain("IMC-REQ", sectionB, StringComparison.Ordinal);
        Assert.DoesNotContain("MR-2026", sectionB, StringComparison.Ordinal);
        Assert.DoesNotContain("requestId", sectionB, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("/api/", sectionB, StringComparison.Ordinal);
    }

    [Fact]
    public async Task IfTheCompanyFiguresFail_SectionBIsSentAsErrors_AndTheRestStillLoads()
    {
        await using var host = Host(failAnalytics: true);

        var tab = await Tab(AsAnalyst(host), ApprovedId);

        foreach (var section in tab.GetProperty("sections").EnumerateArray())
        {
            var isB = SectionB.Contains(section.GetProperty("type").GetString());
            Assert.Equal(isB, section.TryGetProperty("error", out var error) && error.GetBoolean());
        }
    }

    // ---- Privacy and access ----

    [Theory]
    [InlineData(ApprovedId)]
    [InlineData(CompletedId)]
    [InlineData(CancelledId)]
    public async Task NoNoteOrClinicalText_ReachesTheTab(int id)
    {
        await using var host = Host();

        var response = await AsAnalyst(host).GetAsync($"{Base}/{id}/sla");
        var text = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
        Assert.DoesNotContain("Unfit", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Cleared", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AnotherClientsRequest_ADraft_AndAnUnknownRequest_AreNotFound_AndNotLogged()
    {
        await using var host = Host();

        Assert.Equal(HttpStatusCode.NotFound, (await AsRequester(host, client: OtherClient).GetAsync($"{Base}/{ApprovedId}/sla")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AsRequester(host).GetAsync($"{Base}/{DraftId}/sla")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await AsRequester(host).GetAsync($"{Base}/9999/sla")).StatusCode);
        Assert.DoesNotContain(Log(host).Entries, e => e.Event == AccessEvents.MedicalRequestViewed);
    }

    [Fact]
    public async Task WithoutTheViewPermission_TheTabIsForbidden_AndTheDenialLogged()
    {
        await using var host = Host();
        var client = host.CreateClient().SignedInAs(Requester, Client, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewSlaAnalytics);

        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"{Base}/{ApprovedId}/sla")).StatusCode);
        var denial = Assert.Single(Log(host).Entries);
        Assert.Equal(AccessEvents.AccessDenied, denial.Event);
        Assert.Contains("/sla", denial.Detail, StringComparison.Ordinal);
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
        Assert.Equal((AccessEvents.MedicalRequestViewed, $"request {ApprovedId}: sla"), (entry.Event, entry.Detail));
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

        var response = await AsRequester(host).GetAsync($"{Base}/{ApprovedId}/sla");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("slaSummary", text, StringComparison.Ordinal);
        Assert.DoesNotContain("OnTrack", text, StringComparison.Ordinal);
    }

    // ---- The world ----

    private static StatusChangeView To(MedicalRequestStage from, MedicalRequestStage to, DateTimeOffset at, int by = MedicalOfficer) =>
        new(from, to, at, by, Secret);

    /// <summary>The way to <paramref name="stage"/>: approved Monday, scheduled Wednesday, checked in and results Thursday, completed Friday.</summary>
    private static List<StatusChangeView> Path(MedicalRequestStage stage, TimeSpan? lateBy = null)
    {
        var late = lateBy ?? TimeSpan.Zero;
        var path = new List<StatusChangeView> { new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester) };
        var steps = new (MedicalRequestStage To, DateTimeOffset At)[]
        {
            (MedicalRequestStage.Approved, Approved),
            (MedicalRequestStage.Scheduled, Approved.AddDays(2)),
            (MedicalRequestStage.InProgress, Approved.AddDays(3) + late),
            (MedicalRequestStage.ForReview, Approved.AddDays(3).AddHours(5) + late),
            (MedicalRequestStage.Completed, Approved.AddDays(4) + late),
        };
        var from = MedicalRequestStage.PendingApproval;
        foreach (var (to, at) in steps.Take(RequestMilestones.Rank(stage)))
        {
            path.Add(To(from, to, at));
            from = to;
        }

        return path;
    }

    private static ResultsData Results(DateTimeOffset recordedAt) =>
        new(MedicalResult.Unfit, MedicalClearance.NotCleared, Secret, recordedAt, null, recordedAt, MedicalOfficer, [], null);

    private static RequestDetailData Request(int id, MedicalRequestStage stage, IReadOnlyList<StatusChangeView>? history = null) => new(
        id, stage, "MR-2026-003000", stage == MedicalRequestStage.Draft ? null : "IMC-REQ-2026-003000",
        Requester, stage == MedicalRequestStage.Draft ? null : Requester,
        new CrewSummaryData(CrewMemberId, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
        new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), 5, [new NamedReference(1, "PEME")],
        null, "HR – Manning & Deployment", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Standard, CoverageType.CompanyCovered, null,
        stage == MedicalRequestStage.Draft ? null : Submitted, new DateOnly(2027, 2, 26), new DateOnly(2026, 12, 10), "HealthFirst Medical Center", 3,
        null, null, history ?? (stage == MedicalRequestStage.Draft ? [] : Path(stage)),
        new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard", 41));

    private static readonly TimeSpan TenDays = TimeSpan.FromDays(10);

    private static readonly Dictionary<int, RequestDetailData> Requests = new()
    {
        [PendingId] = Request(PendingId, MedicalRequestStage.PendingApproval),
        [ApprovedId] = Request(ApprovedId, MedicalRequestStage.Approved),
        [ForReviewId] = Request(ForReviewId, MedicalRequestStage.ForReview) with { Results = Results(Approved.AddDays(3).AddHours(5)) },
        [CompletedId] = Request(CompletedId, MedicalRequestStage.Completed) with
        {
            Results = Results(Approved.AddDays(3).AddHours(5)), CompletedAt = Approved.AddDays(4),
        },
        [LateId] = Request(LateId, MedicalRequestStage.Completed, Path(MedicalRequestStage.Completed, TenDays)) with
        {
            Results = Results(Approved.AddDays(3).AddHours(5) + TenDays), CompletedAt = Approved.AddDays(4) + TenDays,
        },
        [RejectedId] = Request(RejectedId, MedicalRequestStage.Rejected,
            [new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester),
             To(MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected, Approved)]),
        [CancelledId] = Request(CancelledId, MedicalRequestStage.Cancelled,
            [.. Path(MedicalRequestStage.Scheduled), To(MedicalRequestStage.Scheduled, MedicalRequestStage.Cancelled, Approved.AddDays(2), Requester)]) with
        {
            Cancellation = new CancellationData(Approved.AddDays(2), Requester, "crew-unavailable", "Crew member unavailable"),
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

    private sealed class WorldTracking : IProcessTrackingStore
    {
        public Task<ProcessTrackingData?> ReadAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<ProcessTrackingData?>(new(DraftCreated, ProcessSnapshotJson.Write(StandardProcessDefinition.Steps)));

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRoleNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, IReadOnlyList<string>>>(new Dictionary<int, IReadOnlyList<string>>());
    }

    /// <summary>Client 1's company figures (another client has none); the clinic is the request's (id 41).</summary>
    private sealed class WorldFigures(ICurrentClient currentClient, bool fail) : ISlaPerformanceStore
    {
        private bool Ours => currentClient.ClientId == Client;

        public Task<SlaPerformanceSettings> SettingsAsync(CancellationToken cancellationToken) => Task.FromResult(SlaPerformanceSettings.Default);

        public Task<IReadOnlyList<StepMedian>> StepMediansAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<StepMedian>>([]);

        public Task<IReadOnlyList<MonthCompliance>> MonthlyComplianceAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            fail
                ? throw new InvalidOperationException("The figures couldn't be read.")
                : Task.FromResult<IReadOnlyList<MonthCompliance>>(Ours
                    ? [new MonthCompliance(new DateOnly(2026, 7, 1), 12, 11), new MonthCompliance(new DateOnly(2026, 12, 1), 3, 3)]
                    : []);

        public Task<PeriodTotals> TotalsAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(Ours ? new PeriodTotals(140, 127, 13, 3.84m) : new PeriodTotals(0, 0, 0, null));

        public Task<AverageFigure> ClinicAverageAsync(int clinicId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(Ours && clinicId == 41 ? new AverageFigure(1.23m, 34) : new AverageFigure(null, 0));

        public Task<AverageFigure> ApprovalAverageAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(Ours ? new AverageFigure(0.8m, 140) : new AverageFigure(null, 0));

        public Task<AverageFigure> OverallCycleAverageAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(Ours ? new AverageFigure(4.6m, 4) : new AverageFigure(null, 0));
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
