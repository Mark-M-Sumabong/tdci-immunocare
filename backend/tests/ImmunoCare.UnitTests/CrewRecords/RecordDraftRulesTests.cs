using System.Globalization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>What each step of the medical record wizard accepts, and what a draft becomes (crew-medical-records.md, C1).</summary>
public sealed class RecordDraftRulesTests
{
    private static RecordDraftState State(
        MedicalRecordEntry? draft = null, CrewCertificate[]? certificates = null, CrewCertificate[]? current = null, MedicalRecordEntry? from = null,
        CrewCertificateWithdrawal[]? withdrawals = null, MedicalRecordEntry[]? entries = null) => new()
        {
            Draft = draft ?? Draft(),
            Crew = new DraftCrew(Crew, "CRW-1", "Test", "Crew", "Cook", true, null),
            Base = from,
            Certificates = [.. certificates ?? []],
            Files = [],
            Withdrawals = [.. withdrawals ?? []],
            Entries = entries ?? (from is null ? [] : [from]),
            Current = current ?? [],
            EarlierVersions = from is null ? new HashSet<int>() : new HashSet<int> { from.Id },
            EarlierFiles = [],
            Types = Types,
            DocumentTypes = [],
            Requirements = [],
            ClearanceRule = _ => new ValidityRuleFacts(null, 12, 24),
        };

    private static Dictionary<string, string[]> Errors(Action<FieldErrors> act)
    {
        var errors = new FieldErrors();
        act(errors);
        return errors.IsEmpty ? [] : errors.ToDictionary().ToDictionary(e => e.Key, e => e.Value);
    }

    // ---- Step 1 ----

    [Theory]
    [InlineData(null, null, "coverage,purpose")]
    [InlineData("Peme", "Other", "coverageOtherText")]
    [InlineData("Other", "Vaccination", "purposeOtherText")]
    [InlineData("0", "Vaccination", "purpose")]
    [InlineData("Peme", "Everything", "coverage")]
    [InlineData("peme", "vaccination", "")]
    public void TheCrewStep_NeedsPurposeAndCoverage(string? purpose, string? coverage, string fields)
    {
        var draft = new MedicalRecordEntry { ClientId = Client, CrewMemberId = Crew, Kind = RecordEntryKind.MedicalRecord };
        var values = new RecordDraftValues { Purpose = purpose, Coverage = coverage is null ? null : [coverage] };

        var errors = Errors(e => RecordDraftRules.ApplyCrewStep(draft, values, complete: true, e));

        Assert.Equal(fields, string.Join(',', errors.Keys.Order()));
        Assert.Equal(fields.Length == 0 ? RecordPurpose.Peme : null, draft.Purpose);
    }

    [Fact]
    public void TheCrewStep_DropsTextsThatNoLongerApply_AndSavesAnUnfinishedDraft()
    {
        var draft = Draft();
        (draft.Coverage, draft.NoIncidentsDeclared) = ([RecordCoverage.HospitalizationIncident], true);

        Assert.Empty(Errors(e => RecordDraftRules.ApplyCrewStep(
            draft, new RecordDraftValues { Purpose = "Peme", PurposeOtherText = "old", Coverage = ["Vaccination", "Certificates", "Vaccination"], CoverageOtherText = "old" }, true, e)));
        Assert.Equal((null, null, false), (draft.PurposeOtherText, draft.CoverageOtherText, draft.NoIncidentsDeclared));
        Assert.Equal([RecordCoverage.Certificates, RecordCoverage.Vaccination], draft.Coverage);

        Assert.Empty(Errors(e => RecordDraftRules.ApplyCrewStep(draft, new RecordDraftValues { Purpose = "Other" }, false, e)));
        Assert.Equal([RecordDraftSteps.Crew], RecordDraftRules.UnfinishedSteps(draft));
    }

    // ---- Step 2 ----

