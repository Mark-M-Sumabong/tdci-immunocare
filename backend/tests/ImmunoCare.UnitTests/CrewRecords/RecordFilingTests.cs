using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>Entries, record numbers, filing certificates and finalized requests (crew-medical-records.md, decisions 1, 2, 8 and 9).</summary>
public sealed class RecordFilingTests
{
    private static MedicalRecordEntry File(
        MedicalRecordEntry entry, CrewCertificate[] incoming, CrewCertificate[] existing, MedicalRecordEntry[]? exams = null, CrewCertificate[]? corrected = null)
    {
        RecordFiling.File(entry, incoming, existing, exams ?? [], Types, corrected);
        return entry;
    }

    private static FinalizedRecord Finalize(
        FinalizedRequestFacts request, MedicalRecordEntry[]? entries = null, CrewCertificate[]? certificates = null) =>
        FinalizedRecords.Create(request, "CMR-2026-000124", entries ?? [], certificates ?? [], Types);

    // ---- Numbers and entries ----

    [Fact]
    public void RecordNumbers_HaveTheirOwnPrefix()
    {
        Assert.Equal("CMR-2026-000123", RecordNumber.Format(2026, 123));
        Assert.Equal(RecordNumber.MaxLength, RecordNumber.Format(9999, 999_999_999_999).Length);
        Assert.False(RecordNumber.IsValid("MR-2026-000123"));
        Assert.False(RecordNumber.IsValid("CMR-2026-000123\n"));
        Assert.False(RequestNumber.IsValid("CMR-2026-000123"));
        Assert.Throws<ArgumentOutOfRangeException>(() => RecordNumber.Format(2026, 0));
    }

    [Fact]
    public void AnUpdate_SupersedesTheEarlierEntry_AndKeepsIt()
    {
        var earlier = Active(FitnessOutcome.Pending);
        var update = Draft();

        update.Supersede(earlier);
        update.Activate("CMR-2026-000200", 7, At(Today), Guid.NewGuid(), "Checked");

        Assert.Equal((RecordEntryStatus.Superseded, FitnessOutcome.Pending), (earlier.Status, earlier.Outcome));
        Assert.Equal((RecordEntryStatus.Active, (int?)earlier.Id, "CMR-2026-000200", "Checked"),
            (update.Status, update.SupersedesEntryId, update.RecordNumber, update.ReviewNotes));
        // The earlier one can't be superseded again, nor an active entry changed.
        Assert.Throws<InvalidOperationException>(() => Draft().Supersede(earlier));
        Assert.Throws<InvalidOperationException>(() => update.Supersede(Active()));
        Assert.Throws<InvalidOperationException>(() => update.Activate("CMR-2026-000201", 7, At(Today), Guid.NewGuid()));
    }

    [Fact]
    public void AnEntry_SupersedesOnlyTheSameCrewMembersOfTheSameKind()
    {
        var otherCrew = Active();
        otherCrew.CrewMemberId = Crew + 1;

        Assert.Throws<ArgumentException>(() => Draft().Supersede(otherCrew));
        Assert.Throws<ArgumentException>(() => Draft().Supersede(Active(null, kind: RecordEntryKind.CertificateFiling)));
        Assert.Equal(RecordEntryStatus.Active, otherCrew.Status);
    }

    [Fact]
    public void AnIncompleteDraft_CantBecomeActive()
    {
        static void Fails(MedicalRecordEntry entry) =>
            Assert.Throws<InvalidOperationException>(() => entry.Activate("CMR-2026-000001", 7, At(Today), Guid.NewGuid()));

        Fails(Draft(outcome: null));
        var undated = Draft();
        undated.ExamDate = null;
        Fails(undated);
        var restricted = Draft(FitnessOutcome.FitWithRestrictions);
        restricted.RestrictionSummary = " ";
        Fails(restricted);
        Fails(Draft(FitnessOutcome.FitToWork, kind: RecordEntryKind.CertificateFiling));
        Assert.Throws<ArgumentException>(() => Draft().Activate("MR-2026-000001", 7, At(Today), Guid.NewGuid()));
        Assert.Throws<ArgumentException>(() => Draft().Activate("CMR-2026-000001", 7, At(Today), Guid.Empty));
    }

    // ---- Certificates ----

