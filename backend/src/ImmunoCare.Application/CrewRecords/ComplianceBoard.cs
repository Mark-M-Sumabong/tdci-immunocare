using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// The Compliance Report's figures (crew-medical-records.md, H1 and H7). Pure: tiles, categories, bars, vessels, the at-risk
// list, insights and files all read the same evaluated crew, so none can count differently from another.

// ---- What is asked ----

/// <summary>The report's filters as they arrive, and as a review or a share keeps them. Everything is optional.</summary>
/// <param name="Vessel">A vessel's id, or <c>none</c> for crew without one.</param>
/// <param name="CertificateType">A type's code: crew who need it. Also limits the bars and the at-risk list to it.</param>
/// <param name="Clinic">The clinic of the current examination.</param>
/// <param name="Category"><c>compliant</c>, <c>expiring-soon</c>, <c>action-required</c> or <c>non-compliant</c>.</param>
public sealed record ComplianceScope(
    DateOnly? From = null, DateOnly? To = null, string? Vessel = null, string? CertificateType = null, int? Clinic = null, string? Category = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static ComplianceScope Stored(string json) =>
        JsonSerializer.Deserialize<ComplianceScope>(json, Json) ?? throw new InvalidOperationException("A stored scope can't be read.");
}

/// <summary>Checked filters.</summary>
/// <param name="NoVessel">Crew without a current assignment.</param>
public sealed record ComplianceFilter(
    DashboardRange Range, int? VesselId = null, bool NoVessel = false, string? TypeCode = null, int? ClinicId = null, ComplianceCategory? Category = null)
{
    public const string WithoutVessel = "none";

    private static readonly IReadOnlyDictionary<string, ComplianceCategory> Categories =
        Enum.GetValues<ComplianceCategory>().ToDictionary(CrewRecordCodes.Of, c => c, StringComparer.OrdinalIgnoreCase);

    /// <summary>The filter when the scope is valid, else null with the field errors.</summary>
    public static ComplianceFilter? Create(ComplianceScope scope, DateOnly today, FieldErrors errors)
    {
        var range = CrewRecordDashboard.Range(scope.From, scope.To, today, errors);
        var category = CrewRecordListQuery.Known(scope.Category, "category", Categories, errors);
        var type = string.IsNullOrWhiteSpace(scope.CertificateType) ? null : scope.CertificateType.Trim().ToUpperInvariant();
        if (type?.Length > CrewCertificateType.CodeMaxLength)
        {
            errors.Add("certificateType", "This certificate type isn't known.");
        }

        var vessel = scope.Vessel?.Trim();
        var (none, id) = (string.Equals(vessel, WithoutVessel, StringComparison.OrdinalIgnoreCase), 0);
        if (!string.IsNullOrEmpty(vessel) && !none && !(int.TryParse(vessel, NumberStyles.None, CultureInfo.InvariantCulture, out id) && id > 0))
        {
            errors.Add("vessel", "Use a vessel's id, or none.");
        }

        return errors.IsEmpty && range is not null ? new ComplianceFilter(range, id > 0 ? id : null, none, type, scope.Clinic, category) : null;
    }

    /// <summary>The same filters, tidied, for storing. The period only when somebody chose one.</summary>
    public ComplianceScope Tidy(ComplianceScope asked) => new(
        asked.From, asked.To, NoVessel ? WithoutVessel : VesselId?.ToString(CultureInfo.InvariantCulture), TypeCode, ClinicId,
        Category is { } category ? CrewRecordCodes.Of(category) : null);

    public bool Matches(CompliancePerson person) =>
        (VesselId is null || person.Row.VesselId == VesselId)
        && (!NoVessel || person.Row.VesselId is null)
        && (ClinicId is null || person.ClinicId == ClinicId)
        && (Category is null || person.Category == Category)
        && (TypeCode is null || person.Certificates.Any(c => c.Type.Code == TypeCode));

    /// <summary>"filters vessel, category", or nothing. Never a value.</summary>
    public string Names()
    {
        List<string> used = [];
        foreach (var (isUsed, name) in new[]
        {
            (VesselId is not null || NoVessel, "vessel"), (TypeCode is not null, "certificate"), (ClinicId is not null, "clinic"), (Category is not null, "category"),
        })
        {
            if (isUsed)
            {
                used.Add(name);
            }
        }

        return used.Count == 0 ? "" : $", filters {string.Join(", ", used)}";
    }
}

