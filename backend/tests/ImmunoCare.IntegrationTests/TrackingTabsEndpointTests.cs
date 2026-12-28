using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using Microsoft.AspNetCore.Mvc.Testing;
using static ImmunoCare.IntegrationTests.TrackingWorld;

namespace ImmunoCare.IntegrationTests;

/// <summary>
/// Steps 3 and 4 of the tracking flow, Module D1 (medical-request-tracking.md, decisions 6 and 7):
/// <c>GET {id}/tabs/{tab}?context=tracking</c> and <c>GET {id}/tracking/actions</c>, with the real services and permission
/// claims. Every tab in every status and for each level of access, what may not be shown, and the access log.
/// </summary>
public sealed class TrackingTabsEndpointTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly World world = new() { FullPage = true };

    private static readonly string[] TrackingPermissions =
    [
        Permissions.MedicalRequestsAssign, Permissions.MedicalRequestsSendCrewReminder, Permissions.MedicalRequestsLink,
        Permissions.MedicalRequestsViewCommunication, Permissions.MedicalRequestsManageNoteItems,
    ];

    /// <summary>Everything but reading through a team.</summary>
    private static readonly string[] Everything = [.. Permissions.All.Select(p => p.Code).Where(p => p != Permissions.MedicalRequestsViewTeam)];

    private WebApplicationFactory<Program> Host(MedicalRequestStage stage) => TrackingWorld.Host(factory, world, stage);

    private static Task<HttpResponseMessage> Get(HttpClient client, string tab) => client.GetAsync($"{Base}/{RequestId}/tabs/{tab}?context=tracking");

    private static async Task<JsonElement> Tab(HttpClient client, string tab)
    {
        var response = await Get(client, tab);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static async Task<JsonElement> Actions(HttpClient client)
    {
        var response = await client.GetAsync($"{Base}/{RequestId}/tracking/actions");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static string[] Of(JsonElement array, string property) => [.. array.EnumerateArray().Select(e => e.GetProperty(property).GetString()!)];

    private static string Types(JsonElement tab) => string.Join(",", Of(tab.GetProperty("sections"), "type"));

    private static JsonElement Data(JsonElement tab, string type) =>
        tab.GetProperty("sections").EnumerateArray().Single(s => s.GetProperty("type").GetString() == type).GetProperty("data");

    // ---- The layouts ----

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, "requestedSchedule", null, false)]
    [InlineData(MedicalRequestStage.Approved, "requestedSchedule", null, false)]
    [InlineData(MedicalRequestStage.Rejected, "requestedSchedule", null, false)]
    [InlineData(MedicalRequestStage.Cancelled, "requestedSchedule", null, false)]
    [InlineData(MedicalRequestStage.Scheduled, "clinicScheduleDetails", "scheduledProcedures", false)]
    [InlineData(MedicalRequestStage.InProgress, "clinicScheduleDetails", "examinationProgress", false)]
    [InlineData(MedicalRequestStage.ForReview, "clinicScheduleDetails", "examinationResults", true)]
    [InlineData(MedicalRequestStage.Completed, "clinicScheduleDetails", "examinationSummary", true)]
    public async Task EveryTab_InEveryStatus_HasItsSections(MedicalRequestStage stage, string clinic, string? procedures, bool results)
    {
        await using var host = Host(stage);
        var client = AsRequester(host);
        var card = procedures is null ? "" : $",{procedures}";
        var outcome = results ? ",resultsClearanceDetails" : "";

        async Task Has(string tab, string expected)
        {
            var answer = await Tab(client, tab);
            Assert.Equal(expected, Types(answer));
            Assert.Equal(("tracking", tab), (answer.GetProperty("context").GetString(), answer.GetProperty("tab").GetString()));
            Assert.All(answer.GetProperty("sections").EnumerateArray(), s => Assert.False(s.TryGetProperty("error", out _), $"{tab}: {s.GetRawText()}"));
        }

        await Has("request-details", $"requestInformation,requestTimeline,documentStatusList,{clinic}{card},trackingInsight");
        await Has("medical-procedures", $"{card}{outcome}".TrimStart(','));
        await Has("documents-results", $"requiredDocumentsChecklist,uploadedDocuments,missingPendingDocuments{outcome}");
        await Has("sla-performance", "slaSummary,slaProgress,stepPerformance,slaInsights,slaCountdown,slaRequestPerformance");
        await Has("activity-history", "processTrackingDetails,linkedRequests,assignmentHistory,requestTimeline");
    }

    [Theory]
    [InlineData(MedicalRequestStage.Scheduled)]
    [InlineData(MedicalRequestStage.InProgress)]
    [InlineData(MedicalRequestStage.ForReview)]
    public async Task AnOlderRequest_WithoutItsRecords_ShowsTheRequestedSchedule(MedicalRequestStage stage)
    {
        await using var host = Host(stage);
        world.Data = world.Data with { Confirmation = null, Examination = null, Results = null };
        var client = AsRequester(host);

        Assert.Equal("requestInformation,requestTimeline,documentStatusList,requestedSchedule,trackingInsight", Types(await Tab(client, "request-details")));
        Assert.Equal("", Types(await Tab(client, "medical-procedures")));
    }

    [Fact]
    public async Task TheSections_AreTheDetailPagesOwn()
    {
        await using var host = Host(MedicalRequestStage.ForReview);
        var client = As(host, MedicalOfficer, Everything);

        async Task Same(string tab, string page, params string[] types)
        {
            var tracking = await Tab(client, tab);
            var detail = await client.GetFromJsonAsync<JsonElement>($"{Base}/{RequestId}/{page}");
            Assert.All(types, type => Assert.Equal(Data(detail, type).GetRawText(), Data(tracking, type).GetRawText()));
        }

        await Same("medical-procedures", "overview", "examinationResults", "resultsClearanceDetails");
        await Same("documents-results", "documents", "requiredDocumentsChecklist", "uploadedDocuments", "missingPendingDocuments");
        await Same("sla-performance", "sla", "slaSummary", "slaProgress", "stepPerformance", "slaInsights", "slaCountdown", "slaRequestPerformance");
        await Same("activity-history", "process-tracking", "processTrackingDetails");
    }

    [Fact]
    public void TheDetailContext_PassesOnWhatThePageAlreadyShows()
    {
        var viewer = new RequestViewerContext(true, true, true, false, false);
        foreach (var stage in Enum.GetValues<MedicalRequestStage>())
        {
            var data = Request(stage);
            Assert.Equal(OverviewLayouts.Sections[OverviewLayouts.For(data)], RequestTabLayouts.For(RequestLayoutContext.Detail, RequestDetailTabs.Overview, data, viewer));
            Assert.Equal(SlaTabBuilder.Types(viewer), RequestTabLayouts.For(RequestLayoutContext.Detail, RequestDetailTabs.Sla, data, viewer));
            Assert.Equal(DocumentsTabSectionTypes.Default, RequestTabLayouts.For(RequestLayoutContext.Detail, RequestDetailTabs.Documents, data, viewer));
        }
    }

    // ---- Who sees what ----

    [Theory]
    [InlineData(MedicalRequestStage.ForReview)]
    [InlineData(MedicalRequestStage.Completed)]
    public async Task WithoutClinicalOrClearanceAccess_NoTabRevealsAnOutcomeAResultOrAClinicalDocument(MedicalRequestStage stage)
    {
        await using var host = Host(stage);
        HttpClient[] clients = [AsRequester(host, TrackingPermissions), As(host, TeamReader, Permissions.MedicalRequestsViewTeam)];

        foreach (var client in clients)
        {
            foreach (var tab in TrackingTabNames.All)
            {
                var text = (await Tab(client, tab)).GetRawText();
                foreach (var hidden in new[] { "NotCleared", "not-cleared", "Unfit", "Radiology", "cxr-santos", Secret, ResultName })
                {
                    Assert.False(text.Contains(hidden, StringComparison.Ordinal), $"{tab} shows {hidden}: {text}");
                }
            }

            Assert.Equal("outcome", (await Tab(client, "medical-procedures")).GetProperty("restricted").GetString());
            Assert.Equal("outcome", (await Tab(client, "documents-results")).GetProperty("restricted").GetString());
            var actions = (await Actions(client)).GetRawText();
            Assert.DoesNotContain("NotCleared", actions);
            Assert.DoesNotContain(Secret, actions);
        }

        Assert.DoesNotContain(Log(host).Entries, e => e.Event is AccessEvents.ClinicalResultsRead or AccessEvents.ClinicalDocumentsListed);
    }

    [Fact]
    public async Task WithClearanceOnly_TheOutcomeIsShown_ButNoTestResult()
    {
        await using var host = Host(MedicalRequestStage.ForReview);

        var tab = await Tab(AsRequester(host, Permissions.MedicalRequestsViewClearance), "medical-procedures");

        Assert.Equal("NotCleared", Data(tab, "resultsClearanceDetails").GetProperty("clearance").GetString());
        Assert.True(Data(tab, "examinationResults").GetProperty("restricted").GetBoolean());
        Assert.DoesNotContain(ResultName, tab.GetRawText());
        Assert.Equal(JsonValueKind.Null, tab.GetProperty("restricted").ValueKind);
    }

    [Fact]
    public async Task WithClinicalAccess_ResultsAndDocumentsAreShown_AndLoggedEveryTime_TheViewOnce()
    {
        await using var host = Host(MedicalRequestStage.ForReview);
        var client = As(host, MedicalOfficer, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsViewClinicalDocuments);

        var procedures = await Tab(client, "medical-procedures");
        await Tab(client, "medical-procedures");
        var documents = await Tab(client, "documents-results");

        Assert.Contains(ResultName, procedures.GetRawText());
        Assert.Contains("Radiology Report", documents.GetRawText());
        var log = Log(host).Entries;
        Assert.Equal(
            [
                (AccessEvents.MedicalRequestViewed, $"request {RequestId}: tracking, medical-procedures"),
                (AccessEvents.ClinicalResultsRead, $"request {RequestId}: results"),
                (AccessEvents.ClinicalResultsRead, $"request {RequestId}: results"),
                (AccessEvents.ClinicalDocumentsListed, $"request {RequestId}: attachments {RadiologyId}"),
            ],
            log.Select(e => (e.Event, e.Detail ?? "")).Take(4));
        Assert.All(log, e => Assert.Equal([CrewMemberId], e.SubjectIds!));
    }

    [Fact]
    public async Task TheActivityLog_NeedsTheAuditTrail_AndIsLogged()
    {
        await using var host = Host(MedicalRequestStage.ForReview);

        var tab = await Tab(AsRequester(host, Permissions.MedicalRequestsViewAuditTrail, Permissions.MedicalRequestsViewAccessLog), "activity-history");

        Assert.Equal("processTrackingDetails,linkedRequests,assignmentHistory,activityLog", Types(tab));
        Assert.Equal(JsonValueKind.Null, tab.GetProperty("restricted").ValueKind);
        // All but the views and the cost row, which this viewer may not read; the outcome is not in the results row.
        Assert.Equal(6, Data(tab, "activityLog").GetProperty("items").GetArrayLength());
        Assert.False(Data(tab, "activityLog").GetProperty("hasMore").GetBoolean());
        Assert.DoesNotContain("NotCleared", tab.GetRawText());
        Assert.DoesNotContain("7800", tab.GetRawText());
        Assert.Equal([AccessEvents.MedicalRequestViewed, AccessEvents.AuditViewed], Log(host).Entries.Select(e => e.Event));

        Assert.Equal("audit-trail", (await Tab(AsRequester(host), "activity-history")).GetProperty("restricted").GetString());
    }

    [Fact]
    public async Task TheAssignments_ComeWithTheirNote_OnlyForSomeoneWhoReadsTheCommunication()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        world.Assignments = [new AssignmentHistoryRowView("Ben Cruz", Submitted, "Ana Reyes", null, null, "PRIVATE-NOTE")];
        world.Links = [new TrackingLinkView(3, RequestLinkRelations.FollowUpOf, 2990, "IMC-REQ-2026-002990", MedicalRequestStage.Completed, "PEME")];

        var without = await Tab(AsRequester(host), "activity-history");
        var with = await Tab(AsRequester(host, Permissions.MedicalRequestsViewCommunication), "activity-history");

        Assert.Equal("Ben Cruz", Data(without, "assignmentHistory").GetProperty("rows")[0].GetProperty("assignee").GetString());
        Assert.DoesNotContain("PRIVATE-NOTE", without.GetRawText());
        Assert.Equal("PRIVATE-NOTE", Data(with, "assignmentHistory").GetProperty("rows")[0].GetProperty("note").GetString());
        Assert.Equal(2990, Data(without, "linkedRequests").GetProperty("links")[0].GetProperty("requestId").GetInt32());
    }

    [Fact]
    public async Task TheSlaTab_HasNoCompanyFigures_EvenWithThePermission()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        var tab = await Tab(AsRequester(host, Permissions.MedicalRequestsViewSlaAnalytics), "sla-performance");
        Assert.Equal(string.Join(",", SlaTabSectionTypes.Request), Types(tab));
    }

    [Fact]
    public async Task ATeamReader_GetsNoDocumentAction_AndTheRequesterDoes()
    {
        await using var host = Host(MedicalRequestStage.Approved);

        var mine = await Tab(AsRequester(host, Permissions.MedicalRequestsUploadDocuments), "documents-results");
        var theirs = await Tab(As(host, TeamReader, Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsUploadDocuments), "documents-results");

        Assert.Equal(["upload"], mine.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()));
        Assert.Empty(theirs.GetProperty("allowedActions").EnumerateArray());

        // The request itself says so too, for the tabs that decide what to offer in the browser.
        var frame = await As(host, TeamReader, Permissions.MedicalRequestsViewTeam).GetFromJsonAsync<JsonElement>($"{Base}/{RequestId}");
        Assert.True(frame.GetProperty("readOnly").GetBoolean());
        Assert.False((await AsRequester(host).GetFromJsonAsync<JsonElement>($"{Base}/{RequestId}")).TryGetProperty("readOnly", out _));
        Assert.False((await Tab(AsRequester(host), "sla-performance")).TryGetProperty("allowedActions", out _));
    }

    // ---- Insight ----

    [Fact]
    public async Task TheInsight_SaysWhatIsWrongFirst_AndNamesNoDocument()
    {
        await using var host = Host(MedicalRequestStage.PendingApproval);
        world.Requirements = [new RequirementData(81, 99, "Seaman's Book", DocumentSensitivity.Standard, RequirementLevel.Required, null, RequirementApplicability.Applies, null, null, null, null, 1, 7u)];

        var items = Data(await Tab(AsRequester(host), "request-details"), "trackingInsight").GetProperty("items");

        var keys = Of(items, "key");
        Assert.Contains(RequestIssueCodes.DocumentMissing, keys);
        Assert.Contains(RequestIssueCodes.ApprovalOverdue, keys);
        Assert.Contains(RequestAnalysisKeys.Progress, keys);
        Assert.DoesNotContain(RequestAnalysisKeys.NoIssues, keys);
        Assert.Equal("warning", items[0].GetProperty("tone").GetString());
        Assert.True(keys.Length <= RequestAnalysisRules.MaxItems);
        Assert.DoesNotContain("Seaman", items.GetRawText());
    }

    [Theory]
    [InlineData(MedicalRequestStage.Completed, RequestAnalysisKeys.AllStepsDone)]
    [InlineData(MedicalRequestStage.Rejected, RequestAnalysisKeys.Ended)]
    [InlineData(MedicalRequestStage.Cancelled, RequestAnalysisKeys.Ended)]
    [InlineData(MedicalRequestStage.Scheduled, RequestAnalysisKeys.NoIssues)]
    public async Task TheInsight_FollowsTheStatus(MedicalRequestStage stage, string key)
    {
        await using var host = Host(stage);
        Assert.Contains(key, Of(Data(await Tab(AsRequester(host), "request-details"), "trackingInsight").GetProperty("items"), "key"));
    }

    // ---- Related actions ----

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, RecommendationKeys.Decide)]
    [InlineData(MedicalRequestStage.Approved, RecommendationKeys.ConfirmSchedule)]
    [InlineData(MedicalRequestStage.Scheduled, RecommendationKeys.InformCrew)]
    [InlineData(MedicalRequestStage.InProgress, RecommendationKeys.UpdateProgress)]
    [InlineData(MedicalRequestStage.ForReview, RecommendationKeys.Finalize)]
    [InlineData(MedicalRequestStage.Completed, null)]
    [InlineData(MedicalRequestStage.Rejected, null)]
    [InlineData(MedicalRequestStage.Cancelled, null)]
    public async Task TheActions_AreExactlyTheAllowedOnes_InEveryStatus(MedicalRequestStage stage, string? recommended)
    {
        await using var host = Host(stage);
        HttpClient[] clients =
        [
            As(host, MedicalOfficer, Everything),
            AsRequester(host),
            AsRequester(host, TrackingPermissions),
            As(host, TeamReader, [Permissions.MedicalRequestsViewTeam, Permissions.MedicalRequestsApprove, Permissions.MedicalRequestsEdit, .. TrackingPermissions]),
        ];

        foreach (var client in clients)
        {
            var frame = await client.GetFromJsonAsync<JsonElement>($"{Base}/{RequestId}");
            var allowed = frame.GetProperty("allowedActions").EnumerateArray().Select(a => a.GetString()!).ToList();
            var view = await client.GetFromJsonAsync<JsonElement>($"{Base}/{RequestId}/tracking");
            var shortcuts = view.GetProperty("shortcuts").EnumerateArray().Select(a => a.GetString()!).ToList();

            var answer = await Actions(client);
            var codes = Of(answer.GetProperty("actions"), "code");

            Assert.Equal(shortcuts.Order(), codes.Order());
            string[] own = [RelatedActions.Assign, RelatedActions.RemindCrew, RelatedActions.Link, RelatedActions.AddNote];
            Assert.Equal(allowed.Order(), codes.Except(own).Order());
            // A recommendation never offers what the viewer can't do.
            Assert.All(
                answer.GetProperty("recommendations").EnumerateArray().Select(r => r.GetProperty("action").GetString()).OfType<string>(),
                action => Assert.Contains(action, codes));
        }

        var first = Of((await Actions(clients[0])).GetProperty("recommendations"), "key");
        if (recommended is null)
        {
            Assert.DoesNotContain(RecommendationKeys.Decide, first);
        }
        else
        {
            Assert.Contains(recommended, first);
        }
    }

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, RecommendationKeys.Decide)]
    [InlineData(MedicalRequestStage.Approved, RecommendationKeys.ConfirmSchedule)]
    [InlineData(MedicalRequestStage.Scheduled, RecommendationKeys.InformCrew)]
    public async Task WhileACancellationWaits_NobodyIsToldToMoveTheRequestOn(MedicalRequestStage stage, string next)
    {
        await using var host = Host(stage);
        var client = As(host, MedicalOfficer, Everything);
        string[] steps = [next, RecommendationKeys.VerifyDocuments, RecommendationKeys.UploadDocuments, RecommendationKeys.ReplaceDocuments];
        Assert.Contains(next, Of((await Actions(client)).GetProperty("recommendations"), "key"));

        world.Data = world.Data with { PendingChange = ChangeRequestKind.Cancellation };
        var waiting = Of((await Actions(client)).GetProperty("recommendations"), "key");

        Assert.Equal(RecommendationKeys.AwaitChange, waiting[0]);
        Assert.Empty(waiting.Intersect(steps));
    }

    [Fact]
    public async Task EveryAction_HasAGroupAndAWayToOpen()
    {
        await using var host = Host(MedicalRequestStage.PendingApproval);

        var actions = (await Actions(As(host, MedicalOfficer, Everything))).GetProperty("actions").EnumerateArray()
            .ToDictionary(a => a.GetProperty("code").GetString()!, a => (a.GetProperty("group").GetString(), a.GetProperty("opens").GetString()));

        Assert.Equal(("status", "panel"), actions["approve"]);
        Assert.Equal(("status", "panel"), actions["reject"]);
        Assert.Equal(("request", "panel"), actions["assign"]);
        Assert.Equal(("request", "page"), actions["escalate"]);

        // Every action there is has its place; one without would be a mistake to notice here.
        var all = Enum.GetValues<RequestAction>().Select(a => JsonSerializer.SerializeToElement(a).GetString()!).ToList();
        var catalog = RelatedActionCatalog.Of(all, reminderWaits: false);
        Assert.Equal(all.Count, catalog.Count);
        Assert.Equal(["record-results", "correct-results"], catalog.Where(a => a.Opens == RelatedActionOpens.Dialog).Select(a => a.Code));
        Assert.Equal(["edit", "escalate", "reopen"], catalog.Where(a => a.Opens == RelatedActionOpens.Page).Select(a => a.Code));
        Assert.Throws<InvalidOperationException>(() => RelatedActionCatalog.Of(["unheard-of"], false));
    }

    [Fact]
    public async Task AReminder_WaitsADay_AndOffersTheOnesThatFit()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        var client = AsRequester(host, TrackingPermissions);

        static bool Available(JsonElement answer) =>
            answer.GetProperty("actions").EnumerateArray().Single(a => a.GetProperty("code").GetString() == "remind-crew").GetProperty("available").GetBoolean();

        var never = await Actions(client);
        Assert.True(Available(never));
        Assert.Equal(["appointment", "contact-us"], never.GetProperty("reminder").GetProperty("templates").EnumerateArray().Select(t => t.GetString()));
        Assert.Equal(JsonValueKind.Null, never.GetProperty("reminder").GetProperty("nextAt").ValueKind);

        world.LastReminderAt = Now.AddHours(-1);
        var waiting = await Actions(client);
        Assert.False(Available(waiting));
        Assert.Equal(Now.AddHours(23), waiting.GetProperty("reminder").GetProperty("nextAt").GetDateTimeOffset());
        Assert.DoesNotContain(RecommendationKeys.InformCrew, Of(waiting.GetProperty("recommendations"), "key"));

        world.LastReminderAt = Now.AddHours(-24);
        Assert.True(Available(await Actions(client)));

        Assert.Equal(JsonValueKind.Null, (await Actions(AsRequester(host))).GetProperty("reminder").ValueKind);
    }

    [Fact]
    public async Task TheHistory_IsStepTwos_AndTheVisitIsLoggedAsAView()
    {
        await using var host = Host(MedicalRequestStage.ForReview);
        var client = AsRequester(host, Permissions.MedicalRequestsViewAuditTrail);

        var answer = await Actions(client);

        Assert.Equal([$"request {RequestId}: tracking, related-actions", $"request {RequestId}: audit trail"], Log(host).Entries.Select(e => e.Detail));
        var view = await client.GetFromJsonAsync<JsonElement>($"{Base}/{RequestId}/tracking");
        Assert.Equal(view.GetProperty("activity").GetRawText(), answer.GetProperty("history").GetRawText());
    }

    // ---- Not answered, and the log ----

    [Fact]
    public async Task OnlyTheTrackingContext_AndItsTabs_AreAnswered()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        var client = AsRequester(host, TrackingPermissions);

        foreach (var query in new[] { "", "?context=detail", "?context=Tracking" })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync($"{Base}/{RequestId}/tabs/request-details{query}")).StatusCode);
        }

        foreach (var tab in new[] { "notes-communication", "overview", "cost", "nothing" })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await Get(client, tab)).StatusCode);
        }

        Assert.Empty(Log(host).Entries);
        Assert.False(world.ReadMore);
    }

    [Fact]
    public async Task OutOfScope_AnotherCompany_ADraft_AndMissing_AreNotFound_AndNotLogged()
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        async Task NotFound(int user, int client, int id)
        {
            var session = host.CreateClient().SignedInAs(user, client, [Permissions.MedicalRequestsView, Permissions.MedicalRequestsViewClinicalDocuments]);
            foreach (var path in TrackingTabNames.All.Select(t => $"tabs/{t}?context=tracking").Append("tracking/actions"))
            {
                Assert.Equal(HttpStatusCode.NotFound, (await session.GetAsync($"{Base}/{id}/{path}")).StatusCode);
            }
        }

        await NotFound(Stranger, Client, RequestId);
        await NotFound(Requester, 2, RequestId);
        await NotFound(Requester, Client, 999999);
        world.Data = Request(MedicalRequestStage.Draft);
        await NotFound(Requester, Client, RequestId);

        Assert.Empty(Log(host).Entries);
        Assert.False(world.ReadMore);
    }

    [Theory]
    [InlineData("tabs/request-details?context=tracking")]
    [InlineData("tracking/actions")]
    public async Task IfTheLogCantBeWritten_NothingIsServed(string path)
    {
        await using var host = Host(MedicalRequestStage.Scheduled);
        Log(host).FailWith = new InvalidOperationException("The database is unreachable.");

        var response = await AsRequester(host).GetAsync($"{Base}/{RequestId}/{path}");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain("Santos", await response.Content.ReadAsStringAsync());
    }
}
