using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The detail page's views (medical-request-detail.md, sections 3.1 and 3.2): the builder and the service.</summary>
public sealed class RequestDetailServiceTests
{
    private const int Requester = 7;
    private const int MedicalOfficer = 9;

    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private static readonly WorkingCalendar Calendar = new(Manila, [new DateOnly(2026, 12, 25), new DateOnly(2026, 12, 30)]);

    // Submitted Monday 7 December 2026, 09:30 Manila.
    private static readonly DateTimeOffset Submitted = new(2026, 12, 7, 9, 30, 0, TimeSpan.FromHours(8));

    private static RequestDetailData Data(
        MedicalRequestStage stage = MedicalRequestStage.PendingApproval,
        IReadOnlyList<StatusChangeView>? history = null,
        DateOnly? appointment = null,
        int? turnaround = null,
        int? slaTarget = null) => new(
        1924,
        stage,
        "MR-2026-000231",
        stage == MedicalRequestStage.Draft ? null : "IMC-REQ-2026-000001",
        Requester,
        stage == MedicalRequestStage.Draft ? null : Requester,
        new CrewSummaryData(458, "Santos", "Jhiron", "CR-10456", "Able Seaman", true),
        new NamedReference(1, "PEME (Pre-Employment Medical Examination)"),
        slaTarget,
        [new NamedReference(1, "PEME"), new NamedReference(2, "Drug Test")],
        new DeploymentSummaryView("MV Pacific Star", new DateOnly(2027, 3, 1)),
        "Crewing Department",
        MedicalRequestKind.MedicalService,
        null,
        MedicalRequestPriority.Urgent,
        CoverageType.PartiallyCovered,
        60,
        stage == MedicalRequestStage.Draft ? null : Submitted,
        new DateOnly(2026, 12, 18),
        appointment,
        appointment is null ? null : "HealthFirst Medical Center",
        turnaround,
        null,
        null,
        history ?? (stage == MedicalRequestStage.Draft ? [] : [new StatusChangeView(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester)]));

    private static readonly RequestViewerContext AsRequester = new(true, true, true, false, false);

    [Fact]
    public void TheDetail_HasTheHeaderStripAndTracker()
    {
        var detail = RequestDetailBuilder.Detail(Data(), AsRequester, Calendar, Submitted.AddHours(1));

        Assert.Equal("IMC-REQ-2026-000001", detail.RequestNumber);
        Assert.Equal(new CrewSummaryView(458, "Santos, Jhiron", "CR-10456", "JS", "Able Seaman", "MV Pacific Star", "Active"), detail.Crew);
        Assert.Equal(["PEME", "Drug Test"], detail.ServicePurpose.Services);
        Assert.Equal(new TargetCompletionView(new DateOnly(2026, 12, 18), 9), detail.TargetCompletion);
        Assert.Equal(new SlaView(SlaStatus.NotStarted, 5, "approval", null, null, null), detail.Sla);
        Assert.Equal(6, detail.Milestones.Count);
        Assert.Equal([RequestAction.Edit, RequestAction.Escalate, RequestAction.Cancel], detail.AllowedActions);
        Assert.DoesNotContain(RequestDetailTabs.AuditTrail, detail.VisibleTabs);
    }

