using System.Text.Json.Serialization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.PemeCertificates;

// What the endpoints answer (peme-certificates.md, sections 4 to 6). None has a test's name, a result, a restriction, a note, a
// cost or a file name, and a certificate with a problem reads "missing".

/// <summary>The codes sent to the browser, and what both lists read from the address.</summary>
public static class PemeCertificateCodes
{
    public static string Of(CertificateRenewal renewal) => renewal switch
    {
        CertificateRenewal.NotStarted => "not-started",
        CertificateRenewal.WontFinishInTime => "late",
        CertificateRenewal.InProgress => "in-progress",
        _ => throw new ArgumentOutOfRangeException(nameof(renewal), renewal, null),
    };

    public static string Of(PemeWait wait) => wait switch
    {
        PemeWait.Answer => "answer",
        PemeWait.Approval => "approval",
        PemeWait.Missed => "missed",
        PemeWait.Confirmation => "confirmation",
        PemeWait.Appointment => "appointment",
        PemeWait.Examination => "examination",
        PemeWait.Results => "results",
        PemeWait.Evaluation => "evaluation",
        PemeWait.Release => "release",
        PemeWait.UnderReview => "under-review",
        _ => throw new ArgumentOutOfRangeException(nameof(wait), wait, null),
    };

    public static string Of(MedicalClearance clearance) => clearance switch
    {
        MedicalClearance.Cleared => "cleared",
        MedicalClearance.ConditionallyCleared => "conditionally-cleared",
        MedicalClearance.NotCleared => "not-cleared",
        _ => "pending",
    };

    // ---- Parameters both lists take ----

    internal static Dictionary<string, T> Names<T>(Func<T, string> code)
        where T : struct, Enum => Enum.GetValues<T>().ToDictionary(code, v => v, StringComparer.OrdinalIgnoreCase);

    internal static WorkforceFilter CrewFilter(string? q, int? vessel, string? position, FieldErrors errors)
    {
        var place = string.IsNullOrWhiteSpace(position) ? null : position.Trim();
        if (place?.Length > WorkforceListQuery.PositionMaxLength)
        {
            errors.Add("position", "This position isn't known.");
        }

        return new WorkforceFilter(TrackingListQuery.Text(q, "q", errors), vessel, Position: place);
    }

    /// <summary><c>name</c>, or <c>-name</c> for descending.</summary>
    internal static (T? Sort, bool Descending) SortOf<T>(string? value, IReadOnlyDictionary<string, T> names, FieldErrors errors)
        where T : struct
    {
        var name = value?.Trim() ?? "";
        var descending = name.StartsWith('-');
        return (CrewRecordListQuery.Known(descending ? name[1..] : name, "sort", names, errors), descending);
    }

    internal static (int Page, int PageSize) PageOf(int? page, int? pageSize, FieldErrors errors)
    {
        TrackingListQuery.CheckPage(page, errors);
        if (pageSize is < 1 or > CrewRecordListQuery.MaxPageSize)
        {
            errors.Add(MedicalRequestFields.PageSize, $"The page size must be between 1 and {CrewRecordListQuery.MaxPageSize}.");
        }

        return (page ?? 1, pageSize ?? CrewRecordListQuery.DefaultPageSize);
    }

    internal static IReadOnlyList<T> PageOf<T>(IReadOnlyList<T> rows, int page, int pageSize) =>
        [.. rows.Skip((int)Math.Min((page - 1L) * pageSize, int.MaxValue)).Take(pageSize)];
}

/// <param name="Date">The planned joining date.</param>
/// <param name="DaysToJoining">Negative when it has passed.</param>
public sealed record NextJoiningView(NamedReference Vessel, DateOnly Date, int DaysToJoining)
{
    public static NextJoiningView? Of(PlannedDeployment? next, DateOnly today) =>
        next is null ? null : new NextJoiningView(next.Vessel, next.JoiningDate, next.JoiningDate.DayNumber - today.DayNumber);
}

// ---- Certificates ----

/// <param name="Vessel">The one they are on board of now.</param>
public sealed record CertificateCrewView(
    int CrewId, string EmployeeNumber, string Name, string Position, NamedReference? Vessel, NextJoiningView? Joining);

/// <param name="Type">The certificate type's code.</param>
/// <param name="Status"><c>valid</c>, <c>expiring</c>, <c>expired</c> or <c>missing</c>.</param>
/// <param name="ExpiresOn">The last valid day; null when missing or when it doesn't expire.</param>
/// <param name="DaysLeft">Negative when expired.</param>
/// <param name="ToBeConfirmed">Whether they need it can't be decided yet, so it doesn't count.</param>
/// <param name="Renewal"><c>not-started</c>, <c>late</c> or <c>in-progress</c>; null when it can't be told.</param>
/// <param name="Request">The request that renews it; null when the viewer may not open it.</param>
/// <param name="CanRequest">A medical request can give it, and none is on time yet.</param>
public sealed record CertificateView(
    string Type,
    string Name,
    string Status,
    DateOnly? IssuedOn,
    DateOnly? ExpiresOn,
    int? DaysLeft,
    bool Required,
    bool Critical,
    bool ToBeConfirmed,
    string? Renewal,
    WorkforceRequestView? Request,
    bool CanRequest);