// ---- What is read ----

/// <summary>What the report needs beside the hub's rows and timeline.</summary>
/// <param name="ClinicOfExam">The clinic by examination id; an external provider has none.</param>
/// <param name="OpenRequests">Crew with a medical request that is submitted and not finished.</param>
public sealed record ComplianceExtras(IReadOnlyDictionary<int, int> ClinicOfExam, IReadOnlySet<int> OpenRequests, int TargetPercent);

// ---- One crew member ----

/// <param name="Type">A certificate type this crew member needs.</param>
/// <param name="ExpiresOn">Of the one that lasts longest; null when missing, or without an expiry.</param>
public sealed record RequiredCertificate(CrewCertificateType Type, bool Critical, CertificateStatus Status, DateOnly? ExpiresOn)
{
    /// <summary>Expired, or expiring within 30 days. A missing one has no date, so it isn't on the list.</summary>
    public bool IsAtRisk => Status is CertificateStatus.Expired or CertificateStatus.Expiring;
}

public sealed class CompliancePerson
{
    public CompliancePerson(CrewRecordRow row, TimelineCrew needs, CrewOnDay now, ComplianceExtras extras, IReadOnlyDictionary<int, CrewCertificateType> types, DateOnly today)
    {
        Row = row;
        Needs = needs;
        Name = $"{row.FamilyName.Trim()}, {row.GivenName.Trim()}";
        Facts = now.Facts;
        Category = CrewCompliance.CategoryOf(now.Facts, today);
        ClinicId = now.Exam is { } exam && extras.ClinicOfExam.TryGetValue(exam.Id, out var clinic) ? clinic : null;
        RequestOpen = extras.OpenRequests.Contains(row.CrewId);
        Certificates =
        [
            .. needs.Requirements.Where(r => r.Applies && types.ContainsKey(r.CertificateTypeId)).Select(r =>
            {
                var best = CrewCompliance.Best(now.Held, r.CertificateTypeId);
                return new RequiredCertificate(
                    types[r.CertificateTypeId], r.IsCritical, best is { } held ? CrewCompliance.StatusOf(held.ExpiresOn, today) : CertificateStatus.Missing, best?.ExpiresOn);
            }).OrderBy(c => c.Type.SortOrder),
        ];
    }

    public CrewRecordRow Row { get; }

    public TimelineCrew Needs { get; }

    public string Name { get; }

    public CrewRecordFacts Facts { get; }

    public ComplianceCategory Category { get; }

    public int? ClinicId { get; }

    public bool RequestOpen { get; }

    /// <summary>Those they need, met or not.</summary>
    public IReadOnlyList<RequiredCertificate> Certificates { get; }

    public int Valid => Certificates.Count(c => c.Status is CertificateStatus.Valid or CertificateStatus.Expiring);
}

// ---- What the browser gets ----

/// <param name="Percent">Of the crew shown, one decimal.</param>
public sealed record ComplianceCategoryView(string Category, int Count, decimal? Percent);

/// <param name="Id">Null for crew without a vessel.</param>
/// <param name="Percent">The compliant share, one decimal.</param>
public sealed record ComplianceVesselView(int? Id, string? Name, int Total, int Compliant, int ExpiringSoon, int ActionRequired, int NonCompliant, decimal? Percent);

/// <summary>One rule-based insight or recommendation; the browser has its text.</summary>
/// <param name="Code">One of <see cref="ComplianceInsightCodes"/>.</param>
/// <param name="Tone"><c>positive</c>, <c>info</c>, <c>warning</c> or <c>critical</c>.</param>
public sealed record ComplianceInsightView(string Code, string Tone, int? Count = null, decimal? Percent = null, decimal? ChangePoints = null, string? Vessel = null);

