using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The status-driven Overview (medical-request-detail.md, section 9): layouts, sections and the regression.</summary>
public sealed class OverviewBuilderTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly IReadOnlyList<RequestDocumentData> StoredDocuments =
        [new RequestDocumentData(31, "passport.pdf", "Passport", "application/pdf", 2048, Submitted.AddMinutes(-20))];

    private static RequestOverviewView Build(RequestDetailData data, RequestViewerContext viewer, IReadOnlyList<string>? deciderRoles = null) =>
        OverviewBuilder.Build(new OverviewFacts(data, viewer, Calendar, Now, StoredDocuments, Names, ApproverRoles, deciderRoles ?? []));

    private static T Section<T>(RequestOverviewView overview, string type) =>
        (T)overview.Sections.Single(s => s.Type == type).Data;

    // ---- The regression (A2): today's cards are unchanged ----

    public static TheoryData<string> BaselineCases() => [.. Cases().Select(c => c.Name)];

    [Theory]
    [MemberData(nameof(BaselineCases))]
    public void TodaysCards_AreUnchanged(string name)
    {
        var (_, data, viewer) = Cases().Single(c => c.Name == name);
        var expected = Baseline()[name]!.AsObject();

        var overview = Build(data, viewer);
        var actual = new JsonObject
        {
            ["creation"] = SectionJson(overview, OverviewSectionTypes.CreationDetails),
            ["initiation"] = SectionJson(overview, OverviewSectionTypes.InitiationSummary),
            ["timeline"] = SectionJson(overview, OverviewSectionTypes.RequestTimeline)!["items"]!.DeepClone(),
            ["informationAtCreation"] = SectionJson(overview, OverviewSectionTypes.InformationAtCreation),
            ["initialDocuments"] = SectionJson(overview, OverviewSectionTypes.InitialDocuments)!["documents"]!.DeepClone(),
        };
        if (data.Stage != MedicalRequestStage.Rejected)
        {
            actual["nextAction"] = SectionJson(overview, OverviewSectionTypes.NextAction);
        }
        else
        {
            // The Rejected layout puts rejectionDetails in the Next Action card's place.
            expected = expected.DeepClone().AsObject();
            expected.Remove("nextAction");
        }

        Assert.True(JsonNode.DeepEquals(expected, actual), $"{name}:\nexpected {expected.ToJsonString()}\nactual   {actual.ToJsonString()}");
    }

    private static JsonNode? SectionJson(RequestOverviewView overview, string type) =>
        JsonSerializer.SerializeToNode(overview.Sections.Single(s => s.Type == type).Data, Web);

    private static JsonObject Baseline()
    {
        using var stream = typeof(OverviewBuilderTests).Assembly.GetManifestResourceStream("OverviewBaseline.json")!;
        return JsonNode.Parse(stream)!.AsObject();
    }

    // ---- Layouts ----

    [Fact]
    public void EveryLayout_UsesOnlyKnownSectionTypes_SixEach()
    {
        foreach (var (layout, sections) in OverviewLayouts.Sections)
        {
            Assert.Equal(6, sections.Count);
            Assert.All(sections, type => Assert.Contains(type, OverviewSectionTypes.All));
            Assert.Equal(sections.Count, sections.Distinct().Count());
            Assert.NotEmpty(layout);
        }
    }

    [Fact]
    public void EverySectionType_IsInALayout() =>
        Assert.All(OverviewSectionTypes.All, type => Assert.Contains(OverviewLayouts.Sections.Values, s => s.Contains(type)));

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, OverviewLayouts.PendingApproval)]
    [InlineData(MedicalRequestStage.Approved, OverviewLayouts.Approved)]
    [InlineData(MedicalRequestStage.Rejected, OverviewLayouts.Rejected)]
    [InlineData(MedicalRequestStage.Scheduled, OverviewLayouts.PendingApproval)]
    [InlineData(MedicalRequestStage.InProgress, OverviewLayouts.PendingApproval)]
    [InlineData(MedicalRequestStage.ForReview, OverviewLayouts.PendingApproval)]
    [InlineData(MedicalRequestStage.Completed, OverviewLayouts.PendingApproval)]
    [InlineData(MedicalRequestStage.Cancelled, OverviewLayouts.PendingApproval)]
    public void EachStatus_HasItsLayout(MedicalRequestStage stage, string layout)
    {
        Assert.Equal(layout, OverviewLayouts.For(stage));
        var overview = Build(Data(stage), AsRequester);
        Assert.Equal(layout, overview.Layout);
        Assert.Equal(OverviewLayouts.Sections[layout], overview.Sections.Select(s => s.Type).ToList());
    }

    [Fact]
    public void ASection_IsSentAsItsTypeAndItsOwnData()
    {
        var json = JsonSerializer.SerializeToNode(Build(Approved(), AsRequester, ["Medical Officer"]), Web)!;

        Assert.Equal(OverviewLayouts.Approved, json["layout"]!.GetValue<string>());
        var first = json["sections"]![0]!;
        Assert.Equal(OverviewSectionTypes.ApprovalDetails, first["type"]!.GetValue<string>());
        Assert.Equal("Dr. Cruz", first["data"]!["approvedBy"]!.GetValue<string>());
        Assert.Null(json["crewMemberId"]);
    }

    // ---- The Approved layout ----

    private static RequestDetailData Approved(string? note = null) =>
        Data(MedicalRequestStage.Approved,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer, note))
        with
        {
            Schedule = new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard"),
        };

    [Fact]
    public void ApprovalDetails_NameWhoApproved_WhenWithWhichRoles_AndTheNote()
    {
        var details = Section<ApprovalDetailsView>(Build(Approved("Fit to proceed."), AsRequester, ["Medical Officer"]), OverviewSectionTypes.ApprovalDetails);

        Assert.Equal((OverviewBaseline.Approved, "Dr. Cruz", "Fit to proceed."), (details.ApprovedAt, details.ApprovedBy, details.Note));
        Assert.Equal(["Medical Officer"], details.ApproverRoles);
    }

    [Fact]
    public void AnApproverWhoNoLongerExists_IsNamedAsNobody()
    {
        var data = Approved() with
        {
            History =
            [
                new(MedicalRequestStage.Draft, MedicalRequestStage.PendingApproval, Submitted, Requester),
                new(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, 404),
            ],
        };

        Assert.Null(Section<ApprovalDetailsView>(Build(data, AsRequester), OverviewSectionTypes.ApprovalDetails).ApprovedBy);
    }

    [Fact]
    public void TheRequestedSchedule_IsTheClinicSlotAndPackage_AsRequested()
    {
        var schedule = Section<RequestedScheduleView>(Build(Approved(), AsRequester), OverviewSectionTypes.RequestedSchedule);

        Assert.Equal(new ClinicSummaryView("HealthFirst Medical Center", "2206 Taft Ave.", "Pasay City"), schedule.Clinic);
        Assert.Equal((new DateOnly(2026, 12, 15), "10:15", "Asia/Manila", "PEME Standard", "requested"),
            (schedule.Date, schedule.StartTime, schedule.TimeZoneId, schedule.PackageName, schedule.Status));
    }

    [Fact]
    public void TheSlaTurnaround_CountsElapsedAndRemaining_FromApproval()
    {
        // Approved Mon 7 Dec 11:30; the window starts Tue 8 Dec; due end of Mon 14 Dec. Now: Wed 9 Dec 12:00.
        var sla = Section<SlaTurnaroundView>(Build(Approved(), AsRequester), OverviewSectionTypes.SlaTurnaround);

        Assert.Equal(SlaStatus.OnTrack, sla.Status);
        Assert.Equal(new DateOnly(2026, 12, 14), sla.DueDate);
        Assert.Equal(new SlaRemaining(3.5m, false), sla.Remaining);
        Assert.Equal(1.5m, sla.ElapsedDays);
        Assert.Equal(OverviewBaseline.Approved, sla.StartedAt);
    }

    [Fact]
    public void StageDocuments_CarryTheirStageAndUploadTime()
    {
        var document = Assert.Single(Section<StageDocumentsSection>(Build(Approved(), AsRequester), OverviewSectionTypes.StageDocuments).Documents);

        Assert.Equal(new StageDocumentView(31, "passport.pdf", "Passport", "application/pdf", 2048, "request-creation", Submitted.AddMinutes(-20)), document);
    }

    [Fact]
    public void TheApprovedNextAction_WaitsForTheClinic_AtTheRequestedClinicAndDate()
    {
        var next = Section<NextActionView>(Build(Approved(), AsApprover), OverviewSectionTypes.NextAction);

        Assert.Equal(NextActionResolver.AwaitingClinicScheduling, next.Key);
        Assert.Equal(("HealthFirst Medical Center", new DateOnly(2026, 12, 15)), (next.Params.ClinicName, next.Params.AppointmentDate));
        Assert.False(next.YourTurn);
    }

    // ---- The Rejected layout ----

    [Fact]
    public void RejectionDetails_NameWhoRejected_WhenAndWhy()
    {
        var data = Data(MedicalRequestStage.Rejected,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Rejected, OverviewBaseline.Approved, MedicalOfficer, "Wrong purpose."));

        var overview = Build(data, AsRequester);

        Assert.Equal(
            new RejectionDetailsView(OverviewBaseline.Approved, "Dr. Cruz", "Wrong purpose."),
            Section<RejectionDetailsView>(overview, OverviewSectionTypes.RejectionDetails));
        Assert.Equal("rejected", Section<InitiationSummaryView>(overview, OverviewSectionTypes.InitiationSummary).Callout.Key);
    }

    // ---- The Cancelled layout (medical-request-actions.md, C6) ----

    [Fact]
    public void ACancelledRequest_WithItsRecord_ShowsWhoCancelledItWhenFromWhereAndWhy()
    {
        var at = OverviewBaseline.Approved.AddHours(2);
        var data = Data(MedicalRequestStage.Cancelled,
                new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer),
                new StatusChangeView(MedicalRequestStage.Approved, MedicalRequestStage.Cancelled, at, MedicalOfficer, "Crew member resigned."))
            with { Cancellation = new CancellationData(at, MedicalOfficer, "other", "Other") };

        var overview = Build(data, AsRequester);

        Assert.Equal(OverviewLayouts.Cancelled, overview.Layout);
        Assert.Equal(OverviewLayouts.Sections[OverviewLayouts.Cancelled], overview.Sections.Select(s => s.Type).ToList());
        Assert.Equal(
            new CancellationDetailsView(at, "Dr. Cruz", MedicalRequestStage.Approved, "other", "Other", "Crew member resigned."),
            Section<CancellationDetailsView>(overview, OverviewSectionTypes.CancellationDetails));
        Assert.Equal("cancelled", Section<InitiationSummaryView>(overview, OverviewSectionTypes.InitiationSummary).Callout.Key);
        Assert.Equal("Approved", SectionJson(overview, OverviewSectionTypes.CancellationDetails)!["fromStatus"]!.GetValue<string>());
    }

    [Fact]
    public void ACancelledRequest_WithoutARecord_KeepsTodaysCards() =>
        Assert.Equal(OverviewLayouts.PendingApproval, Build(Data(MedicalRequestStage.Cancelled), AsRequester).Layout);
}
