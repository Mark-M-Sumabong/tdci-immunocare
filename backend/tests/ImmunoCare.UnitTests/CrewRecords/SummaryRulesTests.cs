using System.Text.Json;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>What a medical summary contains and its insights (crew-medical-records.md, E4).</summary>
public sealed class SummaryRulesTests
{
    private const string Secret = "SECRET";

    private static readonly CrewRecordAccess StatusLevel = new(false);
    private static readonly CrewRecordAccess Clinical = new(true);

    private static readonly SummarySection[] AllSections = Enum.GetValues<SummarySection>();

    private static readonly Dictionary<SummarySection, string[]> Parts = new()
    {
        [SummarySection.PersonalInfo] = ["personal"],
        [SummarySection.MedicalHistory] = ["history"],
        [SummarySection.Certificates] = ["certificates", "nextDue"],
        [SummarySection.Examinations] = ["medical", "examinations"],
        [SummarySection.FitToWork] = ["fitness", "timeline"],
        [SummarySection.Immunizations] = ["immunizations"],
        [SummarySection.Attachments] = ["attachments"],
        [SummarySection.ComplianceNotes] = ["compliance"],
        [SummarySection.Insights] = ["insights"],
    };

    private static readonly CrewRecordFacts Restricted = new(
        CrewMedicalStatus.FitWithRestrictions, false, false, Today.AddDays(200), null, Today.AddDays(60), Today.AddDays(200));

    /// <summary>A record whose every clinical value says so. The files and dates are as the store gives them: latest first.</summary>
    private static SummaryFacts Facts(CrewRecordFacts? state = null, params CrewCertificate[] certificates)
    {
        if (certificates.Length == 0)
        {
            certificates =
            [
                Certificate(Medical, Today.AddDays(-100), Today.AddDays(265), $"{Secret}-MC"),
                Certificate(FitToWork, Today.AddDays(-100), Today.AddDays(200), $"{Secret}-FW"),
                Certificate(Vaccination, Today.AddDays(-300), Today.AddDays(60), $"{Secret}-VA"),
                Certificate(DrugTest, Today.AddDays(-50), outcome: CertificateOutcome.NotAcceptable, number: $"{Secret}-DT"),
            ];
            Array.ForEach(certificates, c => c.Issuer = $"{Secret} Clinic");
        }

        RecordHistoryItemView Entry(int id, DateOnly exam, RecordEntryStatus status = RecordEntryStatus.Active) => new(
            id, $"CMR-{Secret}-{id}", RecordEntryKind.MedicalRecord, RecordEntrySource.Manual, status, RecordPurpose.Peme, null, exam, $"{Secret} Clinic", $"Dr. {Secret}",
            "LICENCE", FitnessOutcome.FitWithRestrictions, $"{Secret}: no heights", "INTERNAL", "INTERNAL", null, null, At(exam.AddDays(1)), "Ana");
        RecordExaminationView Exam(int id, DateOnly exam) => new(
            id, $"CMR-{Secret}-{id}", RecordPurpose.Peme, null, exam, $"{Secret} Clinic", FitnessOutcome.FitWithRestrictions, null,
            [new RecordTestView("Audiometry", ProcedureKind.Diagnostic, ProcedureStatus.Completed, Secret, ResultStatus.Flagged)]);
        RecordFileView File(int id, DateOnly on) => new(RecordFileSource.Record, id, $"CMR-{Secret}-1", $"{Secret} report", null, "FILENAME.pdf", "application/pdf", 10, null, At(on));

        return new SummaryFacts(
            new CrewRecordRow(Crew, "CRW-00815", "Aquino", "Alvin", "Oiler", 4, "MV Test", DeploymentStatus.Onboard, state ?? Restricted, false),
            new CrewCertificateFacts(certificates, [new ResolvedRequirement(Medical, true, true), new ResolvedRequirement(FitToWork, true, true), new ResolvedRequirement(Vaccination, false, true)], Types),
            1,
            at => DateOnly.FromDateTime(at.UtcDateTime),
            [Entry(1, Today.AddDays(-101)), Entry(2, Today.AddDays(-400)), Entry(3, Today.AddDays(-90), RecordEntryStatus.Superseded)],
            [Exam(1, Today.AddDays(-101)), Exam(2, Today.AddDays(-400))],
            [File(5, Today.AddDays(-101)), File(6, Today.AddDays(-400))]);
    }

    private static SummaryRequest Asked(params SummarySection[] sections) => new(SummaryType.Full, Today.AddYears(-1), Today, sections);

    // ---- Sections ----

