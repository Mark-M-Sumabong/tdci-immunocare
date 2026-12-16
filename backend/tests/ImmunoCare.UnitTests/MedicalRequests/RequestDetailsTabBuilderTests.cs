using System.Text.Json;
using System.Text.Json.Nodes;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.OverviewBaseline;

namespace ImmunoCare.UnitTests.MedicalRequests;

/// <summary>The Request Details tab (medical-request-details-tab.md): its builder.</summary>
public sealed class RequestDetailsTabBuilderTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static readonly RequestDocumentData Passport =
        new(31, "passport.pdf", "Passport", "application/pdf", 2048, Submitted.AddMinutes(-20), UploadedBy: Requester);

    private static readonly RequestDocumentData LabReport =
        new(33, "lab.pdf", "Laboratory Report", "application/pdf", 4096, Submitted.AddMinutes(-10), DocumentStage.RequestCreation, DocumentSensitivity.Clinical, Requester);

    private static readonly RequestDocumentData ClinicUpload =
        new(40, "schedule.pdf", "Schedule Confirmation", "application/pdf", 1024, Submitted.AddDays(1), DocumentStage.ClinicScheduling, UploadedBy: MedicalOfficer);

    private static readonly RequestDetailsExtras Extras = new(
        "Demo Maritime Services", "Bring the previous PEME.", "Oiler", DeploymentStatus.Planned,
        [new RequestComponentView("Physical Examination", false), new RequestComponentView("Drug Test", true)]);

    private static RequestDetailsTabView Build(
        RequestDetailData data,
        RequestViewerContext? viewer = null,
        RequestDetailsExtras? extras = null,
        IReadOnlyList<RequestDocumentData>? documents = null,
        IReadOnlyList<ScheduledProcedureView>? procedures = null) =>
        RequestDetailsTabBuilder.Build(
            new OverviewFacts(data, viewer ?? AsRequester, Calendar, Now, documents ?? [Passport], Names, ApproverRoles, [], procedures ?? []),
            extras ?? Extras);

    private static RequestDetailData Pending() => Data(MedicalRequestStage.PendingApproval) with
    {
        Schedule = new RequestedScheduleData("2206 Taft Ave.", "Pasay City", new TimeOnly(10, 15), "Asia/Manila", "PEME Standard"),
    };

    private static RequestDetailData Scheduled() =>
        Data(MedicalRequestStage.Scheduled,
            new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, OverviewBaseline.Approved, MedicalOfficer),
            new StatusChangeView(MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, OverviewBaseline.Approved.AddHours(3), MedicalOfficer))
        with
        {
            Schedule = Pending().Schedule,
            Confirmation = new ScheduleConfirmationData("SCH-0042", OverviewBaseline.Approved.AddHours(3), MedicalOfficer, 0),
        };

    // ---- 1. Request Profile ----

    [Fact]
    public void TheProfile_IsTheRequestAsSubmitted()
    {
        var profile = Build(Pending()).Profile;

        Assert.Equal("IMC-REQ-2026-000001", profile.RequestNumber);
        Assert.Equal(new RequestTypeView(MedicalRequestKind.MedicalService, null), profile.RequestType);
        Assert.Equal(["PEME"], profile.Services);
        Assert.Equal("PEME (Pre-Employment Medical Examination)", profile.Purpose);
        Assert.Equal(MedicalRequestStage.PendingApproval, profile.Status);
        Assert.Equal((Submitted, "Crewing Department", MedicalRequestPriority.Urgent), (profile.RequestedAt!.Value, profile.RequestedBy, profile.Priority));
        Assert.Equal(new DateOnly(2026, 12, 18), profile.TargetCompletion.Date);
        Assert.Equal(SlaStatus.NotStarted, profile.SlaStatus);
    }

    // ---- 2. Crew & Employment ----

    [Fact]
    public void TheCrew_TakesTheRankOnTheVessel_TheCompany_AndTheDeploymentStatus()
    {
        var crew = Build(Pending()).Crew;

        Assert.Equal(("Santos, Jhiron", "CR-10456", "Oiler", "Demo Maritime Services", "Active"),
            (crew.DisplayName, crew.EmployeeNumber, crew.Position, crew.Company, crew.Employment));
        Assert.Equal(new CrewDeploymentView("MV Pacific Star", new DateOnly(2027, 3, 1), DeploymentStatus.Planned), crew.Deployment);
    }

    [Fact]
    public void WithoutADeployment_TheCrewMembersOwnPositionIsShown_AndNoDeployment()
    {
        var crew = Build(Pending() with { Deployment = null }, extras: Extras with { DeploymentPosition = null, DeploymentStatus = null }).Crew;

        Assert.Equal("Able Seaman", crew.Position);
        Assert.Null(crew.Deployment);
    }

    // ---- 3. Medical Requirement ----

    [Fact]
    public void BeforeScheduling_TheComponentsComeFromThePackage()
    {
        var requirement = Build(Pending()).Requirement;

        Assert.Equal("PEME Standard", requirement.ExaminationType);
        Assert.Equal(RequestComponentSources.Package, requirement.ComponentsSource);
        Assert.Equal([new RequestComponentView("Physical Examination", false), new RequestComponentView("Drug Test", true)], requirement.Components);
    }

    [Fact]
    public void OnceTheClinicConfirmed_TheComponentsAreTheRequestsProcedures_WithoutTheirStatus()
    {
        var procedures = new List<ScheduledProcedureView>
        {
            new(1, "Chest X-ray", ProcedureKind.Examination, false, ProcedureStatus.Completed, Submitted.AddDays(2)),
            new(2, "Audiometry", ProcedureKind.Examination, true, ProcedureStatus.Pending),
        };

        var tab = Build(Scheduled(), procedures: procedures);

        Assert.Equal(RequestComponentSources.Procedures, tab.Requirement.ComponentsSource);
        Assert.Equal([new RequestComponentView("Chest X-ray", false), new RequestComponentView("Audiometry", true)], tab.Requirement.Components);
        var json = JsonSerializer.SerializeToNode(tab.Requirement, Web)!.ToJsonString();
        Assert.DoesNotContain("status", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Completed", json, StringComparison.Ordinal);
    }

    [Fact]
    public void WithoutAPackage_ThereAreNoComponents_AndThePurposeIsTheExaminationType()
    {
        var requirement = Build(Pending() with { Schedule = null }, extras: Extras with { PackageComponents = [] }).Requirement;

        Assert.Equal("PEME (Pre-Employment Medical Examination)", requirement.ExaminationType);
        Assert.Equal(RequestComponentSources.None, requirement.ComponentsSource);
        Assert.Empty(requirement.Components);
    }

    // ---- 4. Scheduling ----

    [Fact]
    public void BeforeConfirmation_TheSchedulingPanelShowsThePreference_AndAwaitsTheClinic()
    {
        var scheduling = Build(Pending()).Scheduling;

        Assert.Equal(new ClinicSummaryView("HealthFirst Medical Center", "2206 Taft Ave.", "Pasay City"), scheduling.Clinic);
        Assert.Equal((new DateOnly(2026, 12, 15), "10:15", "Asia/Manila"), (scheduling.Date!.Value, scheduling.StartTime, scheduling.TimeZoneId));
        Assert.Equal("Bring the previous PEME.", scheduling.Remarks);
        Assert.Equal(new SchedulingCalloutView(SchedulingCalloutKeys.AwaitingConfirmation), scheduling.Callout);
    }

    [Fact]
    public void OnceConfirmed_TheCalloutGivesTheReferenceAndWhen()
    {
        var callout = Build(Scheduled()).Scheduling.Callout;

        Assert.Equal(new SchedulingCalloutView(SchedulingCalloutKeys.Confirmed, "SCH-0042", OverviewBaseline.Approved.AddHours(3)), callout);
    }

    [Theory]
    [InlineData(MedicalRequestStage.Cancelled)]
    [InlineData(MedicalRequestStage.Rejected)]
    public void AClosedRequest_HasTheClosedCallout(MedicalRequestStage stage)
    {
        var data = Scheduled() with
        {
            Stage = stage,
            History = [.. Scheduled().History, new StatusChangeView(MedicalRequestStage.Scheduled, stage, Now, MedicalOfficer)],
        };

        Assert.Equal(SchedulingCalloutKeys.Closed, Build(data).Scheduling.Callout.Key);
    }

    [Fact]
    public void BlankRemarks_AreNone()
    {
        Assert.Null(Build(Pending(), extras: Extras with { Remarks = "   " }).Scheduling.Remarks);
    }

    // ---- 5. Documents & Submission ----

    [Fact]
    public void TheDocuments_AreThoseAttachedAtSubmission_WithWhoUploadedThem()
    {
        var tab = Build(Pending(), documents: [Passport, ClinicUpload]);

        var document = Assert.Single(tab.Documents);
        Assert.Equal(new SubmittedDocumentView(31, "passport.pdf", "Passport", "application/pdf", "Ana Reyes", Submitted.AddMinutes(-20)), document);
        Assert.Equal(new SubmissionSummaryView("Ana Reyes", Submitted, 1), tab.Submission);
    }

    [Fact]
    public void AClinicalDocument_IsRestricted_ForAViewerWhoCantReadIt()
    {
        var documents = Build(Pending(), AsApprover, documents: [Passport, LabReport]).Documents;

        Assert.Equal(new SubmittedDocumentView(null, null, "Laboratory Report", null, null, Submitted.AddMinutes(-10), Restricted: true), documents[1]);
        var json = JsonSerializer.SerializeToNode(documents[1], Web)!.ToJsonString();
        Assert.DoesNotContain("lab.pdf", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"id\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public void AClinicalDocument_IsListedInFull_WithClinicalAccess()
    {
        var viewer = AsApprover with { CanViewClinicalDocuments = true };

        var document = Build(Pending(), viewer, documents: [LabReport]).Documents.Single();

        Assert.False(document.Restricted);
        Assert.Equal((33, "lab.pdf"), (document.Id!.Value, document.FileName));
    }

    [Fact]
    public void AnUploaderOrSubmitterWhoNoLongerExists_IsNamedAsNobody()
    {
        var tab = Build(Pending() with { SubmittedBy = 404 }, documents: [Passport with { UploadedBy = 404 }]);

        Assert.Null(tab.Documents.Single().UploadedBy);
        Assert.Null(tab.Submission.SubmittedBy);
    }

    [Fact]
    public void NamedUsers_AreTheSubmitterAndTheSubmissionUploaders()
    {
        var users = RequestDetailsTabBuilder.NamedUsers(Pending(), [Passport, ClinicUpload]).Distinct().Order();

        Assert.Equal([Requester], users);
    }

    // ---- 6 and 7: the Overview's own timeline and next action (Q9) ----

    [Fact]
    public void TheTimelineAndNextAction_AreTheOverviews()
    {
        var shared = new OverviewFacts(Pending(), AsApprover, Calendar, Now, [Passport], Names, ApproverRoles, []);

        var tab = RequestDetailsTabBuilder.Build(shared, Extras);

        Assert.Equal(RequestDetailBuilder.Timeline(shared.Data, Names), tab.Timeline);
        Assert.Equal(OverviewBuilder.NextAction(shared), tab.NextAction);
        Assert.Equal(NextActionResolver.ApprovalRequired, tab.NextAction.Key);
        Assert.True(tab.NextAction.YourTurn);
    }

    // ---- The response ----

    [Fact]
    public void TheResponse_DoesNotSendTheCrewMemberId_OrAnyResult()
    {
        var json = JsonSerializer.SerializeToNode(Build(Scheduled()), Web)!;

        Assert.Null(json["crewMemberId"]);
        Assert.Equal("Scheduled", json["profile"]!["status"]!.GetValue<string>());
        Assert.Equal("Planned", json["crew"]!["deployment"]!["status"]!.GetValue<string>());
        var names = PropertyNames(json).ToList();
        Assert.DoesNotContain(names, n => n.Contains("result", StringComparison.OrdinalIgnoreCase)
            || n.Contains("clearance", StringComparison.OrdinalIgnoreCase)
            || n.Contains("restriction", StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<string> PropertyNames(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => PropertyNames(p.Value).Prepend(p.Key)),
        JsonArray a => a.SelectMany(PropertyNames),
        _ => [],
    };
}