public static class ComplianceInsightCodes
{
    public const string Overall = "overall-compliance";
    public const string Expiring = "expiring-soon";
    public const string LowestVessel = "lowest-vessel";

    public const string RenewExpiring = "renew-expiring";
    public const string ResolveNonCompliant = "resolve-non-compliant";

    /// <summary>Crew on the at-risk list whose medical request is already open.</summary>
    public const string CoordinateClinics = "coordinate-clinics";
}

/// <summary>The report. Everything is as of today; the trends and the renewal gap follow the range.</summary>
/// <param name="NeedsAction">Action Required and Non-Compliant together.</param>
/// <param name="Categories">The four, exclusive: they add up to <paramref name="TotalCrew"/>.</param>
/// <param name="VesselTotal">The sum of <paramref name="Vessels"/>.</param>
public sealed record ComplianceReportView(
    DateOnly Today,
    DateOnly From,
    DateOnly To,
    DateOnly PreviousFrom,
    DateOnly PreviousTo,
    int TotalCrew,
    int TargetPercent,
    CrewTileView Compliant,
    CrewTileView ValidClearances,
    CrewTileView ExpiringSoon,
    CrewTileView NeedsAction,
    CrewTileView PendingUpdates,
    RenewalGapView RenewalGap,
    IReadOnlyList<ComplianceCategoryView> Categories,
    IReadOnlyList<CertificateBarView> Certificates,
    IReadOnlyList<ComplianceVesselView> Vessels,
    ComplianceVesselView VesselTotal,
    IReadOnlyList<ComplianceInsightView> Insights,
    IReadOnlyList<ComplianceInsightView> Recommendations);

/// <param name="DaysLeft">Negative once expired.</param>
/// <param name="RequestOpen">A medical request of theirs is already open.</param>
public sealed record AtRiskRowView(
    int CrewId, string EmployeeNumber, string Name, string? Vessel, string TypeCode, string TypeName, bool Critical, DateOnly ExpiresOn, int DaysLeft, bool RequestOpen);

public sealed record AtRiskListView(IReadOnlyList<AtRiskRowView> Items, int Total, int Page, int PageSize);

public sealed record ComplianceCertificateView(string TypeCode, string TypeName, bool Critical, string Status, DateOnly? ExpiresOn);

/// <summary>One crew member. Status level only, for everyone.</summary>
/// <param name="Percent">The required certificates in place, as a share; null when none is required.</param>
public sealed record CrewComplianceView(
    int CrewId,
    string EmployeeNumber,
    string Name,
    string Rank,
    CrewVesselView? Vessel,
    string MedicalStatus,
    string Readiness,
    string Category,
    int Valid,
    int Required,
    decimal? Percent,
    DateOnly? NextExpiry,
    DateOnly? NextReviewOn,
    bool RequestOpen,
    IReadOnlyList<ComplianceCertificateView> Certificates);

public sealed record ComplianceFilterOptionsView(
    IReadOnlyList<NamedReference> Vessels, IReadOnlyList<CertificateTypeOption> CertificateTypes, IReadOnlyList<NamedReference> Clinics);

// ---- The board ----

/// <summary>The company's active crew, worked out once for a day.</summary>
public sealed class ComplianceBoard
{
    private readonly CrewTimelineData data;
    private readonly WorkingCalendar calendar;
    private readonly DateOnly today;
    private readonly int targetPercent;

    public ComplianceBoard(IReadOnlyList<CrewRecordRow> rows, CrewTimelineData data, ComplianceExtras extras, WorkingCalendar calendar, DateOnly today)
    {
        (this.data, this.calendar, this.today, targetPercent) = (data, calendar, today, extras.TargetPercent);
        var timeline = new CrewRecordTimeline(data, calendar);
        var types = data.Types.Where(t => t.IsActive).ToDictionary(t => t.Id);
        var needs = data.Crew.ToDictionary(c => c.CrewId);
        // The rows and the timeline are two reads: somebody added in between waits for the next one.
        People = [.. rows.Where(r => needs.ContainsKey(r.CrewId)).Select(r => new CompliancePerson(r, needs[r.CrewId], timeline.Of(needs[r.CrewId], today), extras, types, today))];
    }

