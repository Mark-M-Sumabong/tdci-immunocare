using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.Approvals.ApprovalsTestData;

namespace ImmunoCare.UnitTests.Approvals;

/// <summary>Clarifications (medical-request-actions.md, Part 3, decisions 5 and 7 to 9): the states, the limits, the paused time, the texts and what changed.</summary>
public sealed class ClarificationRulesTests
{
    private const int RequestId = 11;
    private static readonly ClarificationSettings Settings = new();

    private static readonly ClarifiableRequest Waiting = new(RequestId, 1, MedicalRequestStage.PendingApproval, 5, Requester, 411, "IMC-REQ-11");

    internal static RequestClarification Sent(
        DateTimeOffset at, int round = 1, int by = ApproverId, int id = 1, DateTimeOffset? due = null, params int[] recipients)
    {
        var clarification = RequestClarification.StartDraft(1, RequestId, by);
        clarification.Id = id;
        clarification.Send(
            round, ClarificationReasons.CoverageUnclear, recipients.Length == 0 ? [Requester] : recipients, 50 + id, 60 + id, at,
            due ?? WorkingHours.Add(Calendar, at, Settings.ResponseWorkingHours), Guid.NewGuid());
        return clarification;
    }

    internal static RequestClarification Answered(DateTimeOffset at, DateTimeOffset answered, int round = 1, int id = 1)
    {
        var clarification = Sent(at, round, id: id);
        clarification.Answer(Requester, answered, 90, withRevision: false, Guid.NewGuid());
        return clarification;
    }

    private static RequestClarification InState(ClarificationStatus status)
    {
        switch (status)
        {
            case ClarificationStatus.Draft:
                return RequestClarification.StartDraft(1, RequestId, ApproverId);
            case ClarificationStatus.Open:
                return Sent(At(12, 28, 9));
            case ClarificationStatus.Answered:
                return Answered(At(12, 28, 9), At(12, 28, 10));
            case ClarificationStatus.Closed:
                var closed = Answered(At(12, 28, 9), At(12, 28, 10));
                closed.Close(ApproverId, At(12, 28, 11), ClarificationEnd.Decided);
                return closed;
            default:
                var withdrawn = Sent(At(12, 28, 9));
                withdrawn.Withdraw(ApproverId, At(12, 28, 10), Guid.NewGuid());
                return withdrawn;
        }
    }

    // ---- The states ----

    public static TheoryData<ClarificationStatus, string, ClarificationStatus?> Transitions()
    {
        var allowed = new Dictionary<(ClarificationStatus, string), ClarificationStatus>
        {
            [(ClarificationStatus.Draft, "save")] = ClarificationStatus.Draft,
            [(ClarificationStatus.Draft, "send")] = ClarificationStatus.Open,
            [(ClarificationStatus.Open, "answer")] = ClarificationStatus.Answered,
            [(ClarificationStatus.Open, "withdraw")] = ClarificationStatus.Withdrawn,
            [(ClarificationStatus.Open, "cancel")] = ClarificationStatus.Closed,
            [(ClarificationStatus.Answered, "decide")] = ClarificationStatus.Closed,
            [(ClarificationStatus.Answered, "new-round")] = ClarificationStatus.Closed,
            [(ClarificationStatus.Answered, "cancel")] = ClarificationStatus.Closed,
        };
        var data = new TheoryData<ClarificationStatus, string, ClarificationStatus?>();
        foreach (var from in Enum.GetValues<ClarificationStatus>())
        {
            foreach (var step in new[] { "save", "send", "answer", "withdraw", "decide", "new-round", "cancel" })
            {
                data.Add(from, step, allowed.TryGetValue((from, step), out var to) ? to : null);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Transitions))]
    public void EveryStep_FromEveryState_IsAllowedOrRefused(ClarificationStatus from, string step, ClarificationStatus? to)
    {
        var clarification = InState(from);
        var at = At(12, 29, 9);
        void Do()
        {
            switch (step)
            {
                case "save": clarification.SaveDraft(null, "Text", [Requester], [], false); break;
                case "send": clarification.Send(1, "other", [Requester], 1, 2, at, at, Guid.NewGuid()); break;
                case "answer": clarification.Answer(Requester, at, 3, false, Guid.NewGuid()); break;
                case "withdraw": clarification.Withdraw(ApproverId, at, Guid.NewGuid()); break;
                case "decide": clarification.Close(ApproverId, at, ClarificationEnd.Decided); break;
                case "new-round": clarification.Close(ApproverId, at, ClarificationEnd.NewRound); break;
                default: clarification.Close(ApproverId, at, ClarificationEnd.RequestCancelled); break;
            }
        }

        if (to is { } expected)
        {
            Do();
            Assert.Equal(expected, clarification.Status);
        }
        else
        {
            Assert.Throws<InvalidOperationException>(Do);
            Assert.Equal(from, clarification.Status);
        }
    }

