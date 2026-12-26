using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// One request of client 1 in a chosen status, in memory with a fixed clock, and the hosts and sessions to read it with:
/// shared by the tests of the tracking flow (medical-request-tracking.md, section 4.2).
/// </summary>
internal static class TrackingWorld
{
    public const string Base = "/api/medical-requests";
    public const int Client = 1;
    public const int Requester = 7;
    public const int MedicalOfficer = 9;
    public const int TeamReader = 11;
    public const int Stranger = 12;
    public const int CrewMemberId = 458;
    public const int RequestId = 3001;
    public const int PassportId = 31;
    public const int RadiologyId = 33;
    public const string Secret = "SECRET-CLINICAL-TEXT";
    public const string ResultName = "SECRET-RESULT-NAME";

    // Monday 7 December 2026, Manila: drafted 08:30, submitted 09:30, approved 11:30. Tuesday 8 is a holiday; now is Wednesday noon.
    public static readonly DateTimeOffset DraftCreated = new(2026, 12, 7, 8, 30, 0, TimeSpan.FromHours(8));
    public static readonly DateTimeOffset Submitted = DraftCreated.AddHours(1);
    public static readonly DateTimeOffset Approved = Submitted.AddHours(2);
    public static readonly DateTimeOffset Now = new(2026, 12, 9, 12, 0, 0, TimeSpan.FromHours(8));

    /// <summary>Another definition: its own names and owners, two working days a step.</summary>
    public static readonly IReadOnlyList<ProcessStep> Vaccination =
        [.. StandardProcessDefinition.Steps.Select(s => s with { Name = $"Vaccination: {s.Name}", ResponsibleRole = "Clinic nurse", TargetWorkingDays = 2m })];

