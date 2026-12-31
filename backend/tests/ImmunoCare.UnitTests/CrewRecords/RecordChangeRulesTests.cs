using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>What a record update shows as changed, needs and checks (crew-medical-records.md, E2 and module B1).</summary>
public sealed class RecordChangeRulesTests
{
    private static RecordChangeState State(
        RecordChangeType type, CrewCertificate? subject = null, CrewCertificate? updated = null, MedicalRecordEntry? exam = null, MedicalRecordEntry? draft = null,
        string? withdrawal = null, DateOnly? joining = null, bool unfinished = false)
    {
        draft ??= Draft(kind: exam is null ? RecordEntryKind.CertificateFiling : RecordEntryKind.MedicalRecord, outcome: exam?.Outcome);
        return new RecordChangeState
        {
            Update = new RecordUpdate
            {
                ClientId = Client, CrewMemberId = Crew, Type = type, CertificateId = subject?.Id, EntryId = exam?.Id, ReasonCode = "other",
                NeededBy = unfinished ? null : Today.AddDays(7),
            },
            Record = new RecordDraftState
            {
                Draft = draft,
                Crew = new DraftCrew(Crew, "CRW-1", "Test", "Crew", "Cook", true, null),
                Base = exam,
                Certificates = updated is null ? [] : [updated],
                Files = [],
                Withdrawals = withdrawal is null ? [] : [new CrewCertificateWithdrawal { ClientId = Client, CertificateId = subject!.Id, Reason = withdrawal }],
                Entries = exam is null ? [] : [exam],
                Current = subject is null ? [] : [subject],
                EarlierVersions = exam is null ? new HashSet<int>() : new HashSet<int> { exam.Id },
                EarlierFiles = [],
                Types = Types,
                DocumentTypes = [],
                Requirements = [],
                ClearanceRule = _ => new ValidityRuleFacts(null, 12, 24),
            },
            Subject = subject,
            ReasonName = "Other",
            Deployment = joining is { } date ? new RecordChangeDeploymentView(1, "MV Test", "planned", date) : null,
            Decisions = [],
            Names = new Dictionary<int, string>(),
        };
    }

    private static CrewCertificate Held() => Certificate(Medical, Today.AddDays(-300), Today.AddDays(65), "A-1");

    private static CrewCertificate Newer(CrewCertificate of, string? number = "A-1", bool file = true, DateOnly? issued = null)
    {
        var updated = DraftCertificate(of.CertificateTypeId, issued ?? Today, Today.AddDays(365), number);
        (updated.CrewRecordAttachmentId, updated.ReplacesCertificateId) = (file ? 9 : null, of.Id);
        return updated;
    }

    private static string[] Failures(RecordChangeState state) =>
        [.. RecordChangeRules.Validate(state, Today).Checks.Where(c => c.Level == CheckLevel.Fail).Select(c => $"{c.Rule}.{c.Message}").Order()];

    [Fact]
    public void OnlyWhatIsDifferent_CountsAsChanged()
    {
        var held = Held();
        var fields = RecordChangeRules.Fields(State(RecordChangeType.Update, held, Newer(held)));

        Assert.Equal(["issuedOn", "expiresOn", "document"], fields.Where(f => f.Changed).Select(f => f.Field));
        Assert.Equal((null, RecordChangeRules.NewFile), (fields.Single(f => f.Field == "document").Current, fields.Single(f => f.Field == "document").Updated));
        Assert.Equal(("A-1", "A-1"), (fields.Single(f => f.Field == "number").Current, fields.Single(f => f.Field == "number").Updated));

        // A new certificate has nothing before it; one taken out of use keeps its values.
        Assert.All(RecordChangeRules.Fields(State(RecordChangeType.Add, updated: Newer(held))), f => Assert.Null(f.Current));
        Assert.Equal(["withdrawReason"], RecordChangeRules.Fields(State(RecordChangeType.EndUse, held, withdrawal: "not-applicable")).Where(f => f.Changed).Select(f => f.Field));
    }