    [Fact]
    public void ThePurposeTarget_SetsTheSla_FromApproval()
    {
        var approved = Submitted.AddHours(2);
        var detail = RequestDetailBuilder.Detail(
            Data(MedicalRequestStage.Approved,
            [
                new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester),
                new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, approved, MedicalOfficer),
            ], slaTarget: 3),
            AsRequester, Calendar, approved.AddHours(1));

        Assert.Equal(SlaStatus.OnTrack, detail.Sla.Status);
        Assert.Equal(3, detail.Sla.TargetWorkingDays);
        Assert.Equal(approved, detail.Sla.StartedAt);
        Assert.Equal(new DateOnly(2026, 12, 10), detail.Sla.DueDate);
    }

    [Fact]
    public void TheOverviewTimeline_NamesWhoDidEachStep_AndFlagsWhatWaitsForApproval()
    {
        var timeline = RequestDetailBuilder.Timeline(Data(), new Dictionary<int, string> { [Requester] = "Ana Reyes" });

        Assert.Equal(
            [
                new OverviewTimelineItem("created", "completed", Submitted, null, "Crewing Department"),
                new OverviewTimelineItem("approved", "next", null, null, null),
                new OverviewTimelineItem("clinic-scheduled", "after-approval", null, null, null),
                new OverviewTimelineItem("medical-examination", "pending", null, null, null),
                new OverviewTimelineItem("results-clearance", "pending", null, null, null),
                new OverviewTimelineItem("fit-to-work", "pending", null, null, null),
            ],
            timeline);
    }

    [Fact]
    public void AnApprovedStep_NamesTheApprover()
    {
        var approved = Submitted.AddHours(2);
        var timeline = RequestDetailBuilder.Timeline(
            Data(MedicalRequestStage.Approved,
            [
                new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester),
                new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, approved, MedicalOfficer),
            ]),
            new Dictionary<int, string> { [MedicalOfficer] = "Dr. Cruz" });

        Assert.Equal(new OverviewTimelineItem("approved", "completed", approved, null, "Dr. Cruz"), timeline[1]);
        Assert.Equal("next", timeline[2].State);
    }

    [Fact]
    public void TheEstimatedCompletion_IsNoneBeforeApproval()
    {
        var data = Data();
        Assert.Null(RequestDetailBuilder.EstimatedCompletion(data, RequestDetailBuilder.Sla(data, Calendar, Submitted), Calendar));
    }

    [Fact]
    public void TheEstimatedCompletion_IsTheAppointmentPlusTurnaround_ElseTheSlaDueDate()
    {
        var withAppointment = Data(MedicalRequestStage.Scheduled, [], appointment: new DateOnly(2026, 12, 22), turnaround: 3);
        var withoutTurnaround = Data(MedicalRequestStage.Scheduled, [], appointment: new DateOnly(2026, 12, 22));

        // From Tue 22 December: Wed 23, Thu 24, (Fri 25), Mon 28.
        Assert.Equal(
            new DateOnly(2026, 12, 28),
            RequestDetailBuilder.EstimatedCompletion(withAppointment, RequestDetailBuilder.Sla(withAppointment, Calendar, Submitted), Calendar));
        var sla = RequestDetailBuilder.Sla(withoutTurnaround, Calendar, Submitted);
        Assert.Equal(sla.DueDate, RequestDetailBuilder.EstimatedCompletion(withoutTurnaround, sla, Calendar));
    }

    [Fact]
    public async Task ADraft_AnswersOnlyItsReference()
    {
        var service = Service(Data(MedicalRequestStage.Draft), Requester, Permissions.MedicalRequestsCreate);

        var outcome = (await service.GetAsync(1924, CancellationToken.None))!;

        Assert.Null(outcome.Detail);
        Assert.Equal(new DraftReferenceView(1924, MedicalRequestStage.Draft, "MR-2026-000231"), outcome.Draft);
        Assert.Null(await service.GetOverviewAsync(1924, CancellationToken.None));
    }

    [Fact]
    public async Task ARequestTheStoreDoesNotReturn_IsNotFound()
    {
        var service = Service(null, Requester, Permissions.MedicalRequestsCreate);

        Assert.Null(await service.GetAsync(1924, CancellationToken.None));
        Assert.Null(await service.GetOverviewAsync(1924, CancellationToken.None));
    }

    [Fact]
    public async Task WithoutASignedInUser_NothingIsRead()
    {
        var store = new FakeStore(Data());
        var service = new RequestDetailService(store, new FakeCalendars(), new FakeUser(null), new FakePermissions(), new FakeStorage(), TimeProvider.System);

        Assert.Null(await service.GetAsync(1924, CancellationToken.None));
        Assert.False(store.Searched);
    }

    [Fact]
    public async Task TheOverview_LeavesAdministratorOutOfTheApprovers_AndGivesTheApproverTheirTurn()
    {
        var service = Service(Data(), MedicalOfficer, Permissions.MedicalRequestsApprove, Permissions.AuditView);

        var overview = (await service.GetOverviewAsync(1924, CancellationToken.None))!;

        Assert.Equal(["Medical Officer"], overview.Initiation.Callout.Params.ApproverRoles);
        Assert.Equal(NextActionResolver.ApprovalRequired, overview.NextAction.Key);
        Assert.True(overview.NextAction.YourTurn);
        Assert.Equal("pending-approval", overview.Initiation.Callout.Key);
        Assert.Equal(new CoverageView(CoverageType.PartiallyCovered, 60), overview.Creation.Coverage);
        Assert.Equal("Crewing Department", overview.Creation.RequestedBy);
        Assert.Equal(458, overview.CrewMemberId);
        Assert.Single(overview.InitialDocuments);
    }

    [Fact]
    public async Task TheStore_IsAskedWithTheViewersApprovePermission()
    {
        var store = new FakeStore(Data());
        var service = new RequestDetailService(
            store, new FakeCalendars(), new FakeUser(MedicalOfficer), new FakePermissions(Permissions.MedicalRequestsApprove), new FakeStorage(), TimeProvider.System);

        await service.GetAsync(1924, CancellationToken.None);

        Assert.Equal((MedicalOfficer, true), store.AskedAs);
    }

    [Fact]
    public async Task AnIncludedDocument_IsServed_WithTheCrewMemberForTheLog()
    {
        var service = Service(Data(), Requester, Permissions.MedicalRequestsCreate);

        var content = (await service.GetDocumentAsync(1924, 31, CancellationToken.None))!;

        Assert.Equal((1924, 31, 458, "passport.pdf"), (content.DraftId, content.AttachmentId, content.CrewMemberId, content.FileName));
        await using var stream = (await content.OpenAsync(CancellationToken.None))!;
        Assert.Equal(4, stream.Length);
    }

    [Fact]
    public async Task ADocument_IsNotServed_ForADraft_AnotherAttachment_OrARequestTheViewerCantOpen()
    {
        Assert.Null(await Service(Data(), Requester).GetDocumentAsync(1924, 32, CancellationToken.None));
        Assert.Null(await Service(Data(MedicalRequestStage.Draft), Requester).GetDocumentAsync(1924, 31, CancellationToken.None));
        Assert.Null(await Service(null, Requester).GetDocumentAsync(1924, 31, CancellationToken.None));
    }

    private static RequestDetailService Service(RequestDetailData? data, int userId, params string[] permissions) =>
        new(new FakeStore(data), new FakeCalendars(), new FakeUser(userId), new FakePermissions(permissions), new FakeStorage(), TimeProvider.System);

    private sealed class FakeStore(RequestDetailData? data) : IRequestDetailStore
    {
        public bool Searched { get; private set; }

        public (int UserId, bool CanApprove)? AskedAs { get; private set; }

        public Task<RequestDetailData?> FindAsync(int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
        {
            Searched = true;
            AskedAs = (viewerUserId, viewerCanApprove);
            return Task.FromResult(data?.Id == requestId ? data : null);
        }

        public Task<IReadOnlyList<InitialDocumentView>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InitialDocumentView>>([new InitialDocumentView(31, "passport.pdf", "Passport", "application/pdf", 2048)]);

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult(attachmentId == 31 ? new IncludedDocumentFile(31, "passport.pdf", "application/pdf", 4, "key-31") : null);

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [Requester] = "Ana Reyes" });

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApproverRole>>(
                [new ApproverRole(SystemRoles.Administrator, "Administrator"), new ApproverRole(SystemRoles.MedicalOfficer, "Medical Officer")]);
    }

    private sealed class FakeStorage : IFileStorage
    {
        public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(key == "key-31" ? new MemoryStream("%PDF"u8.ToArray()) : null);

        public Task<bool> TryDeleteAsync(string key, CancellationToken cancellationToken) => Task.FromResult(true);
    }

    private sealed class FakeCalendars : IWorkingCalendars
    {
        public Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken) => Task.FromResult(Calendar);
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