    [Fact]
    public void Sending_ClearsTheDraftsText_AndKeepsThePeopleOnce()
    {
        var clarification = RequestClarification.StartDraft(1, RequestId, ApproverId);
        clarification.SaveDraft("other", "A question", [Requester, 21], [5], true);

        clarification.Send(1, "coverage-unclear", [21, 22, 22], 50, 60, At(12, 28, 9), At(12, 29, 9), Guid.NewGuid());

        Assert.Null(clarification.DraftMessage);
        Assert.Empty(clarification.DraftAttachmentIds);
        Assert.False(clarification.DraftCrewUpdate);
        Assert.Equal([21, 22], clarification.Recipients.Select(r => r.UserId));
    }

    [Fact]
    public void AnAnswer_NeedsAMessageOrARevision() =>
        Assert.Throws<InvalidOperationException>(() => Sent(At(12, 28, 9)).Answer(Requester, At(12, 28, 10), null, withRevision: false, Guid.NewGuid()));

    // ---- Who and how often ----

    [Theory]
    [InlineData(MedicalRequestStage.PendingApproval, ApproverId, null)]
    [InlineData(MedicalRequestStage.PendingApproval, Requester, "own-request")]
    [InlineData(MedicalRequestStage.Approved, ApproverId, "not-pending-approval")]
    [InlineData(MedicalRequestStage.Rejected, ApproverId, "request-closed")]
    [InlineData(MedicalRequestStage.Cancelled, ApproverId, "request-closed")]
    public void OnlyARequestTheUserCouldDecide_CanBeAskedAbout(MedicalRequestStage stage, int userId, string? code) =>
        Assert.Equal(code, ClarificationRules.WhyNot(Waiting with { Stage = stage }, userId, [], Settings));

    [Fact]
    public void ThreeRounds_ThenTheLimit_AndAWithdrawnOneUsesNone()
    {
        var withdrawn = InState(ClarificationStatus.Withdrawn);
        List<RequestClarification> sent = [withdrawn, InState(ClarificationStatus.Closed), InState(ClarificationStatus.Closed)];
        Assert.Equal(1, ClarificationRules.RoundsLeft(sent, Settings));
        Assert.Null(ClarificationRules.WhyNot(Waiting, ApproverId, sent, Settings));

        sent.Add(InState(ClarificationStatus.Answered));

        Assert.Equal(0, ClarificationRules.RoundsLeft(sent, Settings));
        Assert.Equal(ClarificationCodes.Limit, ClarificationRules.WhyNot(Waiting, ApproverId, sent, Settings));
    }

    [Fact]
    public void AnOpenOne_BlocksAnother_AndTheStatusFollowsTheLatest()
    {
        Assert.Equal(ClarificationCodes.Open, ClarificationRules.WhyNot(Waiting, ApproverId, [InState(ClarificationStatus.Open)], Settings));
        Assert.Equal(ClarificationState.Open, ClarificationRules.StateOf([InState(ClarificationStatus.Closed), InState(ClarificationStatus.Open)]));
        Assert.Equal(ClarificationState.Answered, ClarificationRules.StateOf([InState(ClarificationStatus.Answered)]));
        Assert.Null(ClarificationRules.StateOf([InState(ClarificationStatus.Withdrawn)]));
        Assert.Null(ClarificationRules.StateOf([]));
    }

    [Fact]
    public void WhoMayReceiveOne()
    {
        var person = new ClarificationPerson(30, "Test Person", true, false, true, true, []);
        bool May(ClarificationPerson p) => ClarificationRules.MayReceive(p, Waiting, ApproverId);

        Assert.False(May(person));
        Assert.True(May(person with { CanOpenRequest = true }));
        Assert.True(May(person with { UserId = Requester }));
        Assert.True(May(person with { RoleCodes = [SystemRoles.CrewingOfficer] }));
        Assert.True(May(person with { RoleCodes = [SystemRoles.ClinicCoordinator] }));
        Assert.False(May(person with { RoleCodes = [SystemRoles.HrManager] }));
        Assert.False(May(person with { CanOpenRequest = true, Active = false }));
        Assert.False(May(person with { CanOpenRequest = true, CanViewCommunication = false }));
        Assert.False(May(person with { UserId = ApproverId, CanOpenRequest = true }));
    }