    /// <summary>The API with the real services over <paramref name="world"/>, holding one request in <paramref name="stage"/>.</summary>
    public static WebApplicationFactory<Program> Host(ApiFactory factory, World world, MedicalRequestStage stage, IReadOnlyList<ProcessStep>? steps = null)
    {
        world.Data = Request(stage);
        world.Steps = steps ?? StandardProcessDefinition.Steps;
        return factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddScoped<IRequestDetailStore>(sp => new DetailStore(world, sp.GetRequiredService<ICurrentClient>()));
            services.AddScoped<IProcessTrackingStore>(_ => world);
            services.AddScoped<IDocumentsTabStore>(_ => world);
            services.AddScoped<IRequestTrackingStore>(_ => new FactsStore(world));
            services.AddScoped<ISlaPerformanceStore>(_ => new NoCompanyFigures());
            services.AddScoped<IRequestViewHistory>(sp => new LoggedViews(sp.GetRequiredService<RecordingAccessLog>()));
            services.AddScoped<IRequestTrackingViewStore>(_ => world);
            services.AddScoped<IRequestAuditStore>(sp => new JournalStore(sp.GetRequiredService<RecordingAccessLog>()));
            services.AddScoped<IWorkingCalendars>(_ => world);
            services.AddSingleton<TimeProvider>(new FixedClock());
        }));
    }

    public static RecordingAccessLog Log(WebApplicationFactory<Program> host) => host.Services.GetRequiredService<RecordingAccessLog>();

    public static HttpClient As(WebApplicationFactory<Program> host, int user, params string[] permissions) =>
        host.CreateClient().SignedInAs(user, Client, [Permissions.MedicalRequestsView, .. permissions]);

    public static HttpClient AsRequester(WebApplicationFactory<Program> host, params string[] more) =>
        As(host, Requester, [Permissions.MedicalRequestsCreate, .. more]);

    // ---- The world ----

    private static List<StatusChangeView> History(MedicalRequestStage stage)
    {
        if (stage == MedicalRequestStage.Draft)
        {
            return [];
        }

        var last = stage switch
        {
            MedicalRequestStage.Rejected => MedicalRequestStage.PendingApproval,
            MedicalRequestStage.Cancelled => MedicalRequestStage.Scheduled,
            _ => stage,
        };
        var path = new List<StatusChangeView> { new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester) };
        (MedicalRequestStage To, DateTimeOffset At)[] steps =
        [
            (MedicalRequestStage.Approved, Approved), (MedicalRequestStage.Scheduled, Approved.AddHours(1)), (MedicalRequestStage.InProgress, Approved.AddHours(2)),
            (MedicalRequestStage.ForReview, Approved.AddHours(3)), (MedicalRequestStage.Completed, Approved.AddHours(4)),
        ];
        foreach (var (to, at) in steps.Take(RequestMilestones.Rank(last)))
        {
            path.Add(new StatusChangeView(path[^1].ToStatus, to, at, MedicalOfficer, Secret));
        }

        if (last != stage)
        {
            path.Add(new StatusChangeView(last, stage, Approved.AddHours(5), MedicalOfficer, Secret));
        }

        return path;
    }

    public static RequestDetailData Request(MedicalRequestStage stage)
    {
        var draft = stage == MedicalRequestStage.Draft;
        return new RequestDetailData(
            RequestId, stage, "MR-2026-003001", draft ? null : "IMC-REQ-2026-003001", Requester, draft ? null : Requester,
            new CrewSummaryData(CrewMemberId, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
            new NamedReference(1, "PEME (Pre-Employment Medical Examination)"), null, [new NamedReference(1, "PEME")],
            null, "HR – Manning & Deployment", MedicalRequestKind.MedicalService, null, MedicalRequestPriority.Standard, CoverageType.CompanyCovered, null,
            draft ? null : Submitted, new DateOnly(2027, 2, 26), new DateOnly(2026, 12, 15), "HealthFirst Medical Center", 5,
            null, null, History(stage), new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard"))
        {
            Confirmation = stage == MedicalRequestStage.Scheduled ? new ScheduleConfirmationData("WC-1", Approved.AddHours(1), MedicalOfficer, 0) : null,
            Examination = stage == MedicalRequestStage.InProgress ? new ExaminationData(Approved.AddHours(2), MedicalOfficer, 2, 1) : null,
            Results = stage is MedicalRequestStage.ForReview or MedicalRequestStage.Completed
                ? new ResultsData(MedicalResult.Unfit, MedicalClearance.NotCleared, Secret, Approved.AddHours(3), null, Approved.AddHours(3), MedicalOfficer, [], null)
                : null,
            CompletedAt = stage == MedicalRequestStage.Completed ? Approved.AddHours(4) : null,
            Cancellation = stage == MedicalRequestStage.Cancelled ? new CancellationData(Approved.AddHours(5), MedicalOfficer, "crew-unavailable", "Crew member unavailable") : null,
            Finalization = stage == MedicalRequestStage.Completed
                ? new FinalizationData(Approved.AddHours(4), MedicalOfficer, Secret, "Replacement requested", "Planning & Deployment")
                : null,
        };
    }

    /// <summary>Two tests and the evaluation, as far as the status takes them; their results once recorded.</summary>
    private static IReadOnlyList<ScheduledProcedureView> Procedures(MedicalRequestStage stage)
    {
        if (stage is not (MedicalRequestStage.Scheduled or MedicalRequestStage.InProgress or MedicalRequestStage.ForReview or MedicalRequestStage.Completed))
        {
            return [];
        }

        var recorded = stage is MedicalRequestStage.ForReview or MedicalRequestStage.Completed;
        var result = recorded ? new ProcedureResultData("abnormal", ResultName, ResultStatus.Flagged) : null;
        return
        [
            new(1, "Chest X-Ray", ProcedureKind.Examination, false, stage == MedicalRequestStage.Scheduled ? ProcedureStatus.Pending : ProcedureStatus.Completed, stage == MedicalRequestStage.Scheduled ? null : Approved.AddHours(2), Result: result),
            new(2, "Drug Test", ProcedureKind.Examination, false, recorded ? ProcedureStatus.Completed : ProcedureStatus.Pending, recorded ? Approved.AddHours(3) : null, Result: result),
            new(3, "Medical Evaluation", ProcedureKind.Evaluation, false, recorded ? ProcedureStatus.Completed : ProcedureStatus.Pending, recorded ? Approved.AddHours(3) : null),
        ];
    }

    public sealed class World : IProcessTrackingStore, IDocumentsTabStore, IRequestTrackingViewStore, IWorkingCalendars
    {
        public RequestDetailData Data { get; set; } = Request(MedicalRequestStage.Draft);
        public IReadOnlyList<ProcessStep> Steps { get; set; } = [];
        public IReadOnlyList<TrackingActivityFact> Activities { get; set; } = [];
        public IReadOnlyList<RequirementData> Requirements { get; set; } = [];
        public TrackingAssigneeView? Assignee { get; set; }
        public IReadOnlyList<TrackingLinkView> Links { get; set; } = [];
        public IReadOnlyList<AssignmentHistoryRowView> Assignments { get; set; } = [];
        public DateTimeOffset? LastReminderAt { get; set; }

        /// <summary>Whether the attachments, procedures and remarks may be read: View Tracking reads none of them.</summary>
        public bool FullPage { get; init; }

        /// <summary>Something beside the request was read.</summary>
        public bool ReadMore { get; private set; }

        private Task<T> Read<T>(T value)
        {
            ReadMore = true;
            return Task.FromResult(value);
        }

        public Task<ProcessTrackingData?> ReadAsync(int requestId, CancellationToken cancellationToken) =>
            Read<ProcessTrackingData?>(new(DraftCreated, ProcessSnapshotJson.Write(Steps)) { Activities = Activities });

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRoleNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Read<IReadOnlyDictionary<int, IReadOnlyList<string>>>(new Dictionary<int, IReadOnlyList<string>> { [MedicalOfficer] = ["Medical Officer"] });

        public Task<IReadOnlyList<RequirementData>> RequirementsAsync(int requestId, CancellationToken cancellationToken) => Read(Requirements);

        public Task<IReadOnlyList<ReviewDocumentData>> DocumentsAsync(int requestId, CancellationToken cancellationToken) => Read(Documents);

        public IReadOnlyList<ReviewDocumentData> Documents =>
        [
            new(PassportId, "passport.pdf", 12, "Valid ID / Passport", "application/pdf", 8, DocumentStage.RequestCreation, DocumentSensitivity.Standard,
                Requester, DraftCreated, DocumentVerificationStatus.Verified, MedicalOfficer, null, null, null, null, null, false, 7u),
            new(RadiologyId, "cxr-santos.pdf", 20, "Radiology Report", "application/pdf", 8, DocumentStage.MedicalExamination, DocumentSensitivity.Clinical,
                Requester, Approved.AddHours(2), null, null, null, null, null, null, null, false, 9u),
        ];

        public Task<IReadOnlyList<string>> VerifierRolesAsync(CancellationToken cancellationToken) => Read<IReadOnlyList<string>>([]);

        public Task<TrackingAssigneeView?> AssigneeAsync(int requestId, CancellationToken cancellationToken) => Read(Assignee);

        public Task<IReadOnlyList<TrackingLinkView>> LinksAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) => Read(Links);

        public Task<IReadOnlyList<AssignmentHistoryRowView>> AssignmentsAsync(int requestId, CancellationToken cancellationToken) => Read(Assignments);

        public Task<DateTimeOffset?> LastReminderAtAsync(int requestId, CancellationToken cancellationToken) => Read(LastReminderAt);

        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), [new DateOnly(2026, 12, 8)]));
    }

    /// <summary>Client 1's request: its creator, an approver, and a team member who only reads it.</summary>
    public sealed class DetailStore(World world, ICurrentClient currentClient) : IRequestDetailStore
    {
        public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
        {
            var data = world.Data;
            var found = currentClient.ClientId == Client && requestId == data.Id;
            return Task.FromResult(
                found && viewer.UserId == TeamReader && viewer.CanViewTeam && data.Stage != MedicalRequestStage.Draft ? data with { ReadOnly = true }
                : found && (viewer.UserId == Requester || (viewer.CanApprove && data.Stage != MedicalRequestStage.Draft)) ? data
                : null);
        }

        public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
            world.FullPage
                ? Task.FromResult<IReadOnlyList<RequestDocumentData>>([.. world.Documents.Select(d => new RequestDocumentData(d.Id, d.FileName, d.DocumentType, d.ContentType, d.SizeBytes, d.UploadedAt, d.Stage, d.Sensitivity, d.UploadedBy))])
                : throw new InvalidOperationException("View Tracking reads no attachment.");

        public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) =>
            world.FullPage ? Task.FromResult(Procedures(world.Data.Stage)) : throw new InvalidOperationException("View Tracking reads no procedure or result.");

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult<IncludedDocumentFile?>(null);

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [Requester] = "Ana Reyes", [MedicalOfficer] = "Dr. Cruz" });

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApproverRole>>([new ApproverRole(SystemRoles.MedicalOfficer, "Medical Officer")]);

        public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>([]);

        public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) =>
            world.FullPage
                ? Task.FromResult(new RequestDetailsExtras("Demo Maritime", "Please schedule in the morning.", null, null, [new RequestComponentView("Chest X-Ray", false)]))
                : throw new InvalidOperationException("View Tracking reads no remarks.");
    }

    /// <summary>The hub's facts about the same request; nothing else of the hub is used.</summary>
    public sealed class FactsStore(World world) : IRequestTrackingStore
    {
        public Task<IReadOnlyList<TrackingFacts>> FactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken)
        {
            var data = world.Data;
            return Task.FromResult<IReadOnlyList<TrackingFacts>>([new TrackingFacts(Assert.Single(requestIds), data.RequestedAt, data.History, new RequestIssueFacts(
                SlaCalculator.FactsFor(data.Stage, data.History, data.RequestedAt, data.CompletedAt, data.PurposeSlaTargetWorkingDays, data.Results?.RecordedAt),
                data.AppointmentDate, "Asia/Manila", EscalationOpen: false, world.Steps, world.Requirements, world.Documents))]);
        }

        public Task<TrackingPage> ListAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingSort sort, bool descending, int page, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<TrackingGroupPage> GroupsAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, int page, int pageSize, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<int, int>> GroupMembersAsync(TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, IReadOnlyCollection<int> keys, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<int>> IdsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<TrackingFilterOptionsView> FilterOptionsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<MedicalRequestStage, int>> StageCountsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<decimal>> TurnaroundDaysAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<ClearedRequest>> ClearedAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<TrackingExportFacts>> ExportFactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<TrackingMatchData> MatchAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private static MedicalRequestEvent Row(long id, string code, RequestEventCategory category, EventSensitivity sensitivity, string parameters = "{}") => new()
    {
        Id = id, ClientId = Client, MedicalRequestId = RequestId, ChainSeq = id, OccurredAt = Submitted.AddHours(id).ToUniversalTime(), ActionCode = code, Category = category,
        Sensitivity = sensitivity, Parameters = parameters, SearchText = code, ActorUserId = MedicalOfficer, ActorRoles = "Medical Officer", Channel = EventChannel.WebPortal,
        PrevHash = new byte[32], Hash = new byte[32],
    };

    private static readonly MedicalRequestEvent[] Journal =
    [
        Row(1, "draft.created", RequestEventCategory.Request, EventSensitivity.Standard),
        Row(2, "request.submitted", RequestEventCategory.Request, EventSensitivity.Standard, """{"number":"IMC-REQ-2026-003001"}"""),
        Row(3, "approval.approved", RequestEventCategory.Approval, EventSensitivity.Standard),
        Row(4, "schedule.confirmed", RequestEventCategory.Scheduling, EventSensitivity.Standard, """{"clinicId":41,"date":"2026-12-10","time":"09:00"}"""),
        Row(5, "cost.estimated", RequestEventCategory.Cost, EventSensitivity.Financial, """{"amount":"7800.00","currency":"PHP"}"""),
        Row(6, "examination.checked-in", RequestEventCategory.Examination, EventSensitivity.Standard),
        Row(7, "results.recorded", RequestEventCategory.Results, EventSensitivity.Clinical, """{"clearance":"NotCleared"}"""),
        Row(8, "access.request-viewed", RequestEventCategory.Access, EventSensitivity.Standard),
        Row(9, "access.audit-viewed", RequestEventCategory.Access, EventSensitivity.Standard),
    ];

    /// <summary>The journal, with the real store's order and what the viewer's query leaves out.</summary>
    public sealed class JournalStore(RecordingAccessLog log) : IRequestAuditStore
    {
        public Task<(IReadOnlyList<MedicalRequestEvent> Rows, int Total)> ListAsync(int requestId, AuditListQuery query, CancellationToken cancellationToken)
        {
            var rows = Journal
                .Where(e => (query.IncludeFinancial || e.Sensitivity != EventSensitivity.Financial) && (query.IncludeAccess || e.Category != RequestEventCategory.Access))
                .OrderByDescending(e => e.OccurredAt).ToList();
            return Task.FromResult<(IReadOnlyList<MedicalRequestEvent>, int)>(([.. rows.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)], rows.Count));
        }

        public Task<EventLookups> LookupsAsync(IReadOnlyCollection<MedicalRequestEvent> rows, CancellationToken cancellationToken) =>
            Task.FromResult(new EventLookups(
                new Dictionary<int, string> { [41] = "HealthFirst Medical Center" }, new Dictionary<int, string>(), new Dictionary<(ReasonList, string), string>()));

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [MedicalOfficer] = "Dr. Cruz" });

        public Task<bool> ViewLoggedSinceAsync(int requestId, int userId, string actionCode, DateTimeOffset since, CancellationToken cancellationToken) =>
            Task.FromResult(log.Entries.Any(e => e.Journal?.ActionCode == actionCode));

        public Task<IReadOnlyList<MedicalRequestVersion>> VersionsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<AccessLogRow>> ActorRowsAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<DateTimeOffset?> JournalStartedAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<string, string?>> VersionRolesAsync(int requestId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRolesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyDictionary<(ExternalContactKind Kind, int Id), string>> ContactNamesAsync(IReadOnlyCollection<(ExternalContactKind Kind, int Id)> contacts, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    public sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now.ToUniversalTime();
    }

    /// <summary>A view counts as recent once this test's log has one.</summary>
    public sealed class LoggedViews(RecordingAccessLog log) : IRequestViewHistory
    {
        public Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken) =>
            Task.FromResult(log.Entries.Any(e => e.Event == AccessEvents.MedicalRequestViewed && e.Detail?.StartsWith($"request {requestId}: ", StringComparison.Ordinal) == true));
    }

    /// <summary>A company without finished requests.</summary>
    public sealed class NoCompanyFigures : ISlaPerformanceStore
    {
        public Task<SlaPerformanceSettings> SettingsAsync(CancellationToken cancellationToken) => Task.FromResult(SlaPerformanceSettings.Default);

        public Task<IReadOnlyList<StepMedian>> StepMediansAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StepMedian>>([]);

        public Task<IReadOnlyList<MonthCompliance>> MonthlyComplianceAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<MonthCompliance>>([]);

        public Task<PeriodTotals> TotalsAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => Task.FromResult(new PeriodTotals(0, 0, 0, null));

        public Task<AverageFigure> ClinicAverageAsync(int clinicId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => Task.FromResult(new AverageFigure(null, 0));

        public Task<AverageFigure> ApprovalAverageAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => Task.FromResult(new AverageFigure(null, 0));

        public Task<AverageFigure> OverallCycleAverageAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) => Task.FromResult(new AverageFigure(null, 0));
    }
}