    [Fact]
    public void ANewCertificate_ReplacesTheEarlierOfItsType_AndKeepsIt()
    {
        var old = Certificate(Medical, Today.AddYears(-1), Today.AddDays(5));
        var other = Certificate(Vaccination, Today.AddYears(-1));
        var renewed = DraftCertificate(Medical, Today, Today.AddYears(1));

        File(Active(null, kind: RecordEntryKind.CertificateFiling), [renewed], [old, other]);

        Assert.Equal((CertificateState.Replaced, renewed), (old.State, old.ReplacedBy));
        Assert.Equal([CertificateState.Current, CertificateState.Current], [renewed.State, other.State]);
    }

    [Fact]
    public void ACertificateIssuedEarlier_GoesStraightToTheHistory_UnlessItCorrectsTheCurrentOne()
    {
        var current = Certificate(Medical, Today.AddDays(-10));
        var old = DraftCertificate(Medical, Today.AddYears(-2));
        File(Active(), [old], [current]);
        Assert.Equal((CertificateState.Replaced, current, CertificateState.Current), (old.State, old.ReplacedBy, current.State));

        var correction = DraftCertificate(Medical, Today.AddDays(-20));
        File(Active(), [correction], [current], corrected: [current]);
        Assert.Equal((CertificateState.Current, CertificateState.Replaced), (correction.State, current.State));
    }

    [Fact]
    public void OtherCertificates_StandSideBySide()
    {
        var first = Certificate(Other, Today.AddDays(-10));
        var second = DraftCertificate(Other);

        File(Active(), [second], [first]);

        Assert.Equal([CertificateState.Current, CertificateState.Current], [first.State, second.State]);
    }

    [Fact]
    public void AnUnfitOutcome_EndsAnEarlierClearance_AndNothingElse()
    {
        var clearance = Certificate(FitToWork, Today.AddMonths(-5), Today.AddMonths(7));
        var medical = Certificate(Medical, Today.AddMonths(-5), Today.AddMonths(7));

        var unfit = File(Active(FitnessOutcome.Unfit), [], [clearance, medical]);

        Assert.Equal((CertificateState.Withdrawn, WithdrawalReasons.LaterUnfit, unfit.ConfirmedBy, unfit.ConfirmedAt),
            (clearance.State, clearance.WithdrawnReason, clearance.WithdrawnBy, clearance.WithdrawnAt));
        Assert.Equal(CertificateState.Current, medical.State);
        var facts = CrewCompliance.Facts(unfit, [clearance, medical], [new ResolvedRequirement(FitToWork, true, true)], FitToWork);
        Assert.False(CrewCompliance.HasValidClearance(facts, Today));
        Assert.Equal(RecordCompliance.NonCompliant, CrewCompliance.ComplianceOf(facts, Today));
    }

    [Fact]
    public void AnOldUnfitExam_EnteredLate_DoesntEndANewerClearance()
    {
        var clearance = Certificate(FitToWork, Today.AddDays(-10), Today.AddYears(1));

        File(Active(FitnessOutcome.Unfit, Today.AddDays(-60)), [], [clearance]);

        Assert.Equal(CertificateState.Current, clearance.State);
    }

    [Fact]
    public void AClearanceEnteredLate_IsEndedByAnUnfitExamAfterIt_ButNotByOneThatWasSuperseded()
    {
        var unfit = Active(FitnessOutcome.Unfit, Today.AddDays(-10));
        var late = DraftCertificate(FitToWork, Today.AddDays(-30), Today.AddYears(1));
        File(Active(exam: Today.AddDays(-30)), [late], [], [unfit]);
        Assert.Equal((CertificateState.Withdrawn, WithdrawalReasons.LaterUnfit), (late.State, late.WithdrawnReason));

        var correction = Draft(exam: Today.AddDays(-10));
        correction.Supersede(unfit);
        var after = DraftCertificate(FitToWork, Today.AddDays(-30), Today.AddYears(1));
        File(Active(exam: Today.AddDays(-30)), [after], [], [unfit]);
        Assert.Equal(CertificateState.Current, after.State);
    }

    [Fact]
    public void ASecondExamOnTheSameDay_CanClearTheCrewMemberAgain()
    {
        var clearance = DraftCertificate(FitToWork, Today, Today.AddYears(1));

        File(Active(), [clearance], [], [Active(FitnessOutcome.Unfit)]);

        Assert.Equal(CertificateState.Current, clearance.State);
    }

