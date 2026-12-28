using ImmunoCare.Application.Auditing;
using ImmunoCare.Domain.Auditing;

namespace ImmunoCare.UnitTests.Auditing;

/// <summary>The request journal's rendering, versions, access grouping and queries (medical-request-audit-communication.md, Part A).</summary>
public sealed class RequestJournalTests
{
    private static readonly AuditViewer Clinical = new(CanSeeOutcome: true, CanViewClinical: true, CanViewCost: true, CanViewAccessLog: true);
    private static readonly AuditViewer OutcomeOnly = new(CanSeeOutcome: true, CanViewClinical: false, CanViewCost: false, CanViewAccessLog: false);
    private static readonly AuditViewer Plain = new(CanSeeOutcome: false, CanViewClinical: false, CanViewCost: false, CanViewAccessLog: false);

    private static readonly EventLookups Lookups = new(
        new Dictionary<int, string> { [1] = "HealthFirst Medical Center", [2] = "MetroHealth Diagnostic Center" },
        new Dictionary<int, string> { [7] = "Laboratory Results", [8] = "Passport" },
        new Dictionary<(ReasonList, string), string>
        {
            [(ReasonList.Reschedule, "crew-unavailable")] = "Crew unavailable",
            [(ReasonList.Waive, "not-applicable")] = "Not applicable",
            [(ReasonList.ResultCorrection, "typo")] = "Data entry error",
        });