    // ---- The paused time (decision 7) ----

    [Fact]
    public void TheApprovalsTime_StopsWhileItWaits_AndGoesOnAfterTheAnswer()
    {
        // Submitted Monday 08:00 with a target of one working day; asked at 12:00 and answered on Tuesday at 12:00.
        var submitted = At(12, 28, 8);
        IReadOnlyList<ProcessStep> steps = [.. StandardProcessDefinition.Steps.Select(s => s.Key == RequestMilestones.Approved ? s with { TargetWorkingDays = 1m } : s)];
        ApprovalTimeLeft Left(RequestClarification clarification, DateTimeOffset now) =>
            ApprovalTiming.OfRequest(submitted, steps, ClarificationRules.Paused([clarification]), Calendar, now)!;

        var open = Sent(At(12, 28, 12));
        Assert.Equal(Left(open, At(12, 28, 13)).Minutes, Left(open, At(12, 30, 9)).Minutes);
        Assert.True(Left(open, At(12, 30, 9)).Paused);
        Assert.Null(Left(open, At(12, 30, 9)).DueAt);

        var answered = Answered(At(12, 28, 12), At(12, 29, 12));
        Assert.False(Left(answered, At(12, 29, 13)).Paused);
        Assert.Equal(At(12, 30, 8), Left(answered, At(12, 29, 13)).DueAt);

        // Withdrawn: counts again from then.
        var withdrawn = Sent(At(12, 28, 12));
        withdrawn.Withdraw(ApproverId, At(12, 29, 12), Guid.NewGuid());
        Assert.Equal(At(12, 30, 8), Left(withdrawn, At(12, 29, 13)).DueAt);
    }

    [Fact]
    public void WithIssues_LeavesThePausedTimeOut_AndIsUnchangedWithoutOne()
    {
        var submitted = At(12, 21, 8);
        var now = At(12, 29, 10);
        var facts = new RequestIssueFacts(new SlaFacts(MedicalRequestStage.PendingApproval, null, submitted, null, 5), null, null, false, null, [], []);

        Assert.Contains(RequestIssueCodes.ApprovalOverdue, RequestIssueRules.Evaluate(facts, Calendar, now));
        Assert.DoesNotContain(
            RequestIssueCodes.ApprovalOverdue,
            RequestIssueRules.Evaluate(facts with { Paused = ClarificationRules.Paused([Sent(At(12, 21, 10))]) }, Calendar, now));

        // One asked when it was already late doesn't undo the delay.
        Assert.Contains(
            RequestIssueCodes.ApprovalOverdue,
            RequestIssueRules.Evaluate(facts with { Paused = ClarificationRules.Paused([Sent(At(12, 28, 10))]) }, Calendar, now));
    }

    [Fact]
    public void TheRequestsSla_TakesNoNoticeOfClarifications()
    {
        // It starts at the approval, and its facts have no place for a pause at all.
        Assert.DoesNotContain(typeof(SlaFacts).GetProperties(), p => p.PropertyType == typeof(IReadOnlyList<PausedInterval>));
        var approved = new SlaFacts(MedicalRequestStage.Approved, At(12, 28, 8), At(12, 21, 8), null, 5);
        Assert.Equal(SlaCalculator.Calculate(approved, Calendar, Now), SlaCalculator.Calculate(approved with { RequestedAt = At(12, 14, 8) }, Calendar, Now));
    }

    [Fact]
    public void ProcessTracking_ShowsEachStep_UnderTheApproval_WithThePausedTime()
    {
        var rows = ClarificationSubEvents.Rows(
            [
                new(2, 2, ClarificationStatus.Open, At(12, 29, 9), "Test Approver", null, null, null, null),
                new(1, 1, ClarificationStatus.Closed, At(12, 28, 0), "Test Approver", At(12, 28, 12), "Test Requester", At(12, 29, 9), "Test Approver"),
                new(3, 1, ClarificationStatus.Withdrawn, At(12, 23, 0), "Test Approver", null, null, At(12, 23, 12), null),
            ],
            Calendar);

        Assert.Equal(
            [
                ("clarification-3-requested", ProcessStepStatus.Completed), ("clarification-3-withdrawn", ProcessStepStatus.Cancelled),
                ("clarification-1-requested", ProcessStepStatus.Completed), ("clarification-1-answered", ProcessStepStatus.Completed),
                ("clarification-2-requested", ProcessStepStatus.InProgress),
            ],
            rows.Select(r => (r.Key, r.Status)));
        Assert.All(rows, r => Assert.Equal((RequestMilestones.Approved, "subEvent"), (r.ParentKey, r.Kind)));
        Assert.Equal("0.5", rows[3].Remark.Params!["pausedDays"]);
        Assert.Equal(OwnerKinds.Unknown, rows[1].Owner.Kind);
        Assert.Empty(ClarificationSubEvents.Rows([], Calendar));
    }