    [Fact]
    public void AnUpdate_NeedsAChange_ANewerDate_AndItsFile()
    {
        var held = Held();
        Assert.Empty(Failures(State(RecordChangeType.Update, held, Newer(held))));
        Assert.Equal(["change.not-newer"], Failures(State(RecordChangeType.Update, held, Newer(held, issued: held.IssuedOn))));
        Assert.Equal(["documents.certificate-file"], Failures(State(RecordChangeType.Update, held, Newer(held, file: false))));
        Assert.Equal(["change.request-unfinished"], Failures(State(RecordChangeType.Update, held, Newer(held), unfinished: true)));

        // A correction may be older, but it has to correct something.
        Assert.Empty(Failures(State(RecordChangeType.Correct, held, Newer(held, issued: held.IssuedOn.AddDays(-1)))));
        var same = DraftCertificate(Medical, held.IssuedOn, held.ExpiresOn, held.Number);
        same.ReplacesCertificateId = held.Id;
        Assert.Equal(["change.none", "documents.certificate-file"], Failures(State(RecordChangeType.Correct, held, same)));

        // Taken out of use: a reason, and no document.
        Assert.Equal(["change.reason-missing"], Failures(State(RecordChangeType.EndUse, held)));
        Assert.Empty(Failures(State(RecordChangeType.EndUse, held, withdrawal: "not-applicable")));
    }

    [Theory]
    [InlineData(364, false)]
    [InlineData(365, false)]
    [InlineData(366, true)]
    public void EndingBeforeTheCrewJoins_IsAWarning(int joiningIn, bool warned)
    {
        var held = Held();
        var state = State(RecordChangeType.Update, held, Newer(held), joining: Today.AddDays(joiningIn));

        Assert.Empty(Failures(state));
        Assert.Equal(warned, RecordChangeRules.Validate(state, Today).Checks.Any(c => c is { Rule: RecordChangeRules.DeploymentRule, Level: CheckLevel.Warn }));
    }

    public static TheoryData<FitnessOutcome, int, string?, string?, bool, bool> Exams => new()
    {
        { FitnessOutcome.FitToWork, 0, null, null, false, false },
        { FitnessOutcome.FitToWork, 0, null, "Dr. New", false, false },
        { FitnessOutcome.FitToWork, 1, null, null, true, false },
        { FitnessOutcome.FitToWork, 0, "Restriction", null, true, false },
        { FitnessOutcome.Unfit, 0, null, null, true, true },
    };

    [Theory]
    [MemberData(nameof(Exams))]
    public void TheOutcome_TheRestrictions_AndTheExamDate_NeedAnApproval_AndOnlyTheOutcomeADocument(
        FitnessOutcome outcome, int days, string? restriction, string? physician, bool approval, bool document)
    {
        var exam = Active(exam: Today.AddDays(-30));
        var draft = Draft(outcome, Today.AddDays(-30 + days));
        (draft.RestrictionSummary, draft.PhysicianName) = (restriction, physician);
        var state = State(RecordChangeType.Correct, exam: exam, draft: draft);

        Assert.Equal(approval, RecordChangeRules.ChangesFitness(state));
        Assert.Equal(document ? [RecordChangeRules.FitnessDocument] : [], RecordChangeRules.Requirements(state).Select(r => r.Code));
    }

    [Fact]
    public void ARecordOfAFinalizedRequest_WithoutCoverage_CanBeCorrected()
    {
        var exam = Active(exam: Today.AddDays(-30));
        var draft = Draft(exam: Today.AddDays(-30));
        (draft.MedicalRequestId, draft.PhysicianName) = (77, "Dr. New");
        (draft.Coverage, draft.SupersedesEntryId) = ([], exam.Id);

        Assert.Contains(RecordDraftSteps.Crew, RecordDraftRules.UnfinishedSteps(draft));
        Assert.Empty(Failures(State(RecordChangeType.Correct, exam: exam, draft: draft)));

        // What the update can change still has to be complete.
        draft.PhysicianName = null;
        draft.PhysicianLicense = "PRC-1";
        Assert.Equal(["completeness.step-unfinished"], Failures(State(RecordChangeType.Correct, exam: exam, draft: draft)));
    }

    [Fact]
    public void WhatCanBeEdited_DependsOnTheUpdate_AndARequestKeepsItsOwnFacts()
    {
        var held = Held();
        string[] Editable(RecordChangeState state) => [.. RecordChangeRules.Fields(state).Select(f => f.Field).Where(f => RecordChangeRules.IsEditable(state, f))];

        Assert.Contains("certificateType", Editable(State(RecordChangeType.Add, updated: Newer(held))));
        Assert.DoesNotContain("certificateType", Editable(State(RecordChangeType.Update, held, Newer(held))));
        Assert.Equal(["withdrawReason", "remarks"], Editable(State(RecordChangeType.EndUse, held)));

        var exam = Active(exam: Today.AddDays(-30));
        Assert.Contains("fitnessOutcome", Editable(State(RecordChangeType.Correct, exam: exam, draft: Draft(exam: Today.AddDays(-30)))));
        var ofRequest = Draft(exam: Today.AddDays(-30));
        ofRequest.MedicalRequestId = 77;
        Assert.Equal(["physicianName", "physicianLicense", "remarks"], Editable(State(RecordChangeType.Correct, exam: exam, draft: ofRequest)));
    }

