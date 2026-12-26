using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Storage;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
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
    public void ACancelledRequest_OffersReopen_InTime_WithBothPermissions_AndOnlyOnce()
    {
        var cancelled = Data() with { Stage = MedicalRequestStage.Cancelled, Cancellation = new CancellationData(Submitted.AddDays(1), 5, "other", "Other") };
        var viewer = AsRequester with { CanCreate = true, CanReopen = true };

        IReadOnlyList<RequestAction> Offered(RequestDetailData data, RequestViewerContext who, int days) =>
            RequestDetailBuilder.Detail(data, who, Calendar, Submitted.AddDays(1 + days)).AllowedActions;

        Assert.Equal([RequestAction.Reopen], Offered(cancelled, viewer, 30));
        Assert.Empty(Offered(cancelled, viewer, 31));
        Assert.Empty(Offered(cancelled, viewer with { CanReopen = false }, 1));
        Assert.Empty(Offered(cancelled, viewer with { CanCreate = false }, 1));
        Assert.Empty(Offered(cancelled with { ReopenPending = true }, viewer, 1));
        Assert.Equal(ChangeRequestKind.Reopen, RequestDetailBuilder.Detail(cancelled with { ReopenPending = true }, viewer, Calendar, Submitted.AddDays(2)).PendingChange);
        Assert.Empty(Offered(cancelled with { ReopenedAs = new RequestLinkView(8, "MR-1", true) }, viewer, 1));
        Assert.Empty(Offered(cancelled with { Cancellation = null }, viewer, 1));
    }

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
        Assert.Equal([RequestAction.Edit, RequestAction.Cancel], detail.AllowedActions);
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
        Assert.Null(await service.GetRequestDetailsAsync(1924, CancellationToken.None));
    }

    [Fact]
    public async Task ARequestTheStoreDoesNotReturn_IsNotFound()
    {
        var service = Service(null, Requester, Permissions.MedicalRequestsCreate);

        Assert.Null(await service.GetAsync(1924, CancellationToken.None));
        Assert.Null(await service.GetOverviewAsync(1924, CancellationToken.None));
        Assert.Null(await service.GetRequestDetailsAsync(1924, CancellationToken.None));
    }

    [Fact]
    public async Task TheRequestDetailsTab_NamesTheSubmitterAndUploader_AndUsesTheStoresExtras()
    {
        var store = new FakeStore(Data())
        {
            Extras = new RequestDetailsExtras("Demo Maritime Services", "Bring the previous PEME.", "Oiler", null, []),
        };
        var service = new RequestDetailService(
            store, new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(MedicalOfficer), new FakePermissions(Permissions.MedicalRequestsApprove),
            new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), new FakeCost());

        var tab = (await service.GetRequestDetailsAsync(1924, CancellationToken.None))!;

        Assert.Equal(new SubmissionSummaryView("Ana Reyes", Submitted, 1), tab.Submission);
        Assert.Equal("Ana Reyes", tab.Documents.Single().UploadedBy);
        Assert.Equal(("Oiler", "Demo Maritime Services"), (tab.Crew.Position, tab.Crew.Company));
        Assert.Equal("Bring the previous PEME.", tab.Scheduling.Remarks);
        Assert.Equal(NextActionResolver.ApprovalRequired, tab.NextAction.Key);
        Assert.True(tab.NextAction.YourTurn);
        Assert.Equal(458, tab.CrewMemberId);
    }

    [Fact]
    public async Task TheDocumentsTab_IsBuiltFromTheTabStore_WithTheViewerForTheOwnUploadRule_AndHistoryOnRequest()
    {
        var tabStore = new FakeDocumentsTab
        {
            Documents =
            [
                new ReviewDocumentData(41, "form.pdf", 1, "Request Form (PEME)", "application/pdf", 8, DocumentStage.RequestCreation, DocumentSensitivity.Standard,
                    Requester, Submitted, DocumentVerificationStatus.Rejected, MedicalOfficer, Submitted.AddHours(1), "illegible", "Illegible", null, null, false, 5u),
                new ReviewDocumentData(42, "form-2.pdf", 1, "Request Form (PEME)", "application/pdf", 8, DocumentStage.RequestCreation, DocumentSensitivity.Standard,
                    Requester, Submitted.AddHours(2), DocumentVerificationStatus.PendingReview, null, null, null, null, null, 41, false, 6u),
            ],
            Requirements =
            [
                new RequirementData(81, 1, "Request Form (PEME)", DocumentSensitivity.Standard, RequirementLevel.Required, null, RequirementApplicability.Applies,
                    null, null, null, null, 1, 7u),
            ],
        };
        var service = new RequestDetailService(
            new FakeStore(Data()), tabStore, new FakeCalendars(), new FakeUser(Requester),
            new FakePermissions(Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsVerifyDocuments), new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), new FakeCost());

        var current = (await service.GetDocumentsAsync(1924, history: false, CancellationToken.None))!;
        var withHistory = (await service.GetDocumentsAsync(1924, history: true, CancellationToken.None))!;

        Assert.Equal(DocumentsTabSectionTypes.Default, current.Sections.Select(s => s.Type));
        Assert.All(current.Sections, s => Assert.False(s.Error));
        var uploads = (UploadedDocumentsSection)current.Sections[1].Data!;
        var row = Assert.Single(uploads.Documents);
        Assert.Equal((42, "Ana Reyes", 1), (row.Id, row.UploadedBy, uploads.SupersededCount));

        // The viewer uploaded it, so they can't verify it (D3), though they hold verify-documents.
        Assert.DoesNotContain(DocumentActions.Verify, row.AllowedActions);
        Assert.Equal([41, 42], ((UploadedDocumentsSection)withHistory.Sections[1].Data!).Documents.Select(d => d.Id));
        Assert.Equal(458, current.CrewMemberId);
        Assert.Null(await service.GetDocumentsAsync(9999, history: false, CancellationToken.None));
    }

    [Fact]
    public async Task WithoutASignedInUser_NothingIsRead()
    {
        var store = new FakeStore(Data());
        var service = new RequestDetailService(store, new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(null), new FakePermissions(), new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), new FakeCost());

        Assert.Null(await service.GetAsync(1924, CancellationToken.None));
        Assert.False(store.Searched);
    }

    [Fact]
    public async Task TheOverview_LeavesAdministratorOutOfTheApprovers_AndGivesTheApproverTheirTurn()
    {
        var service = Service(Data(), MedicalOfficer, Permissions.MedicalRequestsApprove, Permissions.AuditView);

        var overview = (await service.GetOverviewAsync(1924, CancellationToken.None))!;
        var initiation = Section<InitiationSummaryView>(overview, OverviewSectionTypes.InitiationSummary);
        var next = Section<NextActionView>(overview, OverviewSectionTypes.NextAction);
        var creation = Section<CreationDetailsView>(overview, OverviewSectionTypes.CreationDetails);

        Assert.Equal(OverviewLayouts.PendingApproval, overview.Layout);
        Assert.Equal(["Medical Officer"], initiation.Callout.Params.ApproverRoles);
        Assert.Equal(NextActionResolver.ApprovalRequired, next.Key);
        Assert.True(next.YourTurn);
        Assert.Equal("pending-approval", initiation.Callout.Key);
        Assert.Equal(new CoverageView(CoverageType.PartiallyCovered, 60), creation.Coverage);
        Assert.Equal("Crewing Department", creation.RequestedBy);
        Assert.Equal(458, overview.CrewMemberId);
        Assert.Single(Section<InitialDocumentsSection>(overview, OverviewSectionTypes.InitialDocuments).Documents);
    }

    [Fact]
    public async Task TheApprovedOverview_NamesTheApproversOwnRoles_AdministratorIncluded()
    {
        var approved = Submitted.AddHours(2);
        var store = new FakeStore(Data(MedicalRequestStage.Approved,
        [
            new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester),
            new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, approved, MedicalOfficer, "Fit to proceed."),
        ]));
        var service = new RequestDetailService(
            store, new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(Requester), new FakePermissions(Permissions.MedicalRequestsCreate), new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), new FakeCost());

        var overview = (await service.GetOverviewAsync(1924, CancellationToken.None))!;

        Assert.Equal(OverviewLayouts.Approved, overview.Layout);
        Assert.Equal(MedicalOfficer, store.RolesAskedFor);
        var details = Section<ApprovalDetailsView>(overview, OverviewSectionTypes.ApprovalDetails);
        Assert.Equal((approved, "Dr. Cruz", "Fit to proceed."), (details.ApprovedAt, details.ApprovedBy, details.Note));
        Assert.Equal(["Administrator", "Medical Officer"], details.ApproverRoles);
    }

    [Fact]
    public async Task APendingOverview_DoesNotAskForTheApproversRoles()
    {
        var store = new FakeStore(Data());
        var service = new RequestDetailService(
            store, new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(Requester), new FakePermissions(Permissions.MedicalRequestsCreate), new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), new FakeCost());

        await service.GetOverviewAsync(1924, CancellationToken.None);

        Assert.Null(store.RolesAskedFor);
    }

    [Fact]
    public async Task TheFrame_SendsTheVersion_AndOffersTheDecisionToAnApproverWhoDidntSubmit()
    {
        var service = Service(Data() with { Version = 812 }, MedicalOfficer, Permissions.MedicalRequestsApprove);

        var detail = (await service.GetAsync(1924, CancellationToken.None))!.Detail!;

        Assert.Equal(812u, detail.Version);
        Assert.Equal([RequestAction.Approve, RequestAction.Reject, RequestAction.Cancel], detail.AllowedActions);
    }

    [Fact]
    public async Task OlderDataWithoutASubmitter_TreatsTheCreatorAsTheSubmitter()
    {
        var service = Service(Data() with { SubmittedBy = null }, Requester, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsApprove);

        var detail = (await service.GetAsync(1924, CancellationToken.None))!.Detail!;

        Assert.DoesNotContain(RequestAction.Approve, detail.AllowedActions);
    }

    private static T Section<T>(RequestOverviewView overview, string type) =>
        (T)overview.Sections.Single(s => s.Type == type).Data;

    [Fact]
    public async Task TheStore_IsAskedWithTheViewersApprovePermission()
    {
        var store = new FakeStore(Data());
        var service = new RequestDetailService(
            store, new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(MedicalOfficer), new FakePermissions(Permissions.MedicalRequestsApprove), new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), new FakeCost());

        await service.GetAsync(1924, CancellationToken.None);

        Assert.Equal((MedicalOfficer, true), store.AskedAs);
    }

    [Fact]
    public async Task AnIncludedDocument_IsServed_WithTheCrewMemberForTheLog()
    {
        var service = Service(Data(), Requester, Permissions.MedicalRequestsCreate);

        var outcome = (await service.GetDocumentAsync(1924, 31, CancellationToken.None))!;
        var content = outcome.Content!;

        Assert.False(outcome.ClinicalRefused);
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

    [Fact]
    public async Task AClinicalDocument_IsRefused_WithoutViewClinicalDocuments_AndNothingIsOpened()
    {
        var outcome = (await Service(Data(), Requester, Permissions.MedicalRequestsCreate).GetDocumentAsync(1924, 33, CancellationToken.None))!;

        Assert.True(outcome.ClinicalRefused);
        Assert.Null(outcome.Content);
        Assert.Equal((1924, 33, 458), (outcome.RequestId, outcome.AttachmentId, outcome.CrewMemberId));
    }

    [Fact]
    public async Task AClinicalDocument_IsServed_WithViewClinicalDocuments()
    {
        var service = Service(Data(), Requester, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewClinicalDocuments);

        var outcome = (await service.GetDocumentAsync(1924, 33, CancellationToken.None))!;

        Assert.False(outcome.ClinicalRefused);
        Assert.Equal("lab.pdf", outcome.Content!.FileName);
    }

    [Fact]
    public async Task TheProcessTrackingTab_HasItsFourSections_WithTheSnapshotsSteps_AndTheNamesRoles()
    {
        var snapshot = StandardProcessDefinition.Steps.Select(s => s with { Name = s.Name + " (v2)" }).ToList();
        var tracking = new FakeProcessTracking
        {
            Data = new ProcessTrackingData(Submitted.AddHours(-1), ProcessSnapshotJson.Write(snapshot)),
            Roles = new Dictionary<int, IReadOnlyList<string>> { [Requester] = ["Crewing Officer"] },
        };
        var service = new RequestDetailService(
            new FakeStore(Data()), new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(Requester), new FakePermissions(Permissions.MedicalRequestsCreate),
            new FakeStorage(), new SchedulingSettings(), TimeProvider.System, tracking, new FakeSla(), new FakeCost());

        var tab = (await service.GetProcessTrackingAsync(1924, CancellationToken.None))!;

        Assert.Equal(ProcessTrackingSectionTypes.Default, tab.Sections.Select(s => s.Type));
        Assert.All(tab.Sections, s => Assert.False(s.Error));
        var rows = ((ProcessTrackingDetailsSection)tab.Sections[1].Data!).Rows;
        Assert.Equal("Request Created (v2)", rows[0].Name);
        Assert.Equal(new ProcessOwnerView(OwnerKinds.Person, "Ana Reyes", "Crewing Department"), rows[0].Owner);
        Assert.Equal(458, tab.CrewMemberId);
    }

    private static RequestDetailService SlaService(RequestDetailData? data, FakeSla sla, params string[] permissions) =>
        new(new FakeStore(data), new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(Requester), new FakePermissions(permissions),
            new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), sla, new FakeCost());

    [Fact]
    public async Task TheSlaTab_WithoutTheAnalyticsPermission_NeverReadsTheCompanyFigures()
    {
        var sla = new FakeSla();

        var tab = (await SlaService(Data(), sla, Permissions.MedicalRequestsCreate).GetSlaAsync(1924, CancellationToken.None))!;

        Assert.Equal(SlaTabSectionTypes.Request, tab.Sections.Select(s => s.Type));
        Assert.All(tab.Sections, s => Assert.False(s.Error));
        Assert.False(sla.AnalyticsRead);
        Assert.True(sla.MediansRead);
        Assert.Equal(458, tab.CrewMemberId);
    }

    [Fact]
    public async Task TheSlaTab_WithTheAnalyticsPermission_HasSectionB()
    {
        var sla = new FakeSla();

        var tab = (await SlaService(Data(), sla, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewSlaAnalytics)
            .GetSlaAsync(1924, CancellationToken.None))!;

        Assert.Equal([.. SlaTabSectionTypes.Request, .. SlaTabSectionTypes.Company], tab.Sections.Select(s => s.Type));
        Assert.All(tab.Sections, s => Assert.False(s.Error));
        Assert.True(sla.AnalyticsRead);
    }

    [Fact]
    public async Task TheSlaTab_SendsSectionBAsErrors_WhenTheCompanyFiguresFail()
    {
        var tab = (await SlaService(Data(), new FakeSla { FailAnalytics = true }, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewSlaAnalytics)
            .GetSlaAsync(1924, CancellationToken.None))!;

        Assert.All(tab.Sections.Where(s => SlaTabSectionTypes.Company.Contains(s.Type)), s => Assert.True(s.Error));
        Assert.All(tab.Sections.Where(s => SlaTabSectionTypes.Request.Contains(s.Type)), s => Assert.False(s.Error));
    }

    [Fact]
    public async Task TheSlaTab_IsNotFound_ForADraft_OrAnUnknownRequest()
    {
        Assert.Null(await SlaService(Data(MedicalRequestStage.Draft), new FakeSla(), Permissions.MedicalRequestsCreate).GetSlaAsync(1924, CancellationToken.None));
        Assert.Null(await SlaService(null, new FakeSla(), Permissions.MedicalRequestsCreate).GetSlaAsync(1924, CancellationToken.None));
    }

    [Fact]
    public async Task TheProcessTrackingTab_IsNotFound_ForADraft_AnUnknownRequest_OrNoTrackingData()
    {
        Assert.Null(await Service(Data(MedicalRequestStage.Draft), Requester, Permissions.MedicalRequestsCreate).GetProcessTrackingAsync(1924, CancellationToken.None));
        Assert.Null(await Service(null, Requester, Permissions.MedicalRequestsCreate).GetProcessTrackingAsync(1924, CancellationToken.None));
        var service = new RequestDetailService(
            new FakeStore(Data()), new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(Requester), new FakePermissions(Permissions.MedicalRequestsCreate),
            new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking { Data = null }, new FakeSla(), new FakeCost());
        Assert.Null(await service.GetProcessTrackingAsync(1924, CancellationToken.None));
    }

    // ---- Cost & Coverage (section 17.3) ----

    private static RequestDetailService CostService(RequestDetailData? data, FakeCost cost, params string[] permissions) =>
        new(new FakeStore(data), new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(Requester), new FakePermissions(permissions),
            new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), cost);

    [Fact]
    public async Task TheCostTab_WithoutViewCost_IsRefused_BeforeTheRequestOrItsCostsAreRead()
    {
        var store = new FakeStore(Data());
        var cost = new FakeCost();
        var service = new RequestDetailService(
            store, new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(Requester), new FakePermissions(Permissions.MedicalRequestsCreate),
            new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), cost);

        var outcome = await service.GetCostCoverageAsync(1924, CancellationToken.None);

        Assert.Equal(CostCoverageOutcome.Refusal, outcome);
        Assert.False(store.Searched);
        Assert.False(cost.Read);
    }

    [Fact]
    public async Task TheCostTab_IsNotFound_ForADraft_AnUnknownRequest_OrNoUser()
    {
        var cost = new FakeCost();
        Assert.Null(await CostService(Data(MedicalRequestStage.Draft), cost, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewCost).GetCostCoverageAsync(1924, CancellationToken.None));
        Assert.Null(await CostService(null, cost, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewCost).GetCostCoverageAsync(1924, CancellationToken.None));
        Assert.False(cost.Read);

        var anonymous = new RequestDetailService(
            new FakeStore(Data()), new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(null), new FakePermissions(Permissions.MedicalRequestsViewCost),
            new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), cost);
        Assert.Null(await anonymous.GetCostCoverageAsync(1924, CancellationToken.None));
    }

    [Fact]
    public async Task TheCostTab_IsBuiltFromTheStoredSnapshot_WithThePurposesBenchmark()
    {
        var cost = new FakeCost { Estimates = [Estimate()], Benchmark = new CostBenchmarkRange(7500m, 9000m) };

        var outcome = await CostService(Data(), cost, Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewCost)
            .GetCostCoverageAsync(1924, CancellationToken.None);

        var tab = outcome!.Tab!;
        Assert.False(outcome.Refused);
        Assert.Equal(CostTabSectionTypes.Default, tab.Sections.Select(s => s.Type));
        Assert.All(tab.Sections, s => Assert.False(s.Error));
        Assert.Equal(458, tab.CrewMemberId);
        Assert.Equal((1924, 1, "PHP"), (cost.EstimatesFor, cost.BenchmarkFor!.Value.PurposeId, cost.BenchmarkFor.Value.Currency));
        var overview = Assert.IsType<CostOverviewSection>(tab.Sections[0].Data);
        Assert.Equal("7800.00", overview.Estimated.Amount);
        var insights = Assert.IsType<CostInsightsSection>(tab.Sections[^1].Data);
        Assert.Contains(insights.Items, i => i.Key == "within-benchmark");
    }

    [Fact]
    public async Task TheCostTab_WithoutASnapshot_SendsEverySectionEmpty()
    {
        var outcome = await CostService(Data(), new FakeCost(), Permissions.MedicalRequestsCreate, Permissions.MedicalRequestsViewCost)
            .GetCostCoverageAsync(1924, CancellationToken.None);

        Assert.All(outcome!.Tab!.Sections, s => Assert.Null(s.Data));
    }

    private static MedicalRequestCostEstimate Estimate()
    {
        decimal[] prices = [6500m, 800m, 500m, 0m];
        return new MedicalRequestCostEstimate
        {
            ClientId = 1, MedicalRequestId = 1924, Sequence = 1, Reason = CostEstimateReason.Submitted, TakenAt = Submitted, TakenBy = Requester,
            PricedOn = new DateOnly(2026, 12, 7), ClinicId = 41, ClinicName = "HealthFirst Medical Center", PackageId = 1,
            CoverageType = CoverageType.CompanyCovered, PolicyName = "Company Medical (PEME)", PolicyVersion = 1, LimitPerRequest = 10000m,
            Total = 7800m, CompanyTotal = 7800m, CrewTotal = 0m,
            Items = [.. prices.Select((price, i) => new MedicalRequestCostEstimateItem
            {
                ClientId = 1, Position = i + 1, ItemCode = $"ITEM-{i + 1}", ItemName = $"Item {i + 1}", Price = price, CompanyAmount = price, CrewAmount = 0m,
            })],
        };
    }

    private static RequestDetailService Service(RequestDetailData? data, int userId, params string[] permissions) =>
        new(new FakeStore(data), new FakeDocumentsTab(), new FakeCalendars(), new FakeUser(userId), new FakePermissions(permissions), new FakeStorage(), new SchedulingSettings(), TimeProvider.System, new FakeProcessTracking(), new FakeSla(), new FakeCost());

    private sealed class FakeStore(RequestDetailData? data) : IRequestDetailStore
    {
        public IReadOnlyList<ScheduledProcedureView> Procedures { get; set; } = [];

        public bool Searched { get; private set; }

        public (int UserId, bool CanApprove)? AskedAs { get; private set; }

        public int? RolesAskedFor { get; private set; }

        public Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
        {
            Searched = true;
            AskedAs = (viewer.UserId, viewer.CanApprove);
            return Task.FromResult(data?.Id == requestId ? data : null);
        }

        public Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RequestDocumentData>>([new RequestDocumentData(31, "passport.pdf", "Passport", "application/pdf", 2048, Submitted.AddMinutes(-20), UploadedBy: Requester)]);

        public Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ScheduledProcedureView>>(Procedures);

        public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
            Task.FromResult(attachmentId switch
            {
                31 => new IncludedDocumentFile(31, "passport.pdf", "application/pdf", 4, "key-31"),
                33 => new IncludedDocumentFile(33, "lab.pdf", "application/pdf", 4, "key-33", DocumentSensitivity.Clinical),
                _ => null,
            });

        public Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyDictionary<int, string>>(new Dictionary<int, string> { [Requester] = "Ana Reyes", [MedicalOfficer] = "Dr. Cruz" });

        public Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ApproverRole>>(
                [new ApproverRole(SystemRoles.Administrator, "Administrator"), new ApproverRole(SystemRoles.MedicalOfficer, "Medical Officer")]);

        public Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken)
        {
            RolesAskedFor = userId;
            return Task.FromResult<IReadOnlyList<string>>(["Administrator", "Medical Officer"]);
        }

        public RequestDetailsExtras Extras { get; set; } = new("Demo Maritime Services", null, null, null, []);

        public Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult(Extras);
    }

    private sealed class FakeProcessTracking : IProcessTrackingStore
    {
        public ProcessTrackingData? Data { get; init; } = new(Submitted.AddHours(-1), null);

        public IReadOnlyDictionary<int, IReadOnlyList<string>> Roles { get; init; } = new Dictionary<int, IReadOnlyList<string>>();

        public Task<ProcessTrackingData?> ReadAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult(Data);

        public Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRoleNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
            Task.FromResult(Roles);
    }

    private sealed class FakeSla : ISlaPerformanceStore
    {
        public bool FailAnalytics { get; init; }

        public bool MediansRead { get; private set; }

        public bool AnalyticsRead { get; private set; }

        public Task<SlaPerformanceSettings> SettingsAsync(CancellationToken cancellationToken) => Task.FromResult(SlaPerformanceSettings.Default);

        public Task<IReadOnlyList<StepMedian>> StepMediansAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
        {
            MediansRead = true;
            return Task.FromResult<IReadOnlyList<StepMedian>>([]);
        }

        public Task<IReadOnlyList<MonthCompliance>> MonthlyComplianceAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken)
        {
            AnalyticsRead = true;
            return FailAnalytics
                ? throw new InvalidOperationException("The figures couldn't be read.")
                : Task.FromResult<IReadOnlyList<MonthCompliance>>([]);
        }

        public Task<PeriodTotals> TotalsAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(new PeriodTotals(0, 0, 0, null));

        public Task<AverageFigure> ClinicAverageAsync(int clinicId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(new AverageFigure(null, 0));

        public Task<AverageFigure> ApprovalAverageAsync(DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(new AverageFigure(null, 0));

        public Task<AverageFigure> OverallCycleAverageAsync(int purposeId, DateOnly fromMonth, DateOnly toMonth, CancellationToken cancellationToken) =>
            Task.FromResult(new AverageFigure(null, 0));
    }

    private sealed class FakeCost : ICostCoverageStore
    {
        public IReadOnlyList<MedicalRequestCostEstimate> Estimates { get; init; } = [];

        public CostBenchmarkRange? Benchmark { get; init; }

        public bool Read => EstimatesFor is not null || BenchmarkFor is not null;

        public int? EstimatesFor { get; private set; }

        public (int PurposeId, string Currency)? BenchmarkFor { get; private set; }

        public Task<IReadOnlyList<MedicalRequestCostEstimate>> EstimatesAsync(int requestId, CancellationToken cancellationToken)
        {
            EstimatesFor = requestId;
            return Task.FromResult(Estimates);
        }

        public Task<CostBenchmarkRange?> BenchmarkAsync(int purposeId, string currency, CancellationToken cancellationToken)
        {
            BenchmarkFor = (purposeId, currency);
            return Task.FromResult(Benchmark);
        }
    }

    private sealed class FakeDocumentsTab : IDocumentsTabStore
    {
        public IReadOnlyList<ReviewDocumentData> Documents { get; init; } = [];

        public IReadOnlyList<RequirementData> Requirements { get; init; } = [];

        public Task<IReadOnlyList<RequirementData>> RequirementsAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult(Requirements);

        public Task<IReadOnlyList<ReviewDocumentData>> DocumentsAsync(int requestId, CancellationToken cancellationToken) => Task.FromResult(Documents);

        public Task<IReadOnlyList<string>> VerifierRolesAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<string>>(["Medical Officer"]);
    }

    private sealed class FakeStorage : IFileStorage
    {
        public Task SaveAsync(string key, Stream content, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<Stream?> OpenReadAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult<Stream?>(key is "key-31" or "key-33" ? new MemoryStream("%PDF"u8.ToArray()) : null);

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