    [Fact]
    public void TheSlaTab_AddsUpThePausedDays()
    {
        Assert.Null(ClarificationTimes.PausedDays([], Calendar, Now));
        Assert.Equal(1.0m, ClarificationTimes.PausedDays(
            [
                new(1, 1, ClarificationStatus.Closed, At(12, 28, 0), null, At(12, 28, 12), null, null, null),
                new(2, 2, ClarificationStatus.Open, At(12, 29, 0), null, null, null, null, null),
            ],
            Calendar,
            At(12, 29, 12)));
    }

    [Fact]
    public void TheAnswersTime_IsInOfficeHours()
    {
        var sent = At(12, 28, 15);
        var due = WorkingHours.Add(Calendar, sent, 9);
        Assert.Equal(At(12, 29, 15), due);

        var left = ClarificationTimes.Left(sent, due, Calendar, At(12, 29, 10));
        Assert.Equal((300, 540, false), (left.Minutes, left.TargetMinutes, left.Overdue));
        var late = ClarificationTimes.Left(sent, due, Calendar, At(12, 29, 16));
        Assert.Equal((60, true), (late.Minutes, late.Overdue));
    }

    // ---- The suggested texts (decision 9) ----

    public static TheoryData<string> ReasonCodes() => [.. ClarificationReasons.Standard.Select(r => r.Code), "a-companys-own"];