    // One sample row per code, with the parameters its writer will store.
    public static TheoryData<string, EventSensitivity, string> Samples => new()
    {
        { RequestEventCodes.RequestSubmitted, EventSensitivity.Standard, """{"number":"MR-2026-0042"}""" },
        { RequestEventCodes.RequestEdited, EventSensitivity.Standard, """{"fields":["priority","remarks"]}""" },
        { RequestEventCodes.RequestCancelled, EventSensitivity.Standard, """{"reasonCode":"duplicate"}""" },
        { RequestEventCodes.RequestFinalized, EventSensitivity.Clinical, """{"clearance":"Fit","disposition":"ready-for-deployment"}""" },
        { RequestEventCodes.ApprovalApproved, EventSensitivity.Standard, "{}" },
        { RequestEventCodes.ApprovalRejected, EventSensitivity.Standard, """{"hasReason":true}""" },
        { RequestEventCodes.ScheduleConfirmed, EventSensitivity.Standard, """{"clinicId":1,"date":"2026-12-09","time":"08:00"}""" },
        { RequestEventCodes.ScheduleRescheduled, EventSensitivity.Standard, """{"fromClinicId":1,"toClinicId":2,"fromDate":"2026-12-09","toDate":"2026-12-11","toTime":"09:00","reasonCode":"crew-unavailable"}""" },
        { RequestEventCodes.ExaminationCheckedIn, EventSensitivity.Standard, """{"clinicId":1}""" },
        { RequestEventCodes.ExaminationProgress, EventSensitivity.Standard, """{"done":5,"total":7,"waived":1,"waiveReasonCodes":["not-applicable"]}""" },
        { RequestEventCodes.ResultsRecorded, EventSensitivity.Clinical, """{"clearance":"FitWithRestrictions"}""" },
        { RequestEventCodes.ResultsCorrected, EventSensitivity.Clinical, """{"reasonCode":"typo"}""" },
        { RequestEventCodes.DocumentUploaded, EventSensitivity.Clinical, """{"documentTypeId":7,"stage":"results-clearance","attachmentId":52}""" },
        { RequestEventCodes.DocumentVerified, EventSensitivity.Standard, """{"documentTypeId":8,"attachmentId":31}""" },
        { RequestEventCodes.DocumentRejected, EventSensitivity.Standard, """{"documentTypeId":8,"attachmentId":31,"reasonCode":"illegible"}""" },
        { RequestEventCodes.DocumentReplaced, EventSensitivity.Standard, """{"documentTypeId":8,"attachmentId":31,"newAttachmentId":53}""" },
        { RequestEventCodes.DocumentApplicabilitySet, EventSensitivity.Standard, """{"documentTypeId":8,"requirementId":84,"applies":false}""" },
        { RequestEventCodes.CostEstimated, EventSensitivity.Financial, """{"reason":"Approved","amount":"8200.00","currency":"PHP"}""" },
        { RequestEventCodes.AccessRequestViewed, EventSensitivity.Standard, """{"part":"overview"}""" },
        { RequestEventCodes.AccessDocumentViewed, EventSensitivity.Clinical, """{"documentTypeId":7,"attachmentId":52}""" },
        { RequestEventCodes.AccessDocumentDownloaded, EventSensitivity.Standard, """{"documentTypeId":8,"attachmentId":31}""" },
        { RequestEventCodes.AccessClinicalDocumentsListed, EventSensitivity.Clinical, """{"count":2}""" },
        { RequestEventCodes.AccessResultsRead, EventSensitivity.Clinical, "{}" },
        { RequestEventCodes.AccessCostViewed, EventSensitivity.Financial, "{}" },
        { RequestEventCodes.AccessAuditViewed, EventSensitivity.Standard, "{}" },
        { RequestEventCodes.AccessAccessLogViewed, EventSensitivity.Standard, "{}" },
        { RequestEventCodes.AccessRefused, EventSensitivity.Standard, """{"command":"reschedule","code":"reschedule-limit"}""" },
        { RequestEventCodes.ThreadCreated, EventSensitivity.Clinical, """{"threadId":4,"audience":"InternalTeam","sensitivity":"Clinical"}""" },
        { RequestEventCodes.ThreadUpdated, EventSensitivity.Standard, """{"threadId":4,"change":"closed"}""" },
        { RequestEventCodes.ThreadRead, EventSensitivity.Standard, """{"threadId":4}""" },
        { RequestEventCodes.MessagePosted, EventSensitivity.Standard, """{"threadId":4,"audience":"Crew","attachments":1,"mentions":2}""" },
        { RequestEventCodes.MessageRecorded, EventSensitivity.Standard, """{"threadId":4,"audience":"Clinic","source":"Phone"}""" },
        { RequestEventCodes.MessageEdited, EventSensitivity.Clinical, """{"threadId":4}""" },
        { RequestEventCodes.MessageRetracted, EventSensitivity.Standard, """{"threadId":4}""" },
        { RequestEventCodes.NoteItemCreated, EventSensitivity.Standard, """{"kind":"Action"}""" },
        { RequestEventCodes.NoteItemUpdated, EventSensitivity.Clinical, """{"kind":"Decision","change":"text"}""" },
        { RequestEventCodes.CrewUpdateSent, EventSensitivity.Standard, """{"threadId":4,"recipients":1}""" },
        { RequestEventCodes.ApproverNotified, EventSensitivity.Standard, """{"threadId":4,"recipients":2}""" },
        { RequestEventCodes.TeamBroadcast, EventSensitivity.Standard, """{"threadId":4,"recipients":3}""" },
        { RequestEventCodes.ChangeRequestSubmitted, EventSensitivity.Standard, """{"changeRequestId":9,"kind":"Reschedule","reasonCode":"crew-unavailable"}""" },
        { RequestEventCodes.ChangeRequestWithdrawn, EventSensitivity.Standard, """{"changeRequestId":9,"kind":"Reschedule"}""" },
        { RequestEventCodes.ChangeRequestStepApproved, EventSensitivity.Standard, """{"changeRequestId":9,"kind":"Cancellation","level":1}""" },
        { RequestEventCodes.ChangeRequestStepRejected, EventSensitivity.Standard, """{"changeRequestId":9,"kind":"Cancellation","level":2,"reasonCode":"insufficient-justification"}""" },
        { RequestEventCodes.ChangeRequestStepAcknowledged, EventSensitivity.Standard, """{"changeRequestId":9,"kind":"Cancellation","level":3}""" },
        { RequestEventCodes.ChangeRequestApplied, EventSensitivity.Standard, """{"changeRequestId":9,"kind":"Edit"}""" },
        { RequestEventCodes.EscalationOpened, EventSensitivity.Standard, """{"changeRequestId":9,"level":1,"reasonCode":"clinic-unresponsive"}""" },
        { RequestEventCodes.EscalationAcknowledged, EventSensitivity.Standard, """{"changeRequestId":9,"level":1}""" },
        { RequestEventCodes.EscalationNoteAdded, EventSensitivity.Standard, """{"changeRequestId":9,"level":1}""" },
        { RequestEventCodes.EscalationEscalatedFurther, EventSensitivity.Standard, """{"changeRequestId":9,"level":1}""" },
        { RequestEventCodes.EscalationResolved, EventSensitivity.Standard, """{"changeRequestId":9,"level":1}""" },
        { RequestEventCodes.EscalationWithdrawn, EventSensitivity.Standard, """{"changeRequestId":9,"level":1}""" },
        { RequestEventCodes.EscalationClosed, EventSensitivity.Standard, """{"changeRequestId":9,"level":1}""" },
        { RequestEventCodes.RequestReopened, EventSensitivity.Standard, """{"changeRequestId":9,"number":"MR-2026-000300"}""" },
        { RequestEventCodes.AssignmentChanged, EventSensitivity.Standard, """{"change":"reassigned"}""" },
        { RequestEventCodes.CrewReminderSent, EventSensitivity.Standard, """{"kind":"contact-us"}""" },
        { RequestEventCodes.LinkCreated, EventSensitivity.Standard, """{"kind":"follow-up-of"}""" },
        { RequestEventCodes.LinkRemoved, EventSensitivity.Standard, """{"kind":"followed-by"}""" },
        { RequestEventCodes.ClarificationRequested, EventSensitivity.Standard, """{"threadId":4,"round":1,"reasonCode":"coverage-unclear","recipients":2}""" },
        { RequestEventCodes.ClarificationAnswered, EventSensitivity.Standard, """{"threadId":4,"round":1,"change":"replied"}""" },
        { RequestEventCodes.ClarificationWithdrawn, EventSensitivity.Standard, """{"threadId":4,"round":1}""" },
        { RequestEventCodes.ClarificationClosed, EventSensitivity.Standard, """{"threadId":4,"round":1,"change":"decided"}""" },
    };

