using System.Globalization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// What a medical summary contains and its insights (crew-medical-records.md, E4). All pure.

/// <summary>A checked question.</summary>
public sealed record SummaryRequest(SummaryType Type, DateOnly From, DateOnly To, IReadOnlyList<SummarySection> Sections);

/// <summary>The record as it is now.</summary>
/// <param name="CurrentEntryId">The examination that decides the medical status.</param>
/// <param name="History">This and the next two are null without clinical access: they aren't even read.</param>
/// <param name="DateOf">The company's date of an instant.</param>
public sealed record SummaryFacts(
    CrewRecordRow Crew,
    CrewCertificateFacts Certificates,
    int? CurrentEntryId,
    Func<DateTimeOffset, DateOnly> DateOf,
    IReadOnlyList<RecordHistoryItemView>? History = null,
    IReadOnlyList<RecordExaminationView>? Examinations = null,
    IReadOnlyList<RecordFileView>? Files = null);

public static class SummaryRules
{
    /// <summary>Upcoming renewals are named this many days ahead.</summary>
    public const int RenewalDays = 90;

    public const int MaxYears = 20;

    public const string ChooseType = "Choose a summary type.";
    public const string TypeLocked = "This summary needs access to clinical information.";

    public static readonly IReadOnlyList<SummarySection> ClinicalSections =
        [SummarySection.MedicalHistory, SummarySection.Examinations, SummarySection.Attachments];

    public static bool IsLocked(SummarySection section, CrewRecordAccess access) => !access.Clinical && ClinicalSections.Contains(section);

    /// <summary>What a type can't do without.</summary>
    public static IReadOnlyList<SummarySection> Required(SummaryType type) => type switch
    {
        SummaryType.Full => [SummarySection.PersonalInfo, SummarySection.Certificates, SummarySection.FitToWork],
        SummaryType.DeploymentReadiness => [SummarySection.Certificates, SummarySection.FitToWork],
        SummaryType.Certificates => [SummarySection.Certificates],
        _ => [SummarySection.MedicalHistory],
    };

    /// <summary>What the form starts with.</summary>
    public static IReadOnlyList<SummarySection> Defaults(SummaryType type, CrewRecordAccess access)
    {
        SummarySection[] sections = type switch
        {
            SummaryType.Full => Enum.GetValues<SummarySection>(),
            SummaryType.DeploymentReadiness =>
            [
                SummarySection.PersonalInfo, SummarySection.Certificates, SummarySection.FitToWork, SummarySection.Immunizations,
                SummarySection.ComplianceNotes, SummarySection.Insights,
            ],
            SummaryType.Certificates =>
                [SummarySection.PersonalInfo, SummarySection.Certificates, SummarySection.Immunizations, SummarySection.ComplianceNotes, SummarySection.Insights],
            _ =>
            [
                SummarySection.PersonalInfo, SummarySection.MedicalHistory, SummarySection.Examinations, SummarySection.FitToWork, SummarySection.Attachments,
                SummarySection.Insights,
            ],
        };
        return [.. sections.Where(s => !IsLocked(s, access)).Order()];
    }

    public static bool IsAvailable(SummaryType type, CrewRecordAccess access) => !Required(type).Any(s => IsLocked(s, access));

    /// <param name="partial">For the preview: what is left out gets its default.</param>
    /// <returns>Null with field errors.</returns>
    public static SummaryRequest? Parse(SummaryInput input, CrewRecordAccess access, DateOnly today, bool partial, FieldErrors errors)
    {
        SummaryType? type = partial && string.IsNullOrWhiteSpace(input.Type) ? SummaryType.Full : null;
        if (type is null)
        {
            type = CrewRecordListQuery.Known(input.Type, SummaryFields.Type, SummaryCodes.Types, errors);
            if (type is null && !errors.Has(SummaryFields.Type))
            {
                errors.Add(SummaryFields.Type, ChooseType);
            }
        }

        if (type is { } chosen && !IsAvailable(chosen, access))
        {
            errors.Add(SummaryFields.Type, TypeLocked);
        }

        var (from, to) = partial && input is { From: null, To: null } ? (today.AddYears(-1), today) : (input.From, input.To);
        if (from is null)
        {
            errors.Add(SummaryFields.From, "Choose the first day of the period.");
        }

        if (to is null)
        {
            errors.Add(SummaryFields.To, "Choose the last day of the period.");
        }
        else if (to > today)
        {
            errors.Add(SummaryFields.To, "Choose today or an earlier date.");
        }

        if (from > to)
        {
            errors.Add(SummaryFields.From, "The first day must not be after the last day.");
        }
        else if (to is { Year: > MaxYears } last && from < last.AddYears(-MaxYears))
        {
            errors.Add(SummaryFields.From, $"The period can't be longer than {MaxYears} years.");
        }

        var sections = partial && input.Sections is null && type is { } withDefaults
            ? Defaults(withDefaults, access)
            : Sections(input.Sections, type, access, errors);
        return errors.IsEmpty ? new SummaryRequest(type!.Value, from!.Value, to!.Value, sections) : null;
    }