    [Fact]
    public void AClearance_IsJudgedByItsExam_NotByTheLaterReleaseOfTheResults()
    {
        // Examined on the 1st and released on the 6th; found unfit on the 4th.
        var exam = Active(exam: Today.AddDays(-28));
        var clearance = Certificate(FitToWork, Today.AddDays(-23), Today.AddYears(1), entry: exam);

        File(Active(FitnessOutcome.Unfit, Today.AddDays(-25)), [], [clearance]);

        Assert.Equal(CertificateState.Withdrawn, clearance.State);
    }

    [Fact]
    public void ACertificate_RefusesWhatItsStateDoesntAllow()
    {
        var certificate = Certificate(Medical);

        Assert.Throws<InvalidOperationException>(certificate.File);
        Assert.Throws<ArgumentException>(() => certificate.ReplaceWith(certificate));
        Assert.Throws<ArgumentException>(() => certificate.ReplaceWith(DraftCertificate(FitToWork)));
        Assert.Throws<ArgumentException>(() => certificate.Withdraw("because", 7, At(Today)));
        certificate.Withdraw(WithdrawalReasons.RevokedByIssuer, 7, At(Today));
        Assert.Throws<InvalidOperationException>(() => certificate.ReplaceWith(DraftCertificate(Medical)));
        Assert.Throws<InvalidOperationException>(() => RecordFiling.File(Draft(), [], [], [], Types));
    }

    // ---- Finalized requests ----

    [Theory]
    [InlineData("PEME", RecordPurpose.Peme, null, "MEDICAL_CERTIFICATE,FIT_TO_WORK_CLEARANCE")]
    [InlineData("PERIODIC", RecordPurpose.Periodic, null, "MEDICAL_CERTIFICATE,FIT_TO_WORK_CLEARANCE")]
    [InlineData("FIT-TO-WORK", RecordPurpose.Periodic, null, "FIT_TO_WORK_CLEARANCE")]
    [InlineData("VACCINATION", RecordPurpose.Other, "Purpose name", "VACCINATION")]
    [InlineData("DIAGNOSTIC", RecordPurpose.Other, "Purpose name", "SPECIAL_EXAM")]
    [InlineData("OTHER", RecordPurpose.Other, "Purpose name", "OTHER")]
    [InlineData("CLIENT-OWN", RecordPurpose.Other, "Purpose name", "OTHER")]
    public void AFinalizedRequest_WritesAnActiveEntryAndItsCertificates(string code, RecordPurpose purpose, string? text, string types)
    {
        var request = Request(code);

        var record = Finalize(request);

        var entry = record.Entry;
        Assert.Equal((RecordEntryStatus.Active, RecordEntrySource.MedicalRequest, purpose, text), (entry.Status, entry.Source, entry.Purpose, entry.PurposeOtherText));
        Assert.Equal((FitnessOutcome.FitToWork, request.ExamDate, Clinic, 1924, 9, "CMR-2026-000124"),
            (entry.Outcome, entry.ExamDate, entry.ClinicId, entry.MedicalRequestId, entry.ConfirmedBy, entry.RecordNumber));
        Assert.Equal(types.Split(','), record.Certificates.Select(c => Types.Single(t => t.Id == c.CertificateTypeId).Code));
        Assert.All(record.Certificates, c => Assert.Equal(
            (CertificateState.Current, request.ReleasedOn, request.ValidUntil, "MariHealth Clinic", (string?)null, entry),
            (c.State, c.IssuedOn, c.ExpiresOn, c.Issuer, c.Number, c.Entry)));
    }

    [Fact]
    public void ItsCertificates_PointAtTheRequestsDocuments()
    {
        Assert.Equal([51, 52], Finalize(Request()).Certificates.Select(c => c.MedicalRequestAttachmentId));
        Assert.Equal([51, 51], Finalize(Request(assessment: null)).Certificates.Select(c => c.MedicalRequestAttachmentId));
        Assert.All(Finalize(Request()).Certificates, c => Assert.Null(c.CrewRecordAttachmentId));
    }