    /// <summary>Every section on or off, for every type, at both levels: 4 × 511 × 2 summaries.</summary>
    [Fact]
    public void EveryTypeAndCombinationOfSections_HasItsPartsAndNoOther_AndNothingClinicalAtStatusLevel()
    {
        var facts = Facts();
        string[] always = ["version", "asOf", "type", "from", "to", "sections", "restricted", "crew"];
        foreach (var type in Enum.GetValues<SummaryType>())
        {
            for (var mask = 1; mask < 1 << AllSections.Length; mask++)
            {
                var sections = AllSections.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
                var request = new SummaryRequest(type, Today.AddYears(-1), Today, sections);

                // Even facts that hold the clinical rows give a status-level content none of them.
                var status = SummaryRules.Build(request, facts, StatusLevel, Today, generated: true).ToJson();
                Assert.DoesNotContain(Secret, status, StringComparison.Ordinal);
                Assert.DoesNotContain("problem", status, StringComparison.OrdinalIgnoreCase);
                Check(status, sections.Except(SummaryRules.ClinicalSections), sections.Intersect(SummaryRules.ClinicalSections));

                var clinical = SummaryRules.Build(request, facts, Clinical, Today, generated: true).ToJson();
                Check(clinical, sections, []);
                foreach (var never in new[] { "LICENCE", "INTERNAL", "FILENAME" })
                {
                    Assert.DoesNotContain(never, clinical, StringComparison.Ordinal);
                }
            }
        }

        void Check(string json, IEnumerable<SummarySection> shown, IEnumerable<SummarySection> restricted)
        {
            var root = JsonDocument.Parse(json).RootElement;
            Assert.Equal(always.Concat(shown.SelectMany(s => Parts[s])).Order(), root.EnumerateObject().Select(p => p.Name).Order());
            Assert.Equal(SummaryCodes.Of(shown), root.GetProperty("sections").EnumerateArray().Select(s => s.GetString()!));
            Assert.Equal(SummaryCodes.Of(restricted), root.GetProperty("restricted").EnumerateArray().Select(s => s.GetString()!));
        }
    }

    [Fact]
    public void TheClinicalContent_SaysWhatDecidesTheStatus_AndOnlyThePeriod()
    {
        var content = SummaryRules.Build(Asked(AllSections), Facts(), Clinical, Today, generated: true);

        var medical = content.Medical!;
        Assert.Equal(("CMR-SECRET-1", FitnessOutcome.FitWithRestrictions), (medical.Peme!.RecordNumber, medical.Deciding!.Outcome));
        Assert.Equal(("SECRET: no heights", "fit-with-restrictions"), (medical.Restrictions, medical.Recommendation));
        Assert.Equal(new SummaryAssessment("Audiometry", ProcedureKind.Diagnostic, Secret, ResultStatus.Flagged), Assert.Single(medical.Assessments!));

        // The older ones are outside the period, and a replaced one is never in it.
        Assert.Equal("CMR-SECRET-1", Assert.Single(content.Examinations!).RecordNumber);
        Assert.Equal("CMR-SECRET-1", Assert.Single(content.History!).RecordNumber);
        Assert.Equal(Today.AddDays(-101), Assert.Single(content.Attachments!).AddedOn);
        Assert.Equal((3, 3, "SECRET: no heights"), (content.Compliance!.Required, content.Compliance.Met, content.Compliance.Restrictions));
        Assert.Equal((Today.AddDays(200), 200, 60), (content.NextDue!.MedicalRenewal!.Date, content.NextDue.MedicalRenewal.Days, content.NextDue.Vaccine!.Days));
        Assert.Equal(("ready-with-restrictions", Today.AddDays(200)), (content.Fitness!.Readiness, content.Fitness.ValidUntil));
        Assert.Equal(["exam-done done", "results-reviewed done", "certificates-in-order done", "summary-generated done", "ready done"], content.Timeline!.Select(s => $"{s.Code} {s.State}"));
        Assert.Equal((Today.AddDays(-101), Today.AddDays(-100)), (content.Timeline![0].On, content.Timeline[1].On));

        // It survives being stored.
        Assert.Equal(content.ToJson(), SummaryContent.FromJson(content.ToJson()).ToJson());
    }

    [Fact]
    public void AStatusLevelTimeline_HasNoExaminationDates_AndAPreviewIsNotGeneratedYet()
    {
        var content = SummaryRules.Build(Asked(SummarySection.FitToWork), Facts(), StatusLevel, Today, generated: false);

        Assert.All(content.Timeline!, s => Assert.Null(s.On));
        Assert.Equal("open", content.Timeline!.Single(s => s.Code == "summary-generated").State);
    }