    /// <summary>The sections by their codes, once each and in their order.</summary>
    public static IReadOnlyList<SummarySection> Sections(IReadOnlyList<string?>? codes, SummaryType? type, CrewRecordAccess access, FieldErrors errors)
    {
        if (codes is null or { Count: 0 })
        {
            errors.Add(SummaryFields.Sections, "Choose at least one section.");
            return [];
        }

        var known = codes.Select(c => c is not null && SummaryCodes.Sections.TryGetValue(c.Trim(), out var section) ? section : (SummarySection?)null).ToList();
        if (known.Contains(null))
        {
            errors.Add(SummaryFields.Sections, $"Use one of: {string.Join(", ", SummaryCodes.Sections.Keys)}.");
            return [];
        }

        var sections = known.Select(s => s!.Value).Distinct().Order().ToList();
        if (sections.Exists(s => IsLocked(s, access)))
        {
            errors.Add(SummaryFields.Sections, "A chosen section needs access to clinical information.");
        }
        else if (type is { } of && IsAvailable(of, access) && Required(of).Except(sections).ToList() is { Count: > 0 } missing)
        {
            errors.Add(SummaryFields.Sections, $"This summary type also needs: {string.Join(", ", missing.Select(SummaryText.Of))}.");
        }

        return sections;
    }

    // ---- The content ----

    /// <param name="generated">False for the preview.</param>
    public static SummaryContent Build(SummaryRequest request, SummaryFacts facts, CrewRecordAccess access, DateOnly today, bool generated)
    {
        var has = request.Sections.Where(s => !IsLocked(s, access)).ToHashSet();
        var crew = CrewRecordRowView.Of(facts.Crew, today);
        var state = facts.Crew.Facts ?? CrewRecordRowView.NoFacts;
        var certificates = CertificateLineView.For(
                CrewCompliance.Lines(facts.Certificates.Certificates, facts.Certificates.Requirements, today), facts.Certificates.Types, access)
            .Select(CertificateOf).ToList();
        var immunizations = certificates.Where(IsVaccination).ToList();
        var deciding = access.Clinical ? facts.Examinations?.FirstOrDefault(e => e.EntryId == facts.CurrentEntryId) : null;
        var restrictions = access.Clinical ? facts.History?.FirstOrDefault(h => h.EntryId == facts.CurrentEntryId)?.RestrictionSummary : null;
        bool InPeriod(DateOnly on) => on >= request.From && on <= request.To;
        var examinations = access.Clinical ? facts.Examinations?.Where(e => InPeriod(e.ExamDate)).ToList() : null;

        return new SummaryContent(
            SummaryContent.CurrentVersion,
            today,
            SummaryCodes.Of(request.Type),
            request.From,
            request.To,
            SummaryCodes.Of(has),
            SummaryCodes.Of(request.Sections.Where(s => IsLocked(s, access))),
            new SummaryCrew(crew.CrewId, crew.EmployeeNumber, crew.Name),
            has.Contains(SummarySection.PersonalInfo)
                ? new SummaryPersonal(crew.Rank, crew.Vessel?.Name, crew.Vessel?.Assignment ?? CrewAssignments.None)
                : null,
            has.Contains(SummarySection.FitToWork)
                ? new SummaryFitness(crew.MedicalStatus, crew.Readiness, ReadinessReasons.Of(state, today), state.ClearanceValidUntil)
                : null,
            has.Contains(SummarySection.Certificates) ? certificates : null,
            has.Contains(SummarySection.Immunizations) ? immunizations : null,
            has.Contains(SummarySection.ComplianceNotes)
                ? new SummaryCompliance(
                    crew.Compliance, NeededTypes(certificates).Count(), NeededTypes(certificates).Count(t => t.Any(IsHeld)), crew.NextExpiry, restrictions)
                : null,
            has.Contains(SummarySection.Certificates) ? NextDue(state, certificates, today) : null,
            has.Contains(SummarySection.Insights) ? Insights(state, certificates, examinations, today) : null,
            has.Contains(SummarySection.FitToWork) ? Timeline(state, crew.Readiness, facts, deciding, today, generated) : null,
            has.Contains(SummarySection.Examinations) ? Medical(state, examinations ?? [], deciding, restrictions) : null,
            has.Contains(SummarySection.Examinations) ? [.. (examinations ?? []).Select(ExamOf)] : null,
            has.Contains(SummarySection.MedicalHistory)
                ?
                [
                    .. (facts.History ?? [])
                        .Where(h => h.Status == RecordEntryStatus.Active)
                        .Select(h => new SummaryHistoryEntry(
                            h.RecordNumber, h.Kind, h.Purpose, h.PurposeOtherText, h.ExamDate ?? facts.DateOf(h.CreatedAt), h.Provider, h.PhysicianName, h.Outcome,
                            h.RestrictionSummary))
                        .Where(h => InPeriod(h.On)),
                ]
                : null,
            has.Contains(SummarySection.Attachments)
                ?
                [
                    .. (facts.Files ?? [])
                        .Select(f => new SummaryAttachment(f.DocumentTypeName, f.RecordNumber, facts.DateOf(f.UploadedAt)))
                        .Where(f => InPeriod(f.AddedOn)),
                ]
                : null);
    }