    [Fact]
    public void ConditionallyCleared_KeepsTheRestriction_AndNotCleared_GivesNoCertificateAndEndsTheClearance()
    {
        var conditional = Finalize(Request(clearance: MedicalClearance.ConditionallyCleared));
        Assert.Equal((FitnessOutcome.FitWithRestrictions, "No work at heights.", 2),
            (conditional.Entry.Outcome, conditional.Entry.RestrictionSummary, conditional.Certificates.Count));

        var clearance = Certificate(FitToWork, Today.AddMonths(-5), Today.AddMonths(7));
        var refused = Finalize(Request(clearance: MedicalClearance.NotCleared), certificates: [clearance]);
        Assert.Equal((FitnessOutcome.Unfit, 0), (refused.Entry.Outcome, refused.Certificates.Count));
        Assert.Equal(CertificateState.Withdrawn, clearance.State);

        Assert.Throws<ArgumentOutOfRangeException>(() => Finalize(Request(clearance: MedicalClearance.Pending)));
    }

    [Fact]
    public void AManualEntryAboutTheSameExam_IsSuperseded_AndItsCertificatesReplaced_WhateverTheirDates()
    {
        var request = Request();
        var manual = Active(exam: request.ExamDate);
        var typedLater = Certificate(Medical, request.ReleasedOn.AddDays(3), Today.AddYears(1), entry: manual);
        var otherExam = Active(exam: request.ExamDate.AddYears(-1));

        var record = Finalize(request, [manual, otherExam], [typedLater]);

        Assert.Equal([manual], record.Superseded);
        Assert.Equal((RecordEntryStatus.Superseded, RecordEntryStatus.Active), (manual.Status, otherExam.Status));
        Assert.Equal((CertificateState.Replaced, record.Certificates[0]), (typedLater.State, typedLater.ReplacedBy));
    }

    [Fact]
    public void AManualEntryLinkedToTheRequest_IsSuperseded_EvenWithAnotherExamDate()
    {
        var linked = Active(exam: Today.AddDays(-20));
        linked.MedicalRequestId = 1924;

        Assert.Equal([linked], Finalize(Request(), [linked]).Superseded);
    }

    [Theory]
    [InlineData("VACCINATION")]
    [InlineData("DIAGNOSTIC")]
    public void AVaccinationOrATest_DoesntChangeTheMedicalStatus_UnlessNotCleared(string purpose)
    {
        var unfit = Active(FitnessOutcome.Unfit, Today.AddDays(-30));
        var sameVisit = Active(exam: Request(purpose).ExamDate);

        var visit = Finalize(Request(purpose), [unfit, sameVisit]);

        Assert.False(visit.Entry.DecidesStatus);
        Assert.Empty(visit.Superseded);
        Assert.Equal(unfit, CrewCompliance.CurrentExam([unfit, visit.Entry]));
        Assert.Null(CrewCompliance.CurrentExam([visit.Entry]));

        var refused = Finalize(Request(purpose, MedicalClearance.NotCleared), []);
        Assert.Equal(refused.Entry, CrewCompliance.CurrentExam([Active(exam: Today.AddDays(-30)), refused.Entry]));
        Assert.True(Finalize(Request("FIT-TO-WORK")).Entry.DecidesStatus);
    }

    [Fact]
    public void ARequest_NeverGetsTwoRecords()
    {
        var first = Finalize(Request());

        Assert.Throws<InvalidOperationException>(() => Finalize(Request(), [first.Entry]));
    }

    [Theory]
    [InlineData(Clinic, null, Clinic, null, true)]
    [InlineData(Clinic, null, 4, null, false)]
    [InlineData(null, "Port Clinic", null, " port clinic ", true)]
    [InlineData(null, "Port Clinic", Clinic, null, false)]
    [InlineData(null, null, null, null, false)]
    public void TheSameExam_IsTheSameDayAndClinic(int? clinicA, string? nameA, int? clinicB, string? nameB, bool expected)
    {
        var (a, b) = (Draft(clinic: clinicA), Draft(clinic: clinicB));
        (a.ExternalProvider, b.ExternalProvider) = (nameA, nameB);

        Assert.Equal(expected, RecordFiling.IsSameExam(a, b));
        b.ExamDate = Today.AddDays(-1);
        Assert.False(RecordFiling.IsSameExam(a, b));
    }
}