    [Fact]
    public void TheDetailsStep_NamesEveryMissingOrWrongField()
    {
        var draft = Draft(outcome: null);
        Dictionary<string, string[]> Check(RecordDraftValues values, bool clinicOffered = true, bool complete = true) =>
            Errors(e => RecordDraftRules.ApplyDetailsStep(draft, values, null, false, clinicOffered, Today, complete, e));
        var good = new RecordDraftValues { ExamDate = Today, ClinicId = Clinic, Outcome = "FitToWork" };

        Assert.Equal(["clinicId", "examDate", "outcome"], Check(new RecordDraftValues()).Keys.Order());
        Assert.Equal([RecordDraftRules.InFuture], Check(good with { ExamDate = Today.AddDays(1) })["examDate"]);
        Assert.Equal([RecordDraftRules.UnknownChoice], Check(good, clinicOffered: false)["clinicId"]);
        Assert.Equal([RecordDraftRules.OneProvider], Check(good with { ExternalProvider = "Elsewhere" })["externalProvider"]);
        Assert.Equal([RecordDraftRules.RestrictionRequired], Check(good with { Outcome = "FitWithRestrictions" })["restrictionSummary"]);
        Assert.Equal([RecordDraftRules.RestrictionNotApplicable], Check(good with { RestrictionSummary = "None" })["restrictionSummary"]);
        Assert.Equal([RecordDraftRules.NameForLicense], Check(good with { PhysicianLicense = "123" })["physicianName"]);
        Assert.Equal([RecordDraftRules.TooLong(MedicalRecordEntry.NotesMaxLength)], Check(good with { Notes = new string('x', MedicalRecordEntry.NotesMaxLength + 1) })["notes"]);
        Assert.Null(draft.Outcome);

        Assert.Empty(Check(new RecordDraftValues(), complete: false));
        Assert.Equal([RecordDraftSteps.Details], RecordDraftRules.UnfinishedSteps(draft).Where(s => s == RecordDraftSteps.Details));
        Assert.Empty(Check(good));
        Assert.Equal((Today, Clinic, FitnessOutcome.FitToWork), (draft.ExamDate, draft.ClinicId, draft.Outcome));
    }

    [Fact]
    public void ALinkedRequest_FillsItsFieldsIn_WhateverIsSent()
    {
        var draft = Draft();
        var request = new LinkedRequestFacts(1924, "MR-1", Today.AddDays(-9), 5, "MariHealth", FitnessOutcome.FitWithRestrictions, "No heights.", DecidesStatus: false);
        var sent = new RecordDraftValues { MedicalRequestId = 1924, ExamDate = Today, ExternalProvider = "Elsewhere", Outcome = "Unfit", PhysicianName = "Dr. Test" };

        Assert.Empty(Errors(e => RecordDraftRules.ApplyDetailsStep(draft, sent, request, false, false, Today, true, e)));
        Assert.Equal((1924, Today.AddDays(-9), 5, null, FitnessOutcome.FitWithRestrictions, "No heights.", false, "Dr. Test"),
            (draft.MedicalRequestId, draft.ExamDate, draft.ClinicId, draft.ExternalProvider, draft.Outcome, draft.RestrictionSummary, draft.DecidesStatus, draft.PhysicianName));

        // Unlinking hands the fields back, and the outcome decides the status again.
        Assert.Empty(Errors(e => RecordDraftRules.ApplyDetailsStep(draft, new RecordDraftValues { ExamDate = Today, ClinicId = 5, Outcome = "Unfit" }, null, false, true, Today, true, e)));
        Assert.Equal((null, true, FitnessOutcome.Unfit), (draft.MedicalRequestId, draft.DecidesStatus, draft.Outcome));
    }

    // ---- Certificates ----

    private static RecordCertificateInput Form(
        string? type = StandardCrewRecords.MedicalCertificateCode, string? issuer = "Clinic", string? issued = "2026-12-01", string? expires = null, string? outcome = null, string? replaces = null) =>
        new(null, null, type, issuer, null, issued, expires, outcome, replaces);