    [Fact]
    public void EveryCode_HasASample()
    {
        var sampled = Samples.Select(row => (string)row[0]).ToHashSet();
        Assert.All(RequestEventCatalog.All, definition => Assert.Contains(definition.Code, sampled));
        Assert.Equal(RequestEventCatalog.All.Count, RequestEventCatalog.All.Select(d => d.Code).Distinct().Count());
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void ClinicalRows_AreGeneric_WithoutAnyParameters_ForViewersWithoutClinicalAccess(string code, EventSensitivity sensitivity, string parameters)
    {
        var plain = RequestEventRenderer.Render(code, sensitivity, parameters, Plain, Lookups);
        if (sensitivity == EventSensitivity.Clinical)
        {
            Assert.Equal(code + RequestEventRenderer.GenericSuffix, plain.DetailKey);
            Assert.Empty(plain.Params);
        }
        else
        {
            Assert.Equal(code, plain.DetailKey);
        }

        // Full clinical access always reads the details.
        Assert.Equal(code, RequestEventRenderer.Render(code, sensitivity, parameters, Clinical, Lookups).DetailKey);
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void FinancialRows_AreAbsentWithoutViewCost_AndAccessRowsWithoutViewAccessLog(string code, EventSensitivity sensitivity, string parameters)
    {
        _ = parameters;
        var category = RequestEventCatalog.Get(code).Category;
        Assert.Equal(sensitivity != EventSensitivity.Financial && category != RequestEventCategory.Access, RequestEventRenderer.IsVisible(category, sensitivity, Plain));
        Assert.True(RequestEventRenderer.IsVisible(category, sensitivity, Clinical));
        Assert.Equal(sensitivity != EventSensitivity.Financial, RequestEventRenderer.IsVisible(category, sensitivity, Clinical with { CanViewCost = false }));
    }

    [Theory]
    [MemberData(nameof(Samples))]
    public void InternalIds_AreNeverSent(string code, EventSensitivity sensitivity, string parameters)
    {
        var rendered = RequestEventRenderer.Render(code, sensitivity, parameters, Clinical, Lookups);
        Assert.DoesNotContain(EventParams.AttachmentId, rendered.Params.Keys);
        Assert.DoesNotContain(EventParams.NewAttachmentId, rendered.Params.Keys);
        Assert.DoesNotContain(EventParams.RequirementId, rendered.Params.Keys);
        Assert.DoesNotContain(EventParams.Restricted, rendered.Params.Keys);
        Assert.DoesNotContain(EventParams.ThreadId, rendered.Params.Keys);
    }

    [Fact]
    public void TheOutcome_IsReadableWithViewClearance_ButClinicalDocumentsAreNot()
    {
        var results = RequestEventRenderer.Render(RequestEventCodes.ResultsRecorded, EventSensitivity.Clinical, """{"clearance":"Fit"}""", OutcomeOnly, Lookups);
        Assert.Equal(RequestEventCodes.ResultsRecorded, results.DetailKey);
        Assert.Equal("Fit", results.Params[EventParams.Clearance]);

        var labReport = RequestEventRenderer.Render(RequestEventCodes.DocumentUploaded, EventSensitivity.Clinical, """{"documentTypeId":7}""", OutcomeOnly, Lookups);
        Assert.EndsWith(RequestEventRenderer.GenericSuffix, labReport.DetailKey);

        var certificate = RequestEventRenderer.Render(RequestEventCodes.DocumentUploaded, EventSensitivity.Clinical, """{"documentTypeId":7,"restricted":"clearance"}""", OutcomeOnly, Lookups);
        Assert.Equal(RequestEventCodes.DocumentUploaded, certificate.DetailKey);
        Assert.Equal("Laboratory Results", certificate.Params["documentType"]);
    }

    [Fact]
    public void Names_AreLookedUp_AndUnknownReasonsFallBackToTheirCode()
    {
        var rendered = RequestEventRenderer.Render(
            RequestEventCodes.ScheduleRescheduled, EventSensitivity.Standard,
            """{"fromClinicId":1,"toClinicId":2,"toDate":"2026-12-11","reasonCode":"crew-unavailable"}""", Plain, Lookups);
        Assert.Equal("HealthFirst Medical Center", rendered.Params["fromClinic"]);
        Assert.Equal("MetroHealth Diagnostic Center", rendered.Params["toClinic"]);
        Assert.Equal("Crew unavailable", rendered.Params[EventParams.Reason]);
        Assert.Equal("2026-12-11", rendered.Params[EventParams.ToDate]);

        var unknown = RequestEventRenderer.Render(RequestEventCodes.ResultsCorrected, EventSensitivity.Clinical, """{"reasonCode":"other"}""", Clinical, Lookups);
        Assert.Equal("other", unknown.Params[EventParams.Reason]);
    }

    [Fact]
    public void WaiveReasons_NeedFullClinicalAccess_TheCountsDoNot()
    {
        const string progress = """{"done":5,"total":7,"waived":1,"waiveReasonCodes":["not-applicable"]}""";
        var plain = RequestEventRenderer.Render(RequestEventCodes.ExaminationProgress, EventSensitivity.Standard, progress, Plain, Lookups);
        Assert.Equal("1", plain.Params[EventParams.Waived]);
        Assert.DoesNotContain("waiveReasons", plain.Params.Keys);

        var clinical = RequestEventRenderer.Render(RequestEventCodes.ExaminationProgress, EventSensitivity.Standard, progress, Clinical, Lookups);
        Assert.Equal("Not applicable", clinical.Params["waiveReasons"]);
    }

    [Fact]
    public void AnUnknownCode_IsShownGenerically()
    {
        var rendered = RequestEventRenderer.Render("future.thing", EventSensitivity.Standard, """{"secret":"x"}""", Clinical, Lookups);
        Assert.Equal("future.thing.generic", rendered.DetailKey);
        Assert.Empty(rendered.Params);
    }

    [Fact]
    public void SearchText_HoldsStandardValuesOnly()
    {
        var standard = RequestEventRenderer.SearchText(RequestEventCodes.ScheduleConfirmed, EventSensitivity.Standard, """{"clinicId":1,"date":"2026-12-09"}""", Lookups);
        Assert.Contains("schedule confirmed", standard);
        Assert.Contains("healthfirst medical center", standard);

        var clinical = RequestEventRenderer.SearchText(RequestEventCodes.ResultsRecorded, EventSensitivity.Clinical, """{"clearance":"Unfit"}""", Lookups);
        Assert.Equal("results recorded", clinical);

        var waived = RequestEventRenderer.SearchText(RequestEventCodes.ExaminationProgress, EventSensitivity.Standard, """{"waiveReasonCodes":["not-applicable"]}""", Lookups);
        Assert.DoesNotContain("not applicable", waived);
    }

    // ---- Writing ----

    [Fact]
    public void ADraft_TakesSafeValues_AndWritesThemSorted()
    {
        var draft = RequestEventDraft.Of(1949, RequestEventCodes.ScheduleConfirmed,
            ("time", new TimeOnly(8, 0)), ("date", new DateOnly(2026, 12, 9)), ("clinicId", 1), ("fields", new[] { "clinic", "appointment" }), ("note", null));
        Assert.Equal("""{"clinicId":1,"date":"2026-12-09","fields":["clinic","appointment"],"time":"08:00"}""", draft.ParametersJson());
    }

    [Fact]
    public void ADraft_RefusesAnythingRicher()
    {
        var draft = RequestEventDraft.Of(1949, RequestEventCodes.RequestEdited, ("value", 12.5m));
        Assert.Throws<ArgumentException>(() => draft.ParametersJson());
    }

    [Fact]
    public void TheChannel_ComesFromTheClient()
    {
        Assert.Equal(EventChannel.System, EventChannels.Resolve(null, null, "immunocare-spa"));
        Assert.Equal(EventChannel.WebPortal, EventChannels.Resolve(5, "immunocare-spa", "immunocare-spa"));
        Assert.Equal(EventChannel.Api, EventChannels.Resolve(5, "someone-else", "immunocare-spa"));
        Assert.Equal(EventChannel.Api, EventChannels.Resolve(5, null, "immunocare-spa"));
    }

    // ---- Versions ----

    [Fact]
    public void Versions_StartAt1Point0_AndCountMinorChanges()
    {
        Assert.Equal((1, 0), RequestVersions.Next(null));
        Assert.Equal((1, 1), RequestVersions.Next((1, 0)));
        Assert.Equal((1, 10), RequestVersions.Next((1, 9)));
        Assert.Equal("1.10", RequestVersions.Format(1, 10));
        Assert.Equal(["clinic", "appointment"], RequestVersions.ScheduleFields(clinicChanged: true, appointmentChanged: true));
        Assert.Equal(["appointment"], RequestVersions.ScheduleFields(clinicChanged: false, appointmentChanged: true));
    }

    // ---- Access log ----

    [Fact]
    public void TheAccessLog_GroupsPerUserDayAndAction_OnTheClientsCalendar()
    {
        var manila = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        var day1 = new DateTimeOffset(2026, 12, 22, 23, 0, 0, TimeSpan.Zero); // 23 Dec in Manila
        AccessLogRow[] rows =
        [
            new(5, day1, RequestEventCodes.AccessRequestViewed, RequestEventCategory.Access, EventSensitivity.Standard, "Viewer"),
            new(5, day1.AddHours(1), RequestEventCodes.AccessResultsRead, RequestEventCategory.Access, EventSensitivity.Clinical, "Medical Officer"),
            new(5, day1.AddHours(2), RequestEventCodes.AccessDocumentDownloaded, RequestEventCategory.Access, EventSensitivity.Standard),
            new(6, day1, RequestEventCodes.ApprovalApproved, RequestEventCategory.Approval, EventSensitivity.Standard),
            new(5, day1.AddDays(-1), RequestEventCodes.AccessRequestViewed, RequestEventCategory.Access, EventSensitivity.Standard),
            new(5, day1.AddHours(3), RequestEventCodes.AccessCostViewed, RequestEventCategory.Access, EventSensitivity.Financial),
        ];

        var groups = AccessLogGrouping.Group(rows, Clinical with { CanViewCost = false }, manila);

        Assert.Equal(
            [
                (new DateOnly(2026, 12, 23), 5, AccessAction.Download, 1),
                (new DateOnly(2026, 12, 23), 5, AccessAction.View, 2),
                (new DateOnly(2026, 12, 23), 6, AccessAction.Approve, 1),
                (new DateOnly(2026, 12, 22), 5, AccessAction.View, 1),
            ],
            groups.Select(g => (g.Date, g.UserId, g.Action, g.Count)));
        Assert.Equal("Medical Officer", groups[1].Roles); // as of the last of them
    }

    // ---- Queries ----

    [Fact]
    public void TheQuery_TakesCalendarDays_AndClampsPaging()
    {
        var manila = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");
        var query = AuditListQuery.From(new AuditListFilter("results", new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 9), "  Lab ", 0, 500), Plain, manila)!;

        Assert.Equal(RequestEventCategory.Results, query.Category);
        Assert.Equal(new DateTimeOffset(2026, 12, 8, 16, 0, 0, TimeSpan.Zero), query.FromUtc);
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 16, 0, 0, TimeSpan.Zero), query.ToUtc);
        Assert.Equal("lab", query.Search);
        Assert.Equal(1, query.Page);
        Assert.Equal(AuditListQuery.MaxPageSize, query.PageSize);
        Assert.False(query.IncludeFinancial);
        Assert.False(query.IncludeAccess);