public sealed record CertificateListItemView(CertificateCrewView Crew, CertificateView Certificate);

public sealed record CertificateListView(IReadOnlyList<CertificateListItemView> Items, int Total, int Page, int PageSize);

/// <summary>The side panel: every certificate this viewer may see, and what they still need.</summary>
public sealed record CertificatePanelView(CertificateCrewView Crew, IReadOnlyList<CertificateView> Certificates);

/// <param name="Crew">How many different crew members they belong to.</param>
public sealed record CertificateTileView(int Certificates, int Crew);

public sealed record CertificateMonthView(DateOnly From, DateOnly To, int Certificates);

/// <param name="Valid">Crew with a valid one, out of those who need it.</param>
public sealed record CertificateTypeShareView(string Type, string Name, WorkforceShareView Valid);

/// <summary>The tiles and charts: required certificates of active crew. Names nobody.</summary>
public sealed record CertificateSummaryView(
    DateOnly Today,
    int Crew,
    CertificateTileView ToRenew,
    CertificateTileView Expired,
    CertificateTileView Expiring,
    CertificateTileView Next,
    CertificateTileView Renewing,
    CertificateTileView Missing,
    IReadOnlyList<CertificateMonthView> Months,
    IReadOnlyList<CertificateTypeShareView> Types);

// ---- PEME ----

/// <param name="AppointmentDate">On the clinic's calendar, like the time.</param>
/// <param name="Tests">Without the Fit-to-Work evaluation; null before there are any.</param>
/// <param name="WaitingFor"><c>answer</c>, <c>approval</c>, <c>missed</c>, <c>confirmation</c>, <c>appointment</c>, <c>examination</c>,
/// <c>results</c>, then <c>evaluation</c> or <c>release</c>, which read <c>under-review</c> without access to outcomes; null when completed.</param>
/// <param name="Late">It won't finish in time.</param>
/// <param name="Outcome">Only for a completed one, and left out of the response without access to outcomes; so is <paramref name="ValidUntil"/>.</param>
public sealed record PemeView(
    int RequestId,
    string RequestNumber,
    int CrewId,
    string EmployeeNumber,
    string Name,
    string Position,
    NamedReference? Clinic,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentTime,
    int? Tests,
    int? TestsFinished,
    [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Stage,
    string? WaitingFor,
    DateOnly? Since,
    int? DaysWaiting,
    DateOnly TargetDate,
    bool Late,
    NextJoiningView? Joining,
    DateOnly? CompletedOn,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Outcome,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateOnly? ValidUntil);

/// <summary>The tiles, over every open PEME the viewer may open.</summary>
/// <param name="Approval">Waiting for approval or an answer.</param>
/// <param name="Review">Waiting for results or review.</param>
public sealed record PemeCountsView(int Open, int Approval, int Confirmation, int Missed, int Appointment, int Examination, int Review, int Late);

/// <param name="WaitingFor">The steps this viewer can filter by.</param>
public sealed record PemeListView(
    IReadOnlyList<PemeView> Items, int Total, int Page, int PageSize, PemeCountsView Counts, IReadOnlyList<string> WaitingFor);

// ---- Filters and rules ----

public sealed record CertificateTypeOptionView(string Type, string Name);

/// <param name="Types">Without <c>crew-records.view</c>, only the types a rule asks for.</param>
public sealed record PemeCertificateOptionsView(
    IReadOnlyList<NamedReference> Vessels, IReadOnlyList<string> Positions, IReadOnlyList<CertificateTypeOptionView> Types, IReadOnlyList<NamedReference> Clinics);

/// <param name="Input"><c>rank</c>, <c>crewAssignment</c>, <c>vesselType</c> or <c>flagState</c>.</param>
/// <param name="Op"><c>in</c> or <c>notIn</c>.</param>
public sealed record RequirementConditionView(string Input, string Op, IReadOnlyList<string> Values);

/// <param name="Everyone">Without conditions.</param>
/// <param name="Conditions">All must hold. Empty when not for everyone: the rule can't be read, so it never counts.</param>
public sealed record CertificateRequirementView(bool Critical, bool Everyone, IReadOnlyList<RequirementConditionView> Conditions);

/// <param name="DefaultMonths">Suggested; null for none. MaxMonths is the longest allowed; null for no limit.</param>
public sealed record ValidityMonthsView(int? DefaultMonths, int? MaxMonths);

/// <param name="Requirements">Needed when any of them applies; empty when never required.</param>
/// <param name="Validity">Null when it follows the clearance validity rules.</param>
public sealed record CertificateTypeRuleView(
    string Type, string Name, bool NeedsExpiry, ValidityMonthsView? Validity, IReadOnlyList<CertificateRequirementView> Requirements);

/// <param name="Purpose">The request purpose; null for the default rule.</param>
public sealed record ClearanceValidityView(string? Purpose, ValidityMonthsView Validity);

/// <summary>The Rules tab: what the company's certificates are checked against. Read only.</summary>
public sealed record CertificateRulesView(
    IReadOnlyList<CertificateTypeRuleView> Types,
    IReadOnlyList<ClearanceValidityView> ClearanceValidity,
    int ExpiringDays,
    int RenewWithinDays,
    int MarginDays,
    int TargetPercent);
