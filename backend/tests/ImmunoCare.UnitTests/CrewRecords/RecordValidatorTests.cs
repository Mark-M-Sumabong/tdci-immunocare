using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>Every validation rule (crew-medical-records.md, decision 7).</summary>
public sealed class RecordValidatorTests
{
    private static readonly RecordFileFacts Pdf = new("application/pdf", 1000, "aa");

    private static RecordValidationInput Input(
        MedicalRecordEntry? entry = null,
        CrewCertificate[]? certificates = null,
        RecordFileFacts[]? files = null,
        RecordCrewFacts? crew = null,
        CrewCertificate[]? current = null,
        int[]? corrected = null,
        MedicalRecordEntry[]? entries = null,
        ResolvedRequirement[]? requirements = null) => new(
            Today, entry ?? Draft(), certificates ?? [], files ?? [], crew ?? new RecordCrewFacts(true, true, 3, 3), current ?? [],
            (corrected ?? []).ToHashSet(), entries ?? [], Types, ClearanceValidity.Fallback, requirements ?? []);

    private static string[] Findings(RecordValidationInput input) =>
        [.. RecordValidator.Validate(input).Checks.Where(c => c.Level != CheckLevel.Pass).Select(c => $"{c.Level}:{c.Rule}.{c.Message}")];

    [Fact]
    public void ACleanRecord_PassesEveryRule()
    {
        var result = RecordValidator.Validate(Input(
            certificates: [DraftCertificate(Medical, Today, Today.AddYears(1), "A-1"), DraftCertificate(FitToWork, Today, Today.AddYears(1), "A-2")],
            files: [Pdf]));

        Assert.Equal(RecordRules.All, result.Checks.Select(c => c.Rule));
        Assert.All(result.Checks, c => Assert.Equal((CheckLevel.Pass, RecordCheck.Ok), (c.Level, c.Message)));
        Assert.Equal((CheckLevel.Pass, true, 100), (result.Level, result.CanCreate, result.Completeness));
    }

    [Fact]
    public void Files_MustBeAnAcceptedType_NotTooLarge_AndNotTwice()
    {
        Assert.Equal(["Fail:file-format.type"], Findings(Input(files: [Pdf with { ContentType = "image/heic" }])));
        Assert.Equal(["Fail:file-format.size"], Findings(Input(files: [Pdf with { SizeBytes = AttachmentRules.MaxFileBytes + 1 }])));
        Assert.Empty(Findings(Input(files: [Pdf with { SizeBytes = AttachmentRules.MaxFileBytes }])));
        Assert.Equal(["Fail:duplicate.file"], Findings(Input(files: [Pdf, Pdf with { ContentType = "image/png" }])));
    }

    [Theory]
    [InlineData(1, 100, "Fail:dates.issued-in-future")]
    [InlineData(-10, null, "Fail:dates.expiry-missing")]
    [InlineData(-10, -11, "Fail:dates.expiry-before-issue")]
    [InlineData(-10, -1, "Warn:dates.expired")]
    [InlineData(-10, 0, null)]
    public void CertificateDates(int issued, int? expires, string? expected) => Assert.Equal(
        expected is null ? [] : new[] { expected },
        Findings(Input(certificates: [DraftCertificate(Medical, Today.AddDays(issued), expires is { } days ? Today.AddDays(days) : null)])));

    [Fact]
    public void TheExamDate_CantBeInTheFuture()
    {
        Assert.Equal(["Fail:dates.exam-in-future"], Findings(Input(Draft(exam: Today.AddDays(1)))));
        Assert.Empty(Findings(Input(Draft(exam: Today))));
    }

    [Fact]
    public void Validity_AllowsTheMaximum_AndNotADayMore()
    {
        var max = Today.AddMonths(24);

        Assert.Empty(Findings(Input(certificates: [DraftCertificate(Medical, Today, max)])));
        var result = RecordValidator.Validate(Input(certificates: [DraftCertificate(Medical, Today, max.AddDays(1))]));
        var check = Assert.Single(result.Checks, c => c.Level == CheckLevel.Fail);
        Assert.Equal((RecordRules.Validity, "too-long", "2028-12-29", "MEDICAL_CERTIFICATE"), (check.Rule, check.Message, check.Params["latest"], check.Params["type"]));
        Assert.False(result.CanCreate);
        // A type without a rule has no maximum, and needs no expiry.
        Assert.Empty(Findings(Input(certificates: [DraftCertificate(Other, Today, Today.AddYears(10)), DraftCertificate(Vaccination)])));
    }

    [Fact]
    public void Validity_ComesFromTheClearanceRules()
    {
        var medical = Types.Single(t => t.Id == Medical);

        Assert.Equal((Today.AddMonths(6), Today.AddMonths(9)),
            (CertificateValidity.DefaultUntil(medical, Today, new ValidityRuleFacts(1, 6, 9)), CertificateValidity.MaxUntil(medical, Today, new ValidityRuleFacts(1, 6, 9))));
        Assert.Null(CertificateValidity.DefaultUntil(Types.Single(t => t.Id == Vaccination), Today, ClearanceValidity.Fallback));
        Assert.Equal(["PEME", "PERIODIC", null], new RecordPurpose?[] { RecordPurpose.Peme, RecordPurpose.Periodic, RecordPurpose.Renewal }.Select(CertificateValidity.RequestPurposeCode));
    }

