using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.CrewRecords;

// The hub's trends, certificate bars, renewal gap and insights (crew-medical-records.md, decision 10). Pure: the store
// reads the rows, and this works out what they said on a day, from the records' own dates.

/// <summary>An active crew member and what they need today; earlier needs aren't kept.</summary>
public sealed record TimelineCrew(int CrewId, IReadOnlyList<ResolvedRequirement> Requirements);

/// <param name="DecidedOn">The exam's day, else the issue date: an Unfit exam from that day on ends a Fit-to-Work Clearance.</param>
/// <param name="ReplacedById">The certificate that took its place, with <paramref name="ReplacedOn"/>, that one's issue date.</param>
public sealed record TimelineCertificate(
    int Id,
    int CrewId,
    int CertificateTypeId,
    DateOnly IssuedOn,
    DateOnly? ExpiresOn,
    CertificateOutcome? Outcome,
    DateOnly DecidedOn,
    CertificateState State,
    int? ReplacedById,
    DateOnly? ReplacedOn,
    string? WithdrawnReason,
    DateTimeOffset? WithdrawnAt);

/// <summary>An active examination that decides the medical status.</summary>
public sealed record TimelineExam(int Id, int CrewId, DateOnly ExamDate, DateTimeOffset ConfirmedAt, FitnessOutcome Outcome);

/// <param name="ClosedAt">Null while open.</param>
public sealed record TimelineUpdate(int CrewId, DateTimeOffset RequestedAt, DateTimeOffset? ClosedAt);

/// <summary>Every active crew member of the company, with the rows the figures come from. No drafts.</summary>
public sealed record CrewTimelineData(
    IReadOnlyList<TimelineCrew> Crew,
    IReadOnlyList<TimelineCertificate> Certificates,
    IReadOnlyList<TimelineExam> Exams,
    IReadOnlyList<TimelineUpdate> Updates,
    IReadOnlyList<CrewCertificateType> Types);

/// <summary>How many crew members, on one day. Each counts like its tile and filter.</summary>
/// <param name="Ready">With or without restrictions, as in Workforce Readiness; for the dashboard's trend.</param>
public sealed record CrewFigures(
    int WithRecord, int ValidClearances, int ExpiringSoon, int PendingUpdates, int FitToWork, int Compliant, int ActionRequired, int NonCompliant, int Ready);

/// <param name="Needed">Crew who need the type.</param>
/// <param name="Valid">Of them, crew with one that is valid, expiring ones included.</param>
public sealed record CertificateTypeFigures(CrewCertificateType Type, int Needed, int Valid);

/// <param name="AverageDays">One decimal; null without renewals.</param>
public sealed record RenewalGapFigures(decimal? AverageDays, int Renewals);

/// <summary>One crew member on one day.</summary>
/// <param name="Held">The certificates in use that day, without those whose outcome isn't acceptable.</param>
public sealed record CrewOnDay(CrewRecordFacts Facts, IReadOnlyList<HeldCertificate> Held, TimelineExam? Exam);

public sealed class CrewRecordTimeline(CrewTimelineData data, WorkingCalendar calendar)
{
    private readonly ILookup<int, TimelineCertificate> certificates = data.Certificates.ToLookup(c => c.CrewId);
    private readonly ILookup<int, TimelineExam> exams = data.Exams.ToLookup(e => e.CrewId);
    private readonly int? fitToWorkTypeId = data.Types.FirstOrDefault(t => t.Code == StandardCrewRecords.FitToWorkClearanceCode)?.Id;

    /// <summary>What the records say about one crew member on <paramref name="day"/>.</summary>
    public CrewOnDay Of(TimelineCrew crew, DateOnly day)
    {
        var held = UsableOn(crew.CrewId, day);
        var exam = exams[crew.CrewId]
            .Where(e => e.ExamDate <= day)
            .OrderByDescending(e => e.ExamDate).ThenByDescending(e => CrewCompliance.StrictnessOf(e.Outcome)).ThenByDescending(e => e.ConfirmedAt).ThenByDescending(e => e.Id)
            .FirstOrDefault();
        return new CrewOnDay(CrewCompliance.FactsOf(exam?.Outcome, held, crew.Requirements, fitToWorkTypeId), held, exam);
    }