    [Fact]
    public void ACrewMemberWithoutARecord_HasASummaryThatSaysSo()
    {
        var facts = Facts() with { CurrentEntryId = null, History = [], Examinations = [], Files = [], Certificates = new CrewCertificateFacts([], [new ResolvedRequirement(Medical, true, true)], Types) };
        var content = SummaryRules.Build(Asked(AllSections), facts with { Crew = facts.Crew with { Facts = null } }, Clinical, Today, generated: true);

        Assert.Equal((null, null, null), (content.Medical!.Peme, content.Medical.Deciding, content.Medical.Assessments));
        Assert.Contains(content.Insights!, i => i.Code == SummaryInsights.NoRecord);
        Assert.Equal(["create-record", "obtain"], content.NextDue!.Actions.Select(a => a.Code));
        Assert.DoesNotContain(content.Timeline!, s => s is { State: "done", Code: not "summary-generated" });
    }

    // ---- Insights ----

    private static IEnumerable<string> Codes(CrewRecordAccess access, CrewRecordFacts? state = null, params CrewCertificate[] certificates) =>
        SummaryRules.Build(Asked(SummarySection.Insights), Facts(state, certificates), access, Today, generated: true).Insights!
            .Select(i => $"{i.Code} {i.Level} {string.Join(',', i.Values.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => v.Value))}".Trim());

    [Fact]
    public void Insights_TellFindings_OnlyWithClinicalAccess()
    {
        Assert.Equal(
            [
                "status-needs-attention attention fit-with-restrictions", "findings-in-period attention 1", "flagged-results attention 1", "certificates-valid info 3,4",
                "certificate-problem attention Drug & Alcohol Test", "upcoming-renewal info Vaccination / Immunization,2027-02-27,60",
            ],
            Codes(Clinical));
        Assert.Equal(
            [
                "status-needs-attention attention fit-with-restrictions", "all-certificates-valid ok 3,3", "upcoming-renewal info Vaccination / Immunization,2027-02-27,60",
            ],
            Codes(StatusLevel));
    }

    [Fact]
    public void Insights_NameWhatIsExpiredMissingOrDue()
    {
        var fit = Restricted with { MedicalStatus = CrewMedicalStatus.FitToWork };

        Assert.Equal(
            ["certificate-expired attention Fit-to-Work Clearance,2026-12-28", "certificate-missing attention Vaccination / Immunization", "certificates-valid info 1,3", "next-renewal info 2027-03-30,91"],
            Codes(StatusLevel, fit, Certificate(Medical, Today.AddDays(-300), Today.AddDays(91)), Certificate(FitToWork, Today.AddDays(-300), Today.AddDays(-1))).Order());

        // 90 days ahead is upcoming, 91 isn't, and an old certificate beside a valid one is no gap.
        Assert.Contains("upcoming-renewal info Medical Certificate,2027-03-29,90", Codes(StatusLevel, fit, Certificate(Medical, Today.AddDays(-300), Today.AddDays(90))));
        Assert.DoesNotContain(
            Codes(StatusLevel, fit, Certificate(Other, Today.AddDays(-300), Today.AddDays(-1)), Certificate(Other, Today, Today.AddDays(400))),
            i => i.StartsWith("certificate-expired", StringComparison.Ordinal));
    }

    [Fact]
    public void ASummary_WithoutFindings_SaysSoInThoseWords()
    {
        var facts = Facts();
        facts = facts with { Examinations = [facts.Examinations![0] with { Outcome = FitnessOutcome.FitToWork, Tests = [] }] };

        var insight = SummaryRules.Build(Asked(SummarySection.Insights), facts, Clinical, Today, generated: true).Insights!.Single(i => i.Level == "ok");
        Assert.Equal("No Unfit or restricted outcome in this period.", SummaryText.Of(insight));
    }

    /// <summary>A code without words would print as itself.</summary>
    [Fact]
    public void EveryInsight_ActionAndStep_HasWords()
    {
        var values = new Dictionary<string, string> { ["status"] = "unfit", ["certificate"] = "Medical Certificate", ["date"] = "2027-01-05", ["days"] = "7", ["count"] = "2", ["total"] = "3" };
        var codes = typeof(SummaryInsights).GetFields().Select(f => (string)f.GetRawConstantValue()!).Except(["ok", "info", "attention"]).ToList();
        Assert.Equal(13, codes.Count);
        Assert.All(codes, c => Assert.DoesNotContain(c, SummaryText.Of(new SummaryInsight(c, "info", values)), StringComparison.Ordinal));
        Assert.All(["renew", "obtain", "confirm", "create-record", "await-result", "review-fitness"], c => Assert.NotEqual(c, SummaryText.Of(new SummaryAction(c, "Medical Certificate", Today))));
        Assert.All(["exam-done", "results-reviewed", "certificates-in-order", "summary-generated", "ready"], c => Assert.NotEqual(c, SummaryText.Of(new SummaryStep(c, "done"))));
        Assert.All(AllSections, s => Assert.NotEqual(s.ToString(), SummaryCodes.Of(s)));
    }

    // ---- What may be asked ----