    /// <summary>Counted for the live preview: usable today, required or not.</summary>
    public static int ValidCertificates(CrewCertificateFacts facts, DateOnly today) =>
        CrewCompliance.Lines(facts.Certificates, facts.Requirements, today).Count(l => l.Status is CertificateStatus.Valid or CertificateStatus.Expiring);

    /// <summary>
    /// The insights, by fixed rules. Without clinical access a finding is only told as far as the medical status tells it;
    /// what the examinations in the period say needs <paramref name="examinations"/>.
    /// </summary>
    public static IReadOnlyList<SummaryInsight> Insights(
        CrewRecordFacts state, IReadOnlyList<SummaryCertificate> certificates, IReadOnlyList<RecordExaminationView>? examinations, DateOnly today)
    {
        var insights = new List<SummaryInsight>();
        void Add(string code, string level, params (string Key, string Value)[] values) =>
            insights.Add(new SummaryInsight(code, level, values.ToDictionary(v => v.Key, v => v.Value, StringComparer.Ordinal)));

        switch (state.MedicalStatus)
        {
            case CrewMedicalStatus.NoRecord:
                Add(SummaryInsights.NoRecord, SummaryInsights.Attention);
                break;
            case not CrewMedicalStatus.FitToWork:
                Add(SummaryInsights.StatusNeedsAttention, SummaryInsights.Attention, ("status", CrewRecordCodes.Of(state.MedicalStatus)));
                break;
        }

        if (examinations is not null)
        {
            var findings = examinations.Count(e => e.Outcome is FitnessOutcome.Unfit or FitnessOutcome.FitWithRestrictions);
            var flagged = examinations.Sum(e => e.Tests.Count(t => t.Result == ResultStatus.Flagged));
            if (examinations.Count == 0)
            {
                Add(SummaryInsights.NoExamInPeriod, SummaryInsights.Info);
            }
            else if (findings > 0)
            {
                Add(SummaryInsights.FindingsInPeriod, SummaryInsights.Attention, ("count", Whole(findings)));
            }
            else
            {
                Add(SummaryInsights.NoFindingsInPeriod, SummaryInsights.Ok);
            }

            if (flagged > 0)
            {
                Add(SummaryInsights.FlaggedResults, SummaryInsights.Attention, ("count", Whole(flagged)));
            }
        }

        // A type counts once: an old certificate beside a valid one of the same type isn't a gap.
        var types = certificates.GroupBy(c => c.TypeCode).Where(t => t.Any(c => c.Required || c.IssuedOn is not null)).ToList();
        var valid = types.Count(t => t.Any(IsHeld));
        if (valid > 0)
        {
            Add(valid == types.Count ? SummaryInsights.AllCertificatesValid : SummaryInsights.CertificatesValid,
                valid == types.Count ? SummaryInsights.Ok : SummaryInsights.Info,
                ("count", Whole(valid)), ("total", Whole(types.Count)));
        }

        foreach (var type in types.Where(t => !t.Any(IsHeld)))
        {
            var last = type.First();
            if (last.HasProblem)
            {
                Add(SummaryInsights.CertificateProblem, SummaryInsights.Attention, ("certificate", last.TypeName));
            }
            else if (last is { ExpiresOn: { } expired, IssuedOn: not null })
            {
                Add(SummaryInsights.CertificateExpired, SummaryInsights.Attention, ("certificate", last.TypeName), ("date", RecordChangeRules.Iso(expired)!));
            }
            else
            {
                Add(SummaryInsights.CertificateMissing, SummaryInsights.Attention, ("certificate", last.TypeName));
            }
        }

        var renewals = types.Select(t => LastsLongest(t)).Where(c => c?.ExpiresOn is { } on && on <= today.AddDays(RenewalDays)).OrderBy(c => c!.ExpiresOn).ToList();
        foreach (var renewal in renewals)
        {
            Add(SummaryInsights.UpcomingRenewal,
                renewal!.Status == CrewRecordCodes.Of(CertificateStatus.Expiring) ? SummaryInsights.Attention : SummaryInsights.Info,
                ("certificate", renewal.TypeName), ("date", RecordChangeRules.Iso(renewal.ExpiresOn)!), ("days", Whole(Days(renewal.ExpiresOn!.Value, today))));
        }

        if (renewals.Count == 0 && types.Select(t => LastsLongest(t)?.ExpiresOn).Min() is { } next)
        {
            Add(SummaryInsights.NextRenewal, SummaryInsights.Info, ("date", RecordChangeRules.Iso(next)!), ("days", Whole(Days(next, today))));
        }

        return insights;
    }