    public IReadOnlyList<CompliancePerson> People { get; }

    public IReadOnlyList<CompliancePerson> Matching(ComplianceFilter filter) => [.. People.Where(filter.Matches)];

    public ComplianceReportView Report(ComplianceFilter filter)
    {
        var people = Matching(filter);
        // The same crew on every day, so a trend never mixes in people the filters leave out.
        var timeline = new CrewRecordTimeline(data with { Crew = [.. people.Select(p => p.Needs)] }, calendar);
        var range = filter.Range;
        var (now, end, before) = (timeline.On(today), timeline.On(range.To), timeline.On(range.Previous.To));
        CrewTileView Tile(Func<CrewFigures, int> figure) => TileOf(figure(now), figure(end), figure(before), people.Count);
        int Acting(DateOnly day) => people.Count(p => CrewCompliance.CategoryOf(timeline.Of(p.Needs, day).Facts, day) is ComplianceCategory.ActionRequired or ComplianceCategory.NonCompliant);

        var compliant = Tile(f => f.Compliant);
        var (gap, gapBefore) = (timeline.RenewalGap(range.From, range.To), timeline.RenewalGap(range.Previous.From, range.Previous.To));
        var vessels = people.GroupBy(p => p.Row.VesselId)
            .Select(g => Vessel(g.Key, g.Key is null ? null : g.First().Row.VesselName, [.. g]))
            .OrderBy(v => v.Id is null).ThenBy(v => v.Name, StringComparer.OrdinalIgnoreCase).ThenBy(v => v.Id)
            .ToList();
        var expiring = Tile(f => f.ExpiringSoon);
        return new ComplianceReportView(
            today, range.From, range.To, range.Previous.From, range.Previous.To, people.Count, targetPercent,
            compliant,
            Tile(f => f.ValidClearances),
            expiring,
            TileOf(Acting(today), Acting(range.To), Acting(range.Previous.To), people.Count),
            Tile(f => f.PendingUpdates),
            new RenewalGapView(gap.AverageDays, gap.Renewals, gapBefore.AverageDays, gapBefore.Renewals, gap.AverageDays - gapBefore.AverageDays),
            [.. Enum.GetValues<ComplianceCategory>().Select(c => (Category: c, Count: people.Count(p => p.Category == c)))
                .Select(c => new ComplianceCategoryView(CrewRecordCodes.Of(c.Category), c.Count, Percent(c.Count, people.Count)))],
            [.. timeline.TypesOn(today).Where(t => filter.TypeCode is null || t.Type.Code == filter.TypeCode)
                .Select(t => new CertificateBarView(t.Type.Code, t.Type.Name, t.Needed, t.Valid, Percent(t.Valid, t.Needed)))],
            vessels,
            Vessel(null, null, people),
            Insights(people.Count, compliant, expiring.Count, vessels),
            Recommendations(people));
    }