    private static (SummaryRequest? Request, IReadOnlyDictionary<string, string[]> Errors) Parse(SummaryInput input, CrewRecordAccess access, bool partial = false)
    {
        var errors = new FieldErrors();
        return (SummaryRules.Parse(input, access, Today, partial, errors), errors.ToDictionary());
    }

    [Fact]
    public void AnEmptyPreview_IsAFullSummaryOfTheLastYear_WithWhatTheUserMayRead()
    {
        var empty = new SummaryInput(null, null, null, null);

        var clinical = Parse(empty, Clinical, partial: true).Request!;
        Assert.Equal((SummaryType.Full, Today.AddYears(-1), Today), (clinical.Type, clinical.From, clinical.To));
        Assert.Equal(AllSections, clinical.Sections);
        Assert.Equal(AllSections.Except(SummaryRules.ClinicalSections), Parse(empty, StatusLevel, partial: true).Request!.Sections);

        // To generate one, everything is needed.
        Assert.Equal(["from", "sections", "to", "type"], Parse(empty, Clinical).Errors.Keys.Order());
    }

    [Fact]
    public void ALockedSectionOrType_IsRefused_NotLeftOut()
    {
        Assert.Equal(["sections"], Parse(new SummaryInput("certificates", Today, Today, ["certificates", "attachments"]), StatusLevel).Errors.Keys);
        Assert.Equal(["sections", "type"], Parse(new SummaryInput("medical-history", Today, Today, ["medical-history"]), StatusLevel).Errors.Keys.Order());
        Assert.Equal(SummaryRules.TypeLocked, Parse(new SummaryInput("medical-history", null, null, null), StatusLevel, partial: true).Errors["type"].Single());
        Assert.NotNull(Parse(new SummaryInput("medical-history", Today, Today, ["medical-history"]), Clinical).Request);
    }

    [Theory]
    [InlineData("full", "2026-12-30", "2026-12-29", "from")]
    [InlineData("full", "2026-01-01", "2026-12-30", "to")]
    [InlineData("full", "2006-12-28", "2026-12-29", "from")]
    [InlineData("full", "2006-12-29", "2026-12-29", null)]
    [InlineData("full", "0001-01-01", "0001-01-02", null)]
    [InlineData("yearly", "2026-01-01", "2026-12-29", "type")]
    public void ThePeriodAndTheType_AreChecked(string type, string from, string to, string? field)
    {
        var (request, errors) = Parse(new SummaryInput(type, DateOnly.Parse(from), DateOnly.Parse(to), ["personal-info", "certificates", "fit-to-work"]), StatusLevel);

        Assert.Equal(field is null ? [] : [field], errors.Keys);
        Assert.Equal(field is null, request is not null);
    }

    [Fact]
    public void Sections_AreKnown_OnceEach_InOrder_AndCompleteForTheType()
    {
        SummaryInput With(params string?[] sections) => new("full", Today, Today, sections);

        Assert.Equal(
            [SummarySection.PersonalInfo, SummarySection.Certificates, SummarySection.FitToWork],
            Parse(With("fit-to-work", "Certificates", "personal-info", "certificates"), StatusLevel).Request!.Sections);
        Assert.Equal("This summary type also needs: Certificates & Clearances, Fit-to-Work Status.", Parse(With("personal-info"), StatusLevel).Errors["sections"].Single());
        Assert.All(new[] { With(), With(null, "certificates"), With("everything") }, i => Assert.Equal(["sections"], Parse(i, Clinical).Errors.Keys));
        foreach (var type in Enum.GetValues<SummaryType>())
        {
            Assert.Empty(SummaryRules.Required(type).Except(SummaryRules.Defaults(type, Clinical)));
        }
    }

    // ---- Numbers and codes ----

    [Fact]
    public void Numbers_AndVerificationCodes_HaveTheirForm()
    {
        Assert.Equal("MSU-2026-000123", SummaryNumber.Format(2026, 123));
        Assert.True(SummaryNumber.IsValid("MSU-2026-000123"));
        Assert.True(SummaryNumber.Format(9999, 999_999_999_999).Length <= SummaryNumber.MaxLength);
        Assert.All(new[] { null, "", "MSU-2026-123", "CMR-2026-000123", "MSU-2026-000123\n" }, n => Assert.False(SummaryNumber.IsValid(n)));

        var codes = Enumerable.Range(0, 1000).Select(_ => VerificationCode.New()).ToList();
        Assert.Equal(1000, codes.Distinct().Count());
        Assert.All(codes, c => Assert.True(VerificationCode.IsValid(c)));
        Assert.Equal("ABCD-EFGH-1234-5678", VerificationCode.Display("ABCDEFGH12345678"));
        Assert.All(new[] { null, "", "ABCDEFGH1234567", "ABCDEFGHI2345678", "abcdefgh12345678" }, c => Assert.False(VerificationCode.IsValid(c)));
    }
}