    private static SummaryNextDue NextDue(CrewRecordFacts state, IReadOnlyList<SummaryCertificate> certificates, DateOnly today)
    {
        SummaryDue? Due(params string[] codes) =>
            codes.Select(code => LastsLongest(certificates.Where(c => c.TypeCode == code))?.ExpiresOn).Min() is { } on ? new SummaryDue(on, Days(on, today)) : null;

        var actions = new List<SummaryAction>();
        switch (state.MedicalStatus)
        {
            case CrewMedicalStatus.NoRecord:
                actions.Add(new SummaryAction("create-record"));
                break;
            case CrewMedicalStatus.PendingUpdate:
                actions.Add(new SummaryAction("await-result"));
                break;
            case CrewMedicalStatus.Unfit:
                actions.Add(new SummaryAction("review-fitness"));
                break;
        }

        foreach (var type in certificates.Where(c => c.Required || c.ToBeConfirmed).GroupBy(c => c.TypeCode))
        {
            var (first, held) = (type.First(), LastsLongest(type));
            if (held is null)
            {
                actions.Add(
                    first.ToBeConfirmed ? new SummaryAction("confirm", first.TypeName)
                    : first is { HasProblem: false, ExpiresOn: { } expired } ? new SummaryAction("renew", first.TypeName, expired)
                    : new SummaryAction("obtain", first.TypeName));
            }
            else if (held.Status == CrewRecordCodes.Of(CertificateStatus.Expiring))
            {
                actions.Add(new SummaryAction("renew", held.TypeName, held.ExpiresOn));
            }
        }

        return new SummaryNextDue(
            Due(StandardCrewRecords.MedicalCertificateCode, StandardCrewRecords.FitToWorkClearanceCode), Due(StandardCrewRecords.VaccinationCode), actions);
    }