    /// <summary>Expired first, then the soonest. One row per required certificate.</summary>
    public IReadOnlyList<AtRiskRowView> AtRisk(ComplianceFilter filter) =>
    [
        .. Matching(filter)
            .SelectMany(p => p.Certificates.Where(c => c.IsAtRisk && (filter.TypeCode is null || c.Type.Code == filter.TypeCode)).Select(c => new AtRiskRowView(
                p.Row.CrewId, p.Row.EmployeeNumber, p.Name, p.Row.VesselName, c.Type.Code, c.Type.Name, c.Critical, c.ExpiresOn!.Value,
                c.ExpiresOn.Value.DayNumber - today.DayNumber, p.RequestOpen)))
            .OrderBy(r => r.ExpiresOn).ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase).ThenBy(r => r.CrewId).ThenBy(r => r.TypeCode, StringComparer.Ordinal),
    ];

    /// <summary>Null for somebody who isn't active crew of the company.</summary>
    public CrewComplianceView? Crew(int crewId)
    {
        if (People.FirstOrDefault(p => p.Row.CrewId == crewId) is not { } person)
        {
            return null;
        }

        var row = person.Row;
        return new CrewComplianceView(
            row.CrewId, row.EmployeeNumber, person.Name, row.Rank,
            row.VesselId is { } id ? new CrewVesselView(id, row.VesselName ?? "", CrewAssignments.Of(row.Assignment)) : null,
            CrewRecordCodes.Of(person.Facts.MedicalStatus),
            CrewRecordCodes.Of(CrewCompliance.ReadinessOf(person.Facts, today)),
            CrewRecordCodes.Of(person.Category),
            person.Valid, person.Certificates.Count, Percent(person.Valid, person.Certificates.Count),
            person.Facts.NextExpiry, row.NextReviewOn, person.RequestOpen,
            [.. person.Certificates.Select(c => new ComplianceCertificateView(c.Type.Code, c.Type.Name, c.Critical, CrewRecordCodes.Of(c.Status), c.ExpiresOn))]);
    }

    private static ComplianceVesselView Vessel(int? id, string? name, IReadOnlyList<CompliancePerson> people)
    {
        int Count(ComplianceCategory category) => people.Count(p => p.Category == category);
        var compliant = Count(ComplianceCategory.Compliant);
        return new ComplianceVesselView(
            id, name, people.Count, compliant, Count(ComplianceCategory.ExpiringSoon), Count(ComplianceCategory.ActionRequired), Count(ComplianceCategory.NonCompliant),
            Percent(compliant, people.Count));
    }

    /// <summary>H7. None reads anything clinical.</summary>
    private List<ComplianceInsightView> Insights(int crew, CrewTileView compliant, int expiring, IReadOnlyList<ComplianceVesselView> vessels)
    {
        if (compliant.Percent is not { } percent)
        {
            return [];
        }

        var insights = new List<ComplianceInsightView>
        {
            new(ComplianceInsightCodes.Overall, percent >= targetPercent ? "positive" : "warning", crew, percent, compliant.Trend.ChangePoints),
        };
        if (expiring > 0)
        {
            insights.Add(new ComplianceInsightView(ComplianceInsightCodes.Expiring, "warning", expiring));
        }

        // One vessel has nothing to be lower than, and a fleet that is all compliant has no lowest.
        var named = vessels.Where(v => v.Id is not null).ToList();
        if (named.Count > 1 && named.MinBy(v => v.Percent) is { Percent: < 100m } lowest && named.Any(v => v.Percent > lowest.Percent))
        {
            insights.Add(new ComplianceInsightView(ComplianceInsightCodes.LowestVessel, "info", Percent: lowest.Percent, Vessel: lowest.Name));
        }

        return insights;
    }

    private static List<ComplianceInsightView> Recommendations(IReadOnlyList<CompliancePerson> people)
    {
        var (expiring, nonCompliant, asked) = (
            people.Count(p => p.Certificates.Any(c => c.Status == CertificateStatus.Expiring)),
            people.Count(p => p.Category == ComplianceCategory.NonCompliant),
            people.Count(p => p.RequestOpen && p.Certificates.Any(c => c.IsAtRisk)));
        var list = new List<ComplianceInsightView>();
        if (nonCompliant > 0)
        {
            list.Add(new ComplianceInsightView(ComplianceInsightCodes.ResolveNonCompliant, "critical", nonCompliant));
        }

        if (expiring > 0)
        {
            list.Add(new ComplianceInsightView(ComplianceInsightCodes.RenewExpiring, "warning", expiring));
        }

        if (asked > 0)
        {
            list.Add(new ComplianceInsightView(ComplianceInsightCodes.CoordinateClinics, "info", asked));
        }

        return list;
    }

    private static CrewTileView TileOf(int now, int end, int before, int crew) => new(now, Percent(now, crew), CrewTrendView.Of(end, before, crew));

    private static decimal? Percent(int count, int of) => of == 0 ? null : Math.Round(100m * count / of, 1, MidpointRounding.AwayFromZero);
}