    [Fact]
    public void Duplicates_AreTheSameTypeAndNumberWithOverlappingValidity()
    {
        var current = Certificate(Medical, Today.AddMonths(-6), Today.AddMonths(6), "ab-1");
        CrewCertificate New(string? number, int type = Medical, int from = 0) => DraftCertificate(type, Today.AddDays(from), Today.AddYears(1), number);

        Assert.Equal(["Fail:duplicate.certificate"], Findings(Input(certificates: [New(" AB-1 ")], current: [current])));
        Assert.Equal(["Warn:duplicate.certificate-unnumbered"], Findings(Input(certificates: [New(null)], current: [current])));
        Assert.Empty(Findings(Input(certificates: [New("AB-2")], current: [current])));
        Assert.Empty(Findings(Input(certificates: [New("AB-1", FitToWork)], current: [current])));
        // Replacing it on purpose, or a certificate that ended before the new one starts, isn't a duplicate.
        Assert.Empty(Findings(Input(certificates: [New("AB-1")], current: [current], corrected: [current.Id])));
        Assert.Empty(Findings(Input(certificates: [New("AB-1")], current: [Certificate(Medical, Today.AddYears(-1), Today.AddDays(-1), "AB-1")])));
        // Also twice on the same draft.
        Assert.Equal(["Fail:duplicate.certificate"], Findings(Input(certificates: [New("AB-1"), New("AB-1")])));
    }

    [Fact]
    public void AnUnfitOutcome_ConflictsWithAValidClearance_OfTheSameRecord()
    {
        var unfit = Draft(FitnessOutcome.Unfit);

        Assert.Equal(["Fail:conflict.unfit-with-clearance"], Findings(Input(unfit, [DraftCertificate(FitToWork, Today, Today.AddYears(1))])));
        Assert.Equal(["Warn:dates.expired"], Findings(Input(unfit, [DraftCertificate(FitToWork, Today.AddYears(-1), Today.AddDays(-1))])));
        Assert.Empty(Findings(Input(unfit, [DraftCertificate(Medical, Today, Today.AddYears(1))])));
    }

    [Fact]
    public void ANewerRecordWithAnotherOutcome_IsAWarning()
    {
        var old = Draft(exam: Today.AddDays(-30));

        Assert.Equal(["Warn:conflict.newer-outcome"], Findings(Input(old, entries: [Active(FitnessOutcome.Unfit, Today.AddDays(-5))])));
        Assert.Empty(Findings(Input(old, entries: [Active(FitnessOutcome.FitToWork, Today.AddDays(-5))])));
    }

    [Fact]
    public void TheSameExam_Fails_AnotherClinicWarns_AndAnUpdateDoesNeither()
    {
        var recorded = Active();
        var check = Assert.Single(RecordValidator.Validate(Input(entries: [recorded])).Checks, c => c.Level == CheckLevel.Fail);
        Assert.Equal((RecordRules.SameExam, "recorded", recorded.RecordNumber), (check.Rule, check.Message, check.Params["record"]));

        Assert.Equal(["Warn:same-exam.same-day"], Findings(Input(entries: [Active(clinic: 4)])));

        var update = Draft();
        update.SupersedesEntryId = recorded.Id;
        Assert.Empty(Findings(Input(update, entries: [recorded])));
    }

    [Fact]
    public void TheCrewMember_MustBeActiveInTheCompany_AndAMovedAssignmentWarns()
    {
        Assert.Equal(["Fail:crew-match.not-found"], Findings(Input(crew: new RecordCrewFacts(false, false, null, null))));
        Assert.Equal(["Fail:crew-match.inactive"], Findings(Input(crew: new RecordCrewFacts(true, false, null, null))));
        Assert.Equal(["Warn:crew-match.assignment-changed"], Findings(Input(crew: new RecordCrewFacts(true, true, 3, null))));
    }

    [Fact]
    public void Completeness_NeedsSomethingForEachChosenItem()
    {
        var entry = Draft();
        entry.Coverage = [RecordCoverage.MedicalHistoryExam, RecordCoverage.LaboratoryTests, RecordCoverage.HospitalizationIncident, RecordCoverage.TreatmentFollowUp];

        var result = RecordValidator.Validate(Input(entry, files: [Pdf with { DocumentTypeCode = "LABORATORY_RESULTS" }]));
        Assert.Equal(50, result.Completeness);
        Assert.Equal(["TreatmentFollowUp", "HospitalizationIncident"],
            result.Checks.Where(c => c is { Rule: RecordRules.Completeness, Level: CheckLevel.Fail }).Select(c => c.Params["coverage"]));

        entry.NoIncidentsDeclared = true;
        result = RecordValidator.Validate(Input(entry, files:
            [Pdf with { DocumentTypeCode = "LABORATORY_RESULTS" }, Pdf with { Sha256 = "bb", DocumentTypeCode = "OTHER", Coverage = RecordCoverage.TreatmentFollowUp }]));
        Assert.Equal((100, true), (result.Completeness, result.CanCreate));
    }

    [Fact]
    public void ARequiredCertificate_StillMissing_IsOnlyAWarning()
    {
        ResolvedRequirement[] needed = [new(Medical, true, true), new(Vaccination, false, Applies: false)];

        Assert.Equal(["Warn:completeness.required-missing"], Findings(Input(requirements: needed)));
        Assert.Empty(Findings(Input(requirements: needed, current: [Certificate(Medical, expires: Today.AddDays(90))])));
        Assert.Empty(Findings(Input(requirements: needed, certificates: [DraftCertificate(Medical, Today, Today.AddDays(90))])));
    }

    [Fact]
    public void FilingCertificatesOnly_HasNoExamRules()
    {
        var filing = Draft(null, kind: RecordEntryKind.CertificateFiling);

        Assert.Empty(Findings(Input(filing, [DraftCertificate(Vaccination)], entries: [Active(FitnessOutcome.Unfit)])));
    }
}