    [Fact]
    public void ReadinessReasons_FollowTheReadiness()
    {
        CrewRecordFacts Facts(CrewMedicalStatus status, bool missing = false, int expires = 100) =>
            new(status, missing, false, Today.AddDays(expires), null, Today.AddDays(expires), null);

        Assert.Equal(ReadinessReasons.Ready, ReadinessReasons.Of(Facts(CrewMedicalStatus.FitToWork, expires: 0), Today));
        Assert.Equal(ReadinessReasons.CertificateExpired, ReadinessReasons.Of(Facts(CrewMedicalStatus.FitToWork, expires: -1), Today));
        Assert.Equal(ReadinessReasons.CertificateMissing, ReadinessReasons.Of(Facts(CrewMedicalStatus.FitToWork, missing: true), Today));
        Assert.Equal(ReadinessReasons.Restrictions, ReadinessReasons.Of(Facts(CrewMedicalStatus.FitWithRestrictions), Today));
        Assert.Equal(ReadinessReasons.Unfit, ReadinessReasons.Of(Facts(CrewMedicalStatus.Unfit, missing: true), Today));
        Assert.Equal(ReadinessReasons.ResultPending, ReadinessReasons.Of(Facts(CrewMedicalStatus.PendingUpdate), Today));
        Assert.Equal(ReadinessReasons.NoRecord, ReadinessReasons.Of(Facts(CrewMedicalStatus.NoRecord), Today));

        // The reason never says ready when the readiness doesn't.
        foreach (var status in Enum.GetValues<CrewMedicalStatus>())
        {
            foreach (var facts in new[] { Facts(status), Facts(status, missing: true), Facts(status, expires: -1) })
            {
                var ready = CrewCompliance.ReadinessOf(facts, Today) == ClearanceReadiness.ReadyForOnboarding;
                Assert.Equal(ready, ReadinessReasons.Of(facts, Today) == ReadinessReasons.Ready);
            }
        }
    }

    // ---- The update itself ----

    [Fact]
    public void AnUpdate_IsSubmittedAndClosedOnce()
    {
        var update = new RecordUpdate { ReasonCode = "other" };
        Assert.Throws<InvalidOperationException>(() => update.Withdraw(1, At(Today)));
        update.Submit("MRU-2026-000001", [new RecordFieldChange("number", "A", "B")], Guid.NewGuid(), At(Today));
        Assert.True(update.IsPending);
        Assert.Throws<InvalidOperationException>(() => update.Submit("MRU-2026-000002", [], Guid.NewGuid(), At(Today)));
        update.Reject(2, At(Today));
        Assert.Equal((RecordChangeStatus.Rejected, 2), (update.Status, update.ClosedBy));
        Assert.Throws<InvalidOperationException>(() => update.Apply(2, At(Today)));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(-1, true)]
    public void AReview_IsDueFromItsDay(int? inDays, bool due) => Assert.Equal(due, CrewMedicalReview.IsDue(inDays is { } days ? Today.AddDays(days) : null, Today));

    [Fact]
    public void Numbers_HaveOneForm()
    {
        Assert.Equal("MRU-2026-000123", RecordChangeNumber.Format(2026, 123));
        Assert.True(RecordChangeNumber.IsValid("MRU-2026-000123"));
        Assert.True(RecordChangeNumber.Format(9999, 999_999_999_999).Length <= RecordChangeNumber.MaxLength);
        Assert.All(new[] { null, "", "MRU-2026-123", "CMR-2026-000123", "MRU-2026-000123\n" }, n => Assert.False(RecordChangeNumber.IsValid(n)));
    }

    [Fact]
    public void AnApproval_IsForOneSubject()
    {
        var steps = StandardApprovals.Policies.Single(p => p.ActionType == ApprovalActionType.RecordUpdate).Steps
            .Select(s => new ApprovalStepSpec(s.Level, ApproverKind.Role, s.RoleCode, null, ApprovalStepMode.AnyOne, s.Kind, s.DueWorkingHours)).ToList();
        var approval = ApprovalInstance.StartForRecordUpdate(Client, 5, 9, steps, At(Today));

        Assert.Equal((null, null, 5), (approval.ChangeRequestId, approval.MedicalRequestId, approval.RecordUpdateId));
        Assert.Equal((ApprovalInstanceStatus.Pending, "MEDICAL-OFFICER", 16), (approval.Status, Assert.Single(approval.ApproverRoleCodes), steps[0].DueWorkingHours));
    }
}