    [Theory]
    [InlineData("typeCode", "NOPE", "Clinic", "2026-12-01", null, null)]
    [InlineData("issuer", "MEDICAL_CERTIFICATE", " ", "2026-12-01", null, null)]
    [InlineData("issuedOn", "MEDICAL_CERTIFICATE", "Clinic", "01/12/2026", null, null)]
    [InlineData("issuedOn", "MEDICAL_CERTIFICATE", "Clinic", "2026-12-30", null, null)]
    [InlineData("expiresOn", "MEDICAL_CERTIFICATE", "Clinic", "2026-12-01", "2026-11-30", null)]
    [InlineData("expiresOn", "MEDICAL_CERTIFICATE", "Clinic", "2026-12-01", "soon", null)]
    [InlineData("outcome", "DRUG_ALCOHOL_TEST", "Clinic", "2026-12-01", null, null)]
    [InlineData("outcome", "DRUG_ALCOHOL_TEST", "Clinic", "2026-12-01", null, "Maybe")]
    public void TheCertificateForm_RefusesWhatIsWrong(string field, string type, string issuer, string issued, string? expires, string? outcome)
    {
        var certificate = new CrewCertificate { ClientId = Client, CrewMemberId = Crew };

        var errors = Errors(e => RecordDraftRules.ApplyCertificate(State(), certificate, false, Form(type, issuer, issued, expires, outcome), Today, e));

        Assert.Equal([field], errors.Keys);
        Assert.Equal(0, certificate.CertificateTypeId);
    }

    [Fact]
    public void AnExpiryDate_ComesFromTheRule_AndALaterOneIsLeftToTheValidation()
    {
        var certificate = new CrewCertificate { ClientId = Client, CrewMemberId = Crew };
        Assert.Empty(Errors(e => RecordDraftRules.ApplyCertificate(State(), certificate, false, Form(outcome: "Acceptable"), Today, e)));
        Assert.Equal((new DateOnly(2027, 12, 1), null), (certificate.ExpiresOn, certificate.Outcome));

        Assert.Empty(Errors(e => RecordDraftRules.ApplyCertificate(State(), certificate, true, Form(expires: "2036-12-01"), Today, e)));
        var draft = Draft();
        var result = RecordDraftRules.Validate(State(draft, [certificate]), Today);
        Assert.Contains(result.Checks, c => c is { Rule: RecordRules.Validity, Level: CheckLevel.Fail });
    }

    [Theory]
    [InlineData("2026-12-01", "2028-12-01", "valid")] // The latest the rule allows.
    [InlineData("2026-12-01", "2028-12-02", "problem")]
    [InlineData("2026-12-01", "2026-11-30", "problem")]
    [InlineData("2026-12-01", null, "problem")]
    [InlineData("2026-12-30", "2027-12-30", "problem")]
    [InlineData("2025-12-01", "2026-12-01", "expired")]
    public void ADraftCertificatesBadge_AgreesWithTheValidation(string issued, string? expires, string status)
    {
        var certificate = DraftCertificate(Medical);
        certificate.IssuedOn = DateOnly.Parse(issued, CultureInfo.InvariantCulture);
        certificate.ExpiresOn = expires is null ? null : DateOnly.Parse(expires, CultureInfo.InvariantCulture);
        var state = State(Draft(), [certificate]);

        Assert.Equal(status, Assert.Single(RecordDraftRules.ViewOf(state, Today).Certificates).Status);
        Assert.Equal(status == "problem", RecordDraftRules.Validate(state, Today).Checks.Any(c =>
            c is { Rule: RecordRules.Dates or RecordRules.Validity, Level: CheckLevel.Fail }));
    }

    [Fact]
    public void ACertificate_ReplacesOneInUse_OfItsType_OnlyOnce()
    {
        var held = Certificate(Medical, Today.AddYears(-1), Today.AddDays(5), entry: Active(exam: Today.AddYears(-1)));
        var other = Certificate(Vaccination, Today.AddYears(-1), entry: held.Entry);
        var draft = Draft();
        var state = State(draft, current: [held, other], from: held.Entry);
        string[] Replace(string id)
        {
            var errors = Errors(e => RecordDraftRules.ApplyCertificate(state, DraftCertificate(Medical), false, Form(replaces: id), Today, e));
            return errors.GetValueOrDefault(RecordDraftFields.ReplacesCertificateId) ?? [];
        }

        Assert.Equal([RecordDraftRules.NotInUse], Replace("999999"));
        Assert.Equal([RecordDraftRules.NotInUse], Replace("x"));
        Assert.Equal([RecordDraftRules.OtherType], Replace(other.Id.ToString()));
        Assert.Empty(Replace(held.Id.ToString()));

        var planned = DraftCertificate(Medical, entry: draft);
        planned.ReplacesCertificateId = held.Id;
        state.Certificates.Add(planned);
        Assert.Equal([RecordDraftRules.AlreadyReplaced], Replace(held.Id.ToString()));
    }