        Assert.Null(AuditListQuery.From(new AuditListFilter("nonsense", null, null, null), Plain, manila));
        Assert.Null(AuditListQuery.From(new AuditListFilter("3", null, null, null), Plain, manila));
    }

    [Fact]
    public void TheQuery_RefusesACategoryTheViewerCantFilterBy_AndReversedDates()
    {
        var manila = TimeZoneInfo.CreateCustomTimeZone("UTC+8", TimeSpan.FromHours(8), "UTC+8", "UTC+8");

        Assert.Null(AuditListQuery.From(new AuditListFilter("Cost", null, null, null), Plain, manila));
        Assert.Null(AuditListQuery.From(new AuditListFilter("Access", null, null, null), Plain, manila));
        Assert.Equal(RequestEventCategory.Communication, AuditListQuery.From(new AuditListFilter("Communication", null, null, null), Plain, manila)!.Category);
        Assert.Equal(RequestEventCategory.Cost, AuditListQuery.From(new AuditListFilter("cost", null, null, null), Clinical, manila)!.Category);
        Assert.Equal(RequestEventCategory.Access, AuditListQuery.From(new AuditListFilter("Access", null, null, null), Clinical, manila)!.Category);

        Assert.Null(AuditListQuery.From(new AuditListFilter(null, new DateOnly(2026, 12, 10), new DateOnly(2026, 12, 9), null), Plain, manila));
        Assert.NotNull(AuditListQuery.From(new AuditListFilter(null, new DateOnly(2026, 12, 9), new DateOnly(2026, 12, 9), null), Plain, manila));
    }

    [Fact]
    public void TheCategories_OfferCostAndAccessOnlyWithTheirPermissions_AndCommunicationToEveryone()
    {
        Assert.DoesNotContain("Cost", AuditCategories.For(Plain));
        Assert.DoesNotContain("Access", AuditCategories.For(Plain));
        Assert.Contains("Communication", AuditCategories.For(Plain));
        Assert.Contains("Cost", AuditCategories.For(Clinical));
        Assert.Contains("Access", AuditCategories.For(Clinical));
    }

    [Fact]
    public void Integrity_IsNeverVerifiedWithoutAStoredCheck()
    {
        var none = RequestAuditTrailService.IntegrityView(null, headSeq: 12);
        Assert.Null(none.Latest);
        Assert.Equal(12, none.NewerRecords);

        var check = new AuditIntegrityCheck { Outcome = IntegrityOutcome.Verified, HeadSeq = 10, RecordsChecked = 10, FinishedAt = DateTimeOffset.UnixEpoch };
        var view = RequestAuditTrailService.IntegrityView(check, headSeq: 12);
        Assert.Equal("Verified", view.Latest!.Outcome);
        Assert.Equal(2, view.NewerRecords);
    }
}