    private static IReadOnlyList<SummaryStep> Timeline(
        CrewRecordFacts state, string readiness, SummaryFacts facts, RecordExaminationView? deciding, DateOnly today, bool generated)
    {
        static SummaryStep Step(string code, bool done, DateOnly? on = null) => new(code, done ? "done" : "open", done ? on : null);
        var reviewed = deciding is null ? null : facts.History?.FirstOrDefault(h => h.EntryId == deciding.EntryId)?.CreatedAt;
        return
        [
            Step("exam-done", state.MedicalStatus != CrewMedicalStatus.NoRecord, deciding?.ExamDate),
            Step(
                "results-reviewed",
                state.MedicalStatus is not (CrewMedicalStatus.NoRecord or CrewMedicalStatus.PendingUpdate),
                reviewed is { } at ? facts.DateOf(at) : null),
            Step("certificates-in-order", !state.CriticalMissing && !(state.CriticalExpiry < today)),
            Step("summary-generated", generated, today),
            Step("ready", readiness is "ready-for-onboarding" or "ready-with-restrictions"),
        ];
    }

    private static SummaryMedical Medical(
        CrewRecordFacts state, IReadOnlyList<RecordExaminationView> inPeriod, RecordExaminationView? deciding, string? restrictions) => new(
            // The latest one; of two on the same day the stricter, as for the medical status.
            inPeriod.Where(e => e.Purpose == RecordPurpose.Peme)
                .OrderByDescending(e => e.ExamDate).ThenByDescending(e => CrewCompliance.StrictnessOf(e.Outcome))
                .FirstOrDefault() is { } peme ? OutcomeOf(peme) : null,
            deciding is null ? null : OutcomeOf(deciding),
            deciding is { Tests.Count: > 0 } ? [.. deciding.Tests.Select(AssessmentOf)] : null,
            restrictions,
            CrewRecordCodes.Of(state.MedicalStatus));

    private static SummaryOutcome OutcomeOf(RecordExaminationView exam) => new(exam.RecordNumber, exam.ExamDate, exam.Outcome);

    private static SummaryAssessment AssessmentOf(RecordTestView test) => new(test.Name, test.Kind, test.ResultName, test.Result);

    private static SummaryExam ExamOf(RecordExaminationView exam) =>
        new(exam.RecordNumber, exam.Purpose, exam.PurposeOtherText, exam.ExamDate, exam.Provider, exam.Outcome, [.. exam.Tests.Select(AssessmentOf)]);

    private static SummaryCertificate CertificateOf(CertificateLineView line) => new(
        line.TypeCode, line.TypeName, line.Status, line.IssuedOn, line.ExpiresOn, line.Required, line.Critical, line.ToBeConfirmed,
        line.Clinical?.Issuer, line.Clinical?.Number, line.Clinical?.HasProblem ?? false);

    private static bool IsVaccination(SummaryCertificate certificate) => certificate.TypeCode == StandardCrewRecords.VaccinationCode;

    private static bool IsHeld(SummaryCertificate certificate) =>
        certificate.Status == CrewRecordCodes.Of(CertificateStatus.Valid) || certificate.Status == CrewRecordCodes.Of(CertificateStatus.Expiring);

    private static IEnumerable<IGrouping<string, SummaryCertificate>> NeededTypes(IEnumerable<SummaryCertificate> certificates) =>
        certificates.Where(c => c.Required).GroupBy(c => c.TypeCode);

    private static SummaryCertificate? LastsLongest(IEnumerable<SummaryCertificate> ofType) => ofType.Where(IsHeld).MaxBy(c => c.ExpiresOn ?? DateOnly.MaxValue);

    private static int Days(DateOnly date, DateOnly today) => date.DayNumber - today.DayNumber;

    private static string Whole(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The insights' codes; their values are in <see cref="SummaryInsight.Values"/>.</summary>
public static class SummaryInsights
{
    public const string Ok = "ok";
    public const string Info = "info";
    public const string Attention = "attention";

    public const string NoRecord = "no-record";
    public const string StatusNeedsAttention = "status-needs-attention";

    // Clinical: these tell what examinations in the period found.
    public const string NoExamInPeriod = "no-exam-in-period";
    public const string NoFindingsInPeriod = "no-findings-in-period";
    public const string FindingsInPeriod = "findings-in-period";
    public const string FlaggedResults = "flagged-results";
    public const string CertificateProblem = "certificate-problem";

    public const string AllCertificatesValid = "all-certificates-valid";
    public const string CertificatesValid = "certificates-valid";
    public const string CertificateExpired = "certificate-expired";
    public const string CertificateMissing = "certificate-missing";
    public const string UpcomingRenewal = "upcoming-renewal";
    public const string NextRenewal = "next-renewal";
}