    /// <summary>The figures as the records tell them for <paramref name="day"/>. For today they equal the tiles.</summary>
    public CrewFigures On(DateOnly day)
    {
        var (withRecord, valid, expiring, fit, ready) = (0, 0, 0, 0, 0);
        var compliance = new Dictionary<RecordCompliance, int>();
        foreach (var crew in data.Crew)
        {
            var (facts, held, exam) = Of(crew, day);
            var cleared = CrewCompliance.HasValidClearance(facts, day);
            withRecord += exam is null ? 0 : 1;
            valid += cleared ? 1 : 0;
            fit += cleared && (facts.MedicalStatus is CrewMedicalStatus.FitToWork or CrewMedicalStatus.FitWithRestrictions) ? 1 : 0;
            expiring += held.Any(c => CrewCompliance.StatusOf(c.ExpiresOn, day) == CertificateStatus.Expiring
                && crew.Requirements.Any(r => r.Applies && r.CertificateTypeId == c.CertificateTypeId)) ? 1 : 0;
            ready += CrewCompliance.ReadinessOf(facts, day) is ClearanceReadiness.ReadyForOnboarding or ClearanceReadiness.ReadyWithRestrictions ? 1 : 0;
            var result = CrewCompliance.ComplianceOf(facts, day);
            compliance[result] = compliance.GetValueOrDefault(result) + 1;
        }

        var active = data.Crew.Select(c => c.CrewId).ToHashSet();
        return new CrewFigures(
            withRecord,
            valid,
            expiring,
            data.Updates
                .Where(u => active.Contains(u.CrewId) && calendar.DateOf(u.RequestedAt) <= day && (u.ClosedAt is not { } closed || calendar.DateOf(closed) > day))
                .Select(u => u.CrewId).Distinct().Count(),
            fit,
            compliance.GetValueOrDefault(RecordCompliance.Compliant),
            compliance.GetValueOrDefault(RecordCompliance.ActionRequired),
            compliance.GetValueOrDefault(RecordCompliance.NonCompliant),
            ready);
    }

    /// <summary>Per active type, in the types' order: who needs it, and who has a valid one.</summary>
    public IReadOnlyList<CertificateTypeFigures> TypesOn(DateOnly day)
    {
        var held = data.Crew.ToDictionary(c => c.CrewId, c => UsableOn(c.CrewId, day)
            .Where(h => CrewCompliance.StatusOf(h.ExpiresOn, day) != CertificateStatus.Expired)
            .Select(h => h.CertificateTypeId)
            .ToHashSet());
        return
        [
            .. data.Types.Where(t => t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name, StringComparer.Ordinal).Select(type =>
            {
                var needing = data.Crew.Where(c => c.Requirements.Any(r => r.Applies && r.CertificateTypeId == type.Id)).ToList();
                return new CertificateTypeFigures(type, needing.Count, needing.Count(c => held[c.CrewId].Contains(type.Id)));
            }),
        ];
    }

    /// <summary>
    /// Certificates issued in the range that took the place of an earlier one: the average days between the old expiry and
    /// the new issue date. In time counts as 0. A correction (not issued later than the old one) is no renewal.
    /// </summary>
    public RenewalGapFigures RenewalGap(DateOnly from, DateOnly to)
    {
        var active = data.Crew.Select(c => c.CrewId).ToHashSet();
        var byId = data.Certificates.ToDictionary(c => c.Id);
        var gaps = data.Certificates
            .Where(old => active.Contains(old.CrewId) && old is { State: CertificateState.Replaced, ReplacedById: not null, ExpiresOn: not null })
            .Select(old => (Old: old, New: byId.GetValueOrDefault(old.ReplacedById!.Value)))
            .Where(pair => pair.New is { } renewed && renewed.IssuedOn >= from && renewed.IssuedOn <= to
                && renewed.IssuedOn > pair.Old.IssuedOn && renewed.WithdrawnReason != WithdrawalReasons.EnteredInError)
            // One renewal per new certificate, even if an older one was filed late and points at it too.
            .GroupBy(pair => pair.New!.Id, (_, pairs) => pairs.MaxBy(p => p.Old.ExpiresOn))
            .Select(pair => Math.Max(0, pair.New!.IssuedOn.DayNumber - pair.Old.ExpiresOn!.Value.DayNumber))
            .ToList();
        return new RenewalGapFigures(gaps.Count == 0 ? null : Math.Round(gaps.Average(g => (decimal)g), 1, MidpointRounding.AwayFromZero), gaps.Count);
    }