    [Theory]
    [MemberData(nameof(ReasonCodes))]
    public void EveryReason_HasAText_WithNothingClinical_NoAmount_AndWithinTheLimit(string reason)
    {
        ClarificationTemplateFacts[] cases =
        [
            new("IMC-REQ-11", CoverageType.PartiallyCovered, "HealthFirst", new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 15), ["Passport", "Seaman's Book"]),
            new("IMC-REQ-11", null, null, null, new DateOnly(2027, 1, 15), []),
            new("IMC-REQ-11", CoverageType.SelfPay, new string('c', 200), null, new DateOnly(2027, 1, 15), [.. Enumerable.Range(1, 40).Select(i => $"Document number {i}")]),
        ];
        foreach (var facts in cases)
        {
            var text = ClarificationTemplates.Text(reason, facts);
            Assert.InRange(text.Length, 20, RequestClarification.MessageMaxLength);
            Assert.Contains("IMC-REQ-11", text, StringComparison.Ordinal);
            Assert.False(ClinicalKeywords.Match(text), text);
            Assert.DoesNotContain("PHP", text, StringComparison.Ordinal);
            Assert.DoesNotContain("%", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheTexts_AreFilledIn()
    {
        var facts = new ClarificationTemplateFacts(
            "IMC-REQ-11", CoverageType.CompanyCovered, "HealthFirst", new DateOnly(2027, 1, 20), new DateOnly(2027, 1, 15), [.. Enumerable.Range(1, 40).Select(i => $"Document number {i}")]);

        Assert.Contains("company covered", ClarificationTemplates.Text(ClarificationReasons.CoverageUnclear, facts), StringComparison.Ordinal);
        Assert.Contains("HealthFirst", ClarificationTemplates.Text(ClarificationReasons.ClinicPreference, facts), StringComparison.Ordinal);
        Assert.Contains("20 January 2027", ClarificationTemplates.Text(ClarificationReasons.DeploymentDateUnclear, facts), StringComparison.Ordinal);
        Assert.Contains("do not write medical details", ClarificationTemplates.Text(ClarificationReasons.IncompleteInformation, facts), StringComparison.Ordinal);
        Assert.Matches(@"Document number 1, .* and \d+ more\. ", ClarificationTemplates.Text(ClarificationReasons.DocumentInvalid, facts));
        Assert.False(ClinicalKeywords.Match(ClarificationTemplates.CrewUpdate("IMC-REQ-11")));
    }

    [Fact]
    public void ClinicalDocuments_AreNeverNamed()
    {
        RequirementData Needed(int type, string name, DocumentSensitivity sensitivity) =>
            new(type, type, name, sensitivity, RequirementLevel.Required, null, RequirementApplicability.Applies, null, null, null, null, type, 1);

        Assert.Equal(
            ["Passport"],
            ClarificationTemplates.DocumentsToName(
                [Needed(1, "Passport", DocumentSensitivity.Standard), Needed(2, "HIV Test", DocumentSensitivity.Clinical), Needed(3, "Certificate", DocumentSensitivity.Clearance)], []));
    }

    // ---- What changed ----

    [Fact]
    public void WhatChanged_IsFromSendingToTheAnswer_FirstBeforeToLastAfter()
    {
        var sent = At(12, 28, 9);
        var answered = At(12, 28, 15);
        var changes = ClarificationRevision.Between(
            sent,
            answered,
            [
                new("coverageType", At(12, 28, 12), "PartiallyCovered", "SelfPay"),
                new("coverageType", At(12, 28, 10), "CompanyCovered", "PartiallyCovered"),
                new("remarks", At(12, 28, 10), "Same", "Other"),
                new("remarks", At(12, 28, 11), "Other", "Same"),
                new("priority", At(12, 28, 8), "Standard", "Urgent"),
                new("priority", At(12, 28, 16), "Urgent", "Critical"),
            ],
            [
                new("Passport", DocumentSensitivity.Standard, At(12, 28, 11), true),
                new("Chest X-Ray", DocumentSensitivity.Clinical, At(12, 28, 11), false),
                new("Visa", DocumentSensitivity.Standard, At(12, 28, 16), false),
            ],
            sensitivity => sensitivity == DocumentSensitivity.Standard);

        Assert.Equal([new RevisedFieldView("coverageType", "CompanyCovered", "SelfPay")], changes.Fields);
        Assert.Equal([new RevisedDocumentView("Passport", true)], changes.Documents);
    }

    // ---- Reading a request because of a question (X-20) ----

    [Fact]
    public void BeingAsked_OpensTheRequest_ForReadingOnly()
    {
        var viewer = new RequestScopeViewer(30, CanApprove: false, CanViewTeam: false, CanViewAll: false, []);
        var request = new RequestAccessFacts(MedicalRequestStage.PendingApproval, Requester, Requester, 2, null, false);
        var asked = request with { ClarificationSentToViewer = true };

        Assert.Equal(RequestAccess.None, RequestAccessRules.For(request, viewer));
        Assert.Equal(RequestAccess.Read, RequestAccessRules.For(asked, viewer));
        Assert.True(RequestAccessRules.OnlyThroughClarification(asked, viewer));
        Assert.False(RequestAccessRules.OnlyThroughClarification(request, viewer));

        // It takes nothing from someone who had more.
        Assert.Equal(RequestAccess.Act, RequestAccessRules.For(asked, viewer with { UserId = Requester }));
        Assert.False(RequestAccessRules.OnlyThroughClarification(asked, viewer with { CanViewAll = true }));
        Assert.Equal(RequestAccess.None, RequestAccessRules.For(asked with { Stage = MedicalRequestStage.Draft }, viewer));

        IQueryable<int> Ids(params int[] ids) => ids.AsQueryable();
        MedicalRequest[] requests = [New(1), New(2), New(3)];
        int[] Seen(RequestScopeSources sources) =>
            [.. RequestScopeFilter.Apply(requests.AsQueryable(), RequestScope.Accessible, viewer, sources).Select(r => r.Id)];
        var none = Array.Empty<MedicalRequestAssignment>().AsQueryable();
        Assert.Equal([1], Seen(new RequestScopeSources(none, Ids(1))));
        Assert.Equal([1, 2], Seen(new RequestScopeSources(none, Ids(1)) { ClarifiedRequestIds = Ids(2) }));
    }

    // ---- The audit rows ----

    [Fact]
    public void Closing_WritesCodesOnly()
    {
        var draft = ClarificationRules.Close(InState(ClarificationStatus.Answered), ApproverId, Now, ClarificationEnd.Decided);

        Assert.Equal((RequestId, RequestEventCodes.ClarificationClosed), (draft.RequestId, draft.ActionCode));
        Assert.Equal("""{"change":"decided","round":1,"threadId":51}""", draft.ParametersJson());
    }

    private static MedicalRequest New(int id) => new() { Id = id, ClientId = 1, Stage = MedicalRequestStage.PendingApproval, RequestingUnitId = 2, CreatedBy = Requester };
}