    [Fact]
    public void OnlyAnUpdate_Withdraws()
    {
        var held = Certificate(Medical, Today.AddYears(-1), Today.AddDays(5), entry: Active(exam: Today.AddYears(-1)));
        var values = new RecordDraftValues { Withdrawals = [new CertificateWithdrawalInput(held.Id, WithdrawalReasons.RevokedByIssuer)] };

        Assert.Equal([RecordDraftFields.Withdrawals], Errors(e => RecordDraftRules.CheckCertificatesStep(State(current: [held]), values, true, e)).Keys);
        Assert.Empty(Errors(e => Assert.Equal(
            [(held.Id, WithdrawalReasons.RevokedByIssuer)], RecordDraftRules.CheckCertificatesStep(State(current: [held], from: held.Entry), values, true, e))));
    }

    // ---- Validation and creating ----

    [Fact]
    public void AnUnfinishedStep_BlocksCreating()
    {
        var draft = Draft(outcome: null);

        var result = RecordDraftRules.Validate(State(draft), Today);

        Assert.False(result.CanCreate);
        Assert.Contains(result.Checks, c => c.Message == "step-unfinished" && c.Params["step"] == RecordDraftSteps.Details);
        Assert.DoesNotContain(result.Checks, c => c is { Rule: RecordRules.Completeness, Level: CheckLevel.Pass });
    }

    [Fact]
    public void AnUpdate_KeepsWhatItDoesntTouch_AndCanCorrectTheIssueDateBackwards()
    {
        var earlier = Active(exam: Today.AddDays(-10));
        var wrong = Certificate(Medical, Today.AddDays(-1), Today.AddYears(1), entry: earlier);
        var revoked = Certificate(Vaccination, Today.AddDays(-5), entry: earlier);
        var kept = Certificate(FitToWork, Today.AddDays(-10), Today.AddYears(1), entry: earlier);
        var draft = Draft(exam: Today.AddDays(-10));
        draft.SupersedesEntryId = earlier.Id;
        var corrected = DraftCertificate(Medical, Today.AddDays(-10), Today.AddMonths(11), entry: draft);
        corrected.ReplacesCertificateId = wrong.Id;
        var state = State(draft, [corrected], [wrong, revoked, kept], earlier,
            [new CrewCertificateWithdrawal { ClientId = Client, CrewMemberId = Crew, EntryId = draft.Id, CertificateId = revoked.Id, Reason = WithdrawalReasons.EnteredInError }]);

        var after = RecordDraftRules.FactsAfterCreating(state, 7, At(Today));

        Assert.Equal((RecordEntryStatus.Superseded, RecordEntryStatus.Active, earlier.Id), (earlier.Status, draft.Status, draft.SupersedesEntryId));
        Assert.Equal([CertificateState.Current, CertificateState.Replaced, CertificateState.Withdrawn, CertificateState.Current],
            new[] { corrected, wrong, revoked, kept }.Select(c => c.State));
        Assert.Equal(CrewMedicalStatus.FitToWork, after.MedicalStatus);
    }

    [Fact]
    public void ARequestThatHasARecord_IsFound_UnlessItIsTheOneBeingUpdated()
    {
        var record = Active();
        record.MedicalRequestId = 5;

        Assert.Equal(new ExistingRecord(record.Id, record.RecordNumber!), RecordDraftRules.RecordOfRequest(State(entries: [record]), 5));
        Assert.Null(RecordDraftRules.RecordOfRequest(State(entries: [record]), null));
        Assert.Null(RecordDraftRules.RecordOfRequest(State(entries: [record], from: record), 5));
    }

    /// <summary>The request's purpose must not tell that the record was about an illness.</summary>
    [Theory]
    [InlineData(RecordPurpose.Peme, "PEME")]
    [InlineData(RecordPurpose.Periodic, "PERIODIC")]
    [InlineData(RecordPurpose.Renewal, "PERIODIC")]
    [InlineData(RecordPurpose.PostIllness, "PERIODIC")]
    [InlineData(RecordPurpose.Other, "PERIODIC")]
    [InlineData(null, "PERIODIC")]
    public void ARenewal_IsAPeme_OnlyForAPeme(RecordPurpose? purpose, string code) => Assert.Equal(code, RenewalRules.PurposeCode(purpose));
}