    /// <summary>The certificates in use that day, without those whose outcome isn't acceptable.</summary>
    private List<HeldCertificate> UsableOn(int crewId, DateOnly day) =>
    [
        .. certificates[crewId]
            .Where(c => c.IssuedOn <= day && c.Outcome != CertificateOutcome.NotAcceptable && !EndedBy(c, day))
            .Select(c => new HeldCertificate(c.CertificateTypeId, c.ExpiresOn)),
    ];

    private bool EndedBy(TimelineCertificate certificate, DateOnly day) => certificate.State switch
    {
        CertificateState.Current => false,
        CertificateState.Replaced => certificate.ReplacedOn is not { } on || on <= day,
        CertificateState.Withdrawn when certificate.WithdrawnReason == WithdrawalReasons.LaterUnfit => UnfitOn(certificate) <= day,
        CertificateState.Withdrawn when certificate.WithdrawnReason == WithdrawalReasons.EnteredInError => true,
        CertificateState.Withdrawn => certificate.WithdrawnAt is not { } at || calendar.DateOf(at) <= day,
        _ => true,
    };

    /// <summary>The day of the Unfit exam that ended the clearance, not the later day it was typed in.</summary>
    private DateOnly UnfitOn(TimelineCertificate clearance) =>
        exams[clearance.CrewId]
            .Where(e => e.Outcome == FitnessOutcome.Unfit && e.ExamDate >= clearance.DecidedOn)
            .Select(e => (DateOnly?)e.ExamDate)
            .Min()
        ?? (clearance.WithdrawnAt is { } at ? calendar.DateOf(at) : DateOnly.MinValue);
}

// ---- What the browser gets ----

/// <summary>
/// The end of the range against the end of the one before, from the records' own dates. Both use today's crew,
/// requirements and assignments, because earlier ones aren't kept.
/// </summary>
/// <param name="ChangePoints">The change in percentage points of all active crew, one decimal; null without crew.</param>
public sealed record CrewTrendView(int Current, int Previous, int Change, decimal? ChangePoints)
{
    public static CrewTrendView Of(int current, int previous, int crew) =>
        new(current, previous, current - previous, crew == 0 ? null : Math.Round(100m * (current - previous) / crew, 1, MidpointRounding.AwayFromZero));
}

/// <summary>A tile: today's figure, which equals the rows its filter shows, and its trend over the range.</summary>
/// <param name="Percent">Of all active crew, one decimal; null without crew.</param>
public sealed record CrewTileView(int Count, decimal? Percent, CrewTrendView Trend);

/// <param name="AverageDays">One decimal; null without renewals in the range.</param>
/// <param name="ChangeDays">Against the range before; null when either has no renewals.</param>
public sealed record RenewalGapView(decimal? AverageDays, int Renewals, decimal? PreviousAverageDays, int PreviousRenewals, decimal? ChangeDays);

/// <param name="Percent">Null when nobody needs the type: "Not required".</param>
public sealed record CertificateBarView(string TypeCode, string TypeName, int Needed, int Valid, decimal? Percent);

/// <summary>One rule-based insight; the browser has its text.</summary>
/// <param name="Code">One of <see cref="CrewInsightCodes"/>.</param>
/// <param name="Tone"><c>positive</c>, <c>info</c>, <c>warning</c> or <c>critical</c>.</param>
/// <param name="ChangePoints">Percentage points since the end of the previous range.</param>
public sealed record CrewInsightView(string Code, string Tone, int? Count = null, decimal? Percent = null, decimal? ChangePoints = null);

public static class CrewInsightCodes
{
    public const string OverallCompliance = "overall-compliance";
    public const string ExpiringSoon = "expiring-soon";
    public const string PendingUpdates = "pending-updates";
    public const string NonCompliant = "non-compliant";

    /// <summary>Only when nobody is Non-Compliant.</summary>
    public const string NoCriticalIssues = "no-critical-issues";
}

/// <summary>The hub's figures. The tiles, donut and bars are as of today; the trends and the renewal gap follow the range.</summary>
/// <param name="TargetPercent">The company's compliance target.</param>
public sealed record CrewRecordDashboardView(
    DateOnly Today,
    DateOnly From,
    DateOnly To,
    DateOnly PreviousFrom,
    DateOnly PreviousTo,
    int TotalCrew,
    CrewTileView WithRecord,
    CrewTileView ValidClearances,
    CrewTileView ExpiringSoon,
    CrewTileView PendingUpdates,
    CrewTileView FitToWork,
    RenewalGapView RenewalGap,
    CrewTileView Compliant,
    CrewTileView ActionRequired,
    CrewTileView NonCompliant,
    int TargetPercent,
    IReadOnlyList<CertificateBarView> Certificates,
    IReadOnlyList<CrewInsightView> Insights);

