using System.Text.Json.Serialization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Workforce;

// What the browser gets (workforce-readiness.md, sections 4 and 6). This page is for people without access to medical
// records: nothing here has a field for the medical status, an outcome, a restriction or a certificate's problem.

public static class WorkforceCodes
{
    public static string Of(JoiningReadiness readiness) => readiness switch
    {
        JoiningReadiness.ReadyToJoin => "ready-to-join",
        JoiningReadiness.ReadyWithRestrictions => "ready-with-restrictions",
        JoiningReadiness.ExpiresBeforeJoining => "expires-before-joining",
        JoiningReadiness.Overdue => "overdue",
        _ => "not-ready",
    };

    public static string Of(WorkforceBlockerKind kind) => kind switch
    {
        WorkforceBlockerKind.NotCleared => "not-cleared",
        WorkforceBlockerKind.NoRecord => "no-record",
        WorkforceBlockerKind.CertificateExpired => "certificate-expired",
        WorkforceBlockerKind.CertificateMissing => "certificate-missing",
        WorkforceBlockerKind.ExpiresBeforeJoining => "expires-before-joining",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static string Of(WorkforceProgress progress) => progress switch
    {
        WorkforceProgress.InTime => "in-time",
        WorkforceProgress.Late => "late",
        _ => "none",
    };

    public static string Of(WorkforceActor actor) => actor == WorkforceActor.Medical ? "medical" : "crewing";
}

/// <param name="Date">The planned joining date.</param>
/// <param name="DaysToJoining">Negative when overdue.</param>
/// <param name="Readiness"><c>ready-to-join</c>, <c>ready-with-restrictions</c>, <c>expires-before-joining</c>, <c>not-ready</c> or <c>overdue</c>.</param>
public sealed record WorkforceJoiningView(NamedReference Vessel, string Position, DateOnly Date, int DaysToJoining, string Readiness);

/// <param name="Code"><c>not-cleared</c>, <c>no-record</c>, <c>certificate-expired</c>, <c>certificate-missing</c> or <c>expires-before-joining</c>.</param>
/// <param name="Certificate">The certificate's name, for the blockers about one.</param>
/// <param name="Actor">Who has to act: <c>medical</c> or <c>crewing</c>.</param>
public sealed record WorkforceBlockerView(string Code, string? Certificate, DateOnly? ExpiresOn, string Actor);

/// <summary>A medical request the viewer may open.</summary>
public sealed record WorkforceRequestView(
    int Id, string RequestNumber, [property: JsonConverter(typeof(JsonStringEnumConverter<MedicalRequestStage>))] MedicalRequestStage Stage, DateOnly TargetDate);

/// <param name="Vessel">The one they are on board of now.</param>
/// <param name="Joining">Their next planned joining, or the last one when it has passed.</param>
/// <param name="Readiness">Today: <c>ready-for-onboarding</c>, <c>ready-with-restrictions</c>, <c>expired</c> or <c>not-ready</c>.</param>
/// <param name="MainBlocker">Null when nothing is in the way.</param>
/// <param name="Progress"><c>none</c>, <c>late</c> or <c>in-time</c>.</param>
/// <param name="Request">The request that will fix it; null when the viewer may not open it.</param>
public sealed record WorkforceRowView(
    int CrewId,
    string EmployeeNumber,
    string Name,
    string Position,
    NamedReference? Vessel,
    WorkforceJoiningView? Joining,
    string Readiness,
    WorkforceBlockerView? MainBlocker,
    string Progress,
    WorkforceRequestView? Request,
    bool NeedsAttention);

public sealed record WorkforceListView(IReadOnlyList<WorkforceRowView> Items, int Total, int Page, int PageSize);

/// <summary>A needed certificate, as the records hub words it without clinical access.</summary>
/// <param name="Status"><c>valid</c>, <c>expiring</c>, <c>expired</c> or <c>missing</c>.</param>
/// <param name="Critical">Without it, the crew member isn't ready.</param>
/// <param name="ToBeConfirmed">Whether they need it can't be decided yet, so it doesn't count.</param>
public sealed record WorkforceCertificateView(string Name, string Status, DateOnly? IssuedOn, DateOnly? ExpiresOn, bool Critical, bool ToBeConfirmed);

/// <summary>The side panel.</summary>
/// <param name="CoverUntil">Until when critical certificates must last; null without an upcoming joining.</param>
/// <param name="Requests">The open requests that help, as far as the viewer may open them.</param>
public sealed record WorkforceCrewView(
    WorkforceRowView Crew,
    DateOnly? CoverUntil,
    IReadOnlyList<WorkforceBlockerView> Blockers,
    IReadOnlyList<WorkforceCertificateView> Certificates,
    IReadOnlyList<WorkforceRequestView> Requests);

/// <summary>What the request wizard starts with (W-4): nothing about the crew member's record.</summary>
/// <param name="PurposeId">Null when the company doesn't offer it any more.</param>
public sealed record WorkforceRequestStartView(CrewOption Crew, int? PurposeId);

public sealed record WorkforceFilterOptionsView(IReadOnlyList<NamedReference> Vessels, IReadOnlyList<string> Positions);

/// <param name="Percent">Of <paramref name="OutOf"/>, with one decimal; null when that is 0.</param>
public sealed record WorkforceShareView(int Count, int OutOf, decimal? Percent)
{
    public static WorkforceShareView Of(int count, int outOf) =>
        new(count, outOf, outOf == 0 ? null : Math.Round(count * 100m / outOf, 1, MidpointRounding.AwayFromZero));
}

public sealed record WorkforceCountView(string Code, int Count);

/// <summary>Monday to Sunday; the first week starts today.</summary>
public sealed record WorkforceWeekView(DateOnly From, DateOnly To, int Ready, int NotReady);

/// <param name="JoiningSoon">Within 30 days, like <paramref name="Ready"/> and <paramref name="NotReady"/>.</param>
public sealed record WorkforceVesselView(NamedReference Vessel, int JoiningSoon, int Ready, int NotReady, DateOnly NextJoining);

/// <summary>The tiles and charts. Every number counts the crew the list shows with the same filter.</summary>
/// <param name="Overdue">Planned joinings whose date has passed: the crew data needs an update.</param>
public sealed record WorkforceSummaryView(
    DateOnly Today,
    int Crew,
    WorkforceShareView ReadyNow,
    int JoiningSoon,
    WorkforceShareView ReadyToJoin,
    int NeedsAttention,
    int ExpiringSoon,
    int Overdue,
    int TargetPercent,
    int MarginDays,
    IReadOnlyList<WorkforceCountView> Readiness,
    IReadOnlyList<WorkforceCountView> Blockers,
    IReadOnlyList<WorkforceWeekView> Weeks,
    IReadOnlyList<WorkforceVesselView> Vessels);