public static class CrewRecordDashboard
{
    /// <summary>The longest range, both days included.</summary>
    public const int MaxDays = 366;

    /// <summary>The range to compare; null with field errors. Without days, the last 30.</summary>
    public static DashboardRange? Range(DateOnly? from, DateOnly? to, DateOnly today, FieldErrors errors)
    {
        if (to > today)
        {
            errors.Add("to", "The end date can't be in the future.");
            return null;
        }

        if (DashboardRange.Create(from, to, today, errors) is not { } range)
        {
            return null;
        }

        if (range.Days > MaxDays)
        {
            errors.Add("from", $"Choose a period of at most {MaxDays} days.");
            return null;
        }

        return range;
    }

    /// <param name="counts">Today's figures, counted with the filters the tiles open.</param>
    public static CrewRecordDashboardView Build(CrewRecordCounts counts, CrewRecordTimeline timeline, DashboardRange range, DateOnly today)
    {
        var (end, before) = (timeline.On(range.To), timeline.On(range.Previous.To));
        CrewTileView Tile(int count, Func<CrewFigures, int> figure) =>
            new(count, Percent(count, counts.Crew), CrewTrendView.Of(figure(end), figure(before), counts.Crew));
        var compliant = Tile(counts.Compliant, f => f.Compliant);
        var (gap, gapBefore) = (timeline.RenewalGap(range.From, range.To), timeline.RenewalGap(range.Previous.From, range.Previous.To));
        return new CrewRecordDashboardView(
            today,
            range.From,
            range.To,
            range.Previous.From,
            range.Previous.To,
            counts.Crew,
            Tile(counts.WithRecord, f => f.WithRecord),
            Tile(counts.ValidClearances, f => f.ValidClearances),
            Tile(counts.ExpiringSoon, f => f.ExpiringSoon),
            Tile(counts.PendingUpdates, f => f.PendingUpdates),
            Tile(counts.FitToWork, f => f.FitToWork),
            new RenewalGapView(gap.AverageDays, gap.Renewals, gapBefore.AverageDays, gapBefore.Renewals, gap.AverageDays - gapBefore.AverageDays),
            compliant,
            Tile(counts.ActionRequired, f => f.ActionRequired),
            Tile(counts.NonCompliant, f => f.NonCompliant),
            counts.TargetPercent,
            [.. timeline.TypesOn(today).Select(t => new CertificateBarView(t.Type.Code, t.Type.Name, t.Needed, t.Valid, Percent(t.Valid, t.Needed)))],
            Insights(counts, compliant));
    }

    /// <summary>Fixed rules over the tiles' own figures; none without crew.</summary>
    private static List<CrewInsightView> Insights(CrewRecordCounts counts, CrewTileView compliant)
    {
        if (compliant.Percent is not { } percent)
        {
            return [];
        }

        var insights = new List<CrewInsightView>
        {
            new(CrewInsightCodes.OverallCompliance, percent >= counts.TargetPercent ? "positive" : "warning", Percent: percent, ChangePoints: compliant.Trend.ChangePoints),
        };
        if (counts.NonCompliant > 0)
        {
            insights.Add(new CrewInsightView(CrewInsightCodes.NonCompliant, "critical", counts.NonCompliant));
        }

        if (counts.ExpiringSoon > 0)
        {
            insights.Add(new CrewInsightView(CrewInsightCodes.ExpiringSoon, "warning", counts.ExpiringSoon));
        }

        if (counts.PendingUpdates > 0)
        {
            insights.Add(new CrewInsightView(CrewInsightCodes.PendingUpdates, "info", counts.PendingUpdates));
        }

        if (counts.NonCompliant == 0)
        {
            insights.Add(new CrewInsightView(CrewInsightCodes.NoCriticalIssues, "positive"));
        }

        return insights;
    }

    private static decimal? Percent(int count, int of) => of == 0 ? null : Math.Round(100m * count / of, 1, MidpointRounding.AwayFromZero);
}
