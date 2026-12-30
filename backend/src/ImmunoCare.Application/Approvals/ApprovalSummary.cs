using System.Globalization;
using System.Text.Json.Serialization;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Approvals;

// The Approval Summary and the suggested decision of a new request (medical-request-actions.md, Part 3, decision 3).
// Rules only: nothing here decides, preselects or confirms anything. TODO(product-review): the thresholds and which
// failures suggest rejecting.

public static class ApprovalCheckKeys
{
    public const string RequestInformation = "request-information";
    public const string Clinic = "clinic";
    public const string Crew = "crew";
    public const string Duplicate = "duplicate";
    public const string MedicalDue = "medical-due";
    public const string Coverage = "coverage";
    public const string Appointment = "appointment";
    public const string Documents = "documents";
}

/// <summary>Why a check came out as it did: the browser's text keys.</summary>
public static class ApprovalCheckReasons
{
    public const string Complete = "complete";
    public const string Incomplete = "incomplete";
    public const string ClinicReady = "clinic-ready";
    public const string NoClinic = "no-clinic";
    public const string ClinicInactive = "clinic-inactive";
    public const string ClinicNotAccredited = "clinic-not-accredited";
    public const string ServiceNotOffered = "service-not-offered";
    public const string CrewActive = "crew-active";
    public const string CrewInactive = "crew-inactive";
    public const string DeploymentEnded = "deployment-ended";
    public const string NoOtherRequest = "no-other-request";
    public const string DuplicateRequest = "duplicate-request";
    public const string NoEarlierMedical = "no-earlier-medical";
    public const string MedicalEnded = "medical-ended";
    public const string MedicalEndsSoon = "medical-ends-soon";
    public const string MedicalStillValid = "medical-still-valid";
    public const string NotApplicable = "not-applicable";
    public const string CoverageSet = "coverage-set";
    public const string CoverageNotSet = "coverage-not-set";
    public const string CoverageDiffers = "coverage-differs";
    public const string SlotAvailable = "slot-available";
    public const string NoAppointment = "no-appointment";
    public const string AppointmentPassed = "appointment-passed";
    public const string SlotNotOffered = "slot-not-offered";
    public const string SlotOverbooked = "slot-overbooked";
    public const string DocumentsVerified = "documents-verified";
    public const string DocumentsWaiting = "documents-waiting";
    public const string DocumentsMissing = "documents-missing";
}

public enum ApprovalCheckState
{
    Pass,
    Warning,
    Fail,

    /// <summary>The check doesn't concern this purpose; it counts for nothing.</summary>
    NotApplicable,
}

public enum SuggestedDecision
{
    Approve,
    Review,
    Reject,
}

public enum ApprovalRisk
{
    Low,
    Medium,
    High,
}

// ---- Facts ----

/// <summary>The latest clearance of the crew member for the request's purpose, from an earlier request.</summary>
/// <param name="ValidUntil">Null when it gave no validity.</param>
public sealed record EarlierClearance(DateOnly ClearedOn, DateOnly? ValidUntil);

/// <param name="OtherBookings">The slot's bookings without this request's own.</param>
/// <param name="Policy">The company's coverage for the purpose; null without a policy.</param>
/// <param name="EarlierClearance">Read only for a viewer who may see outcomes.</param>
public sealed record ApprovalSummaryFacts(
    int RequestId,
    uint Version,
    MedicalRequestStage Stage,
    int? Submitter,
    int CrewMemberId,
    bool CrewActive,
    string PurposeCode,
    bool HasDepartment,
    IReadOnlyCollection<int> ServiceTypeIds,
    DeploymentStatus? Deployment,
    DateOnly? JoiningDate,
    CoverageType? CoverageType,
    int? CompanySharePercent,
    CoverageDefault? Policy,
    ClinicFacts? Clinic,
    DateOnly? AppointmentDate,
    TimeOnly? AppointmentStartTime,
    int OtherBookings,
    IReadOnlyList<RequirementData> Requirements,
    IReadOnlyList<ReviewDocumentData> Documents,
    EarlierClearance? EarlierClearance)
{
    /// <summary>The other open requests for the crew member and purpose, as the viewer may see them.</summary>
    public OpenRequests OtherOpen { get; init; } = OpenRequests.None;

    /// <summary>What the requester answered to the duplicate warning; null when they weren't asked.</summary>
    public string? DuplicateReason { get; init; }
}

// ---- What is answered ----

/// <param name="Reason">One of <see cref="ApprovalCheckReasons"/>.</param>
/// <param name="Params">What the text names: dates, a percentage, document types, request numbers and the requester's reason. Nothing clinical and no amounts.</param>
public sealed record ApprovalCheckView(
    string Key,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalCheckState>))] ApprovalCheckState State,
    string Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Params = null);

/// <param name="Reasons">The keys of the checks behind it, failures first; empty when everything passed.</param>
public sealed record ApprovalSuggestionView(
    [property: JsonConverter(typeof(JsonStringEnumConverter<SuggestedDecision>))] SuggestedDecision Decision,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalRisk>))] ApprovalRisk Risk,
    IReadOnlyList<string> Reasons);

public sealed record ApprovalSummaryView(int RequestId, uint Version, IReadOnlyList<ApprovalCheckView> Checks, ApprovalSuggestionView Suggestion)
{
    /// <summary>What bulk approval needs (decision 4).</summary>
    [JsonIgnore]
    public bool PassesInFull => Suggestion.Decision == SuggestedDecision.Approve;
}

// ---- The rules ----

public static class ApprovalSummaryRules
{
    /// <summary>An earlier medical that ends within this many days is due again.</summary>
    public const int DueWithinDays = 60;

    /// <summary>The purposes a clearance answers "is it due?" for.</summary>
    public static readonly IReadOnlySet<string> ClearancePurposes =
        new HashSet<string>(StringComparer.Ordinal) { StandardLookups.PemeCode, StandardLookups.FitToWorkCode, StandardLookups.PeriodicCode };

    /// <summary>The failures no change to the request can mend, so they suggest rejecting it.</summary>
    private static readonly HashSet<string> Final = new(StringComparer.Ordinal)
    {
        ApprovalCheckReasons.CrewInactive,
        ApprovalCheckReasons.ClinicInactive,
        ApprovalCheckReasons.ClinicNotAccredited,
        ApprovalCheckReasons.ServiceNotOffered,
    };

    /// <param name="canSeeOutcome">
    /// Without it, "medical due" is left out and can't be guessed from the suggestion: a date until which someone is
    /// cleared is an outcome.
    /// </param>
    public static ApprovalSummaryView Evaluate(ApprovalSummaryFacts facts, bool canSeeOutcome, DateOnly today, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(facts);
        List<ApprovalCheckView> checks = [Information(facts), Clinic(facts), Crew(facts), Duplicate(facts)];
        if (canSeeOutcome)
        {
            checks.Add(MedicalDue(facts, today));
        }

        checks.AddRange([Coverage(facts), Appointment(facts, now), Documents(facts)]);
        return new ApprovalSummaryView(facts.RequestId, facts.Version, checks, Suggest(checks));
    }

    public static ApprovalSuggestionView Suggest(IReadOnlyList<ApprovalCheckView> checks)
    {
        var failed = checks.Where(c => c.State == ApprovalCheckState.Fail).ToList();
        var warned = checks.Where(c => c.State == ApprovalCheckState.Warning).ToList();
        IReadOnlyList<string> reasons = [.. failed.Concat(warned).Select(c => c.Key)];
        if (failed.Any(c => Final.Contains(c.Reason)))
        {
            return new ApprovalSuggestionView(SuggestedDecision.Reject, ApprovalRisk.High, reasons);
        }

        if (failed.Count > 0)
        {
            return new ApprovalSuggestionView(SuggestedDecision.Review, ApprovalRisk.High, reasons);
        }

        return warned.Count > 0
            ? new ApprovalSuggestionView(SuggestedDecision.Review, ApprovalRisk.Medium, reasons)
            : new ApprovalSuggestionView(SuggestedDecision.Approve, ApprovalRisk.Low, []);
    }

    /// <summary>The crew member, purpose and target date can't be missing on a submitted request.</summary>
    private static ApprovalCheckView Information(ApprovalSummaryFacts facts)
    {
        var missing = new List<string>();
        if (!facts.HasDepartment)
        {
            missing.Add("department");
        }

        if (facts.ServiceTypeIds.Count == 0)
        {
            missing.Add("services");
        }

        if (facts.Deployment is null)
        {
            missing.Add("vessel");
        }

        return missing.Count == 0
            ? Pass(ApprovalCheckKeys.RequestInformation, ApprovalCheckReasons.Complete)
            : Warn(ApprovalCheckKeys.RequestInformation, ApprovalCheckReasons.Incomplete, ("missing", string.Join(",", missing)));
    }

    private static ApprovalCheckView Clinic(ApprovalSummaryFacts facts)
    {
        const string key = ApprovalCheckKeys.Clinic;
        return facts.Clinic switch
        {
            null => Warn(key, ApprovalCheckReasons.NoClinic),
            { IsActive: false } => Fail(key, ApprovalCheckReasons.ClinicInactive),
            { IsAccredited: false } => Fail(key, ApprovalCheckReasons.ClinicNotAccredited),
            { } clinic when !facts.ServiceTypeIds.All(clinic.ServiceTypeIds.Contains) => Fail(key, ApprovalCheckReasons.ServiceNotOffered),
            _ => Pass(key, ApprovalCheckReasons.ClinicReady),
        };
    }

    /// <summary>Not "available for deployment": that means medically ready, which is what the request is for.</summary>
    private static ApprovalCheckView Crew(ApprovalSummaryFacts facts) => facts switch
    {
        { CrewActive: false } => Fail(ApprovalCheckKeys.Crew, ApprovalCheckReasons.CrewInactive),
        { Deployment: DeploymentStatus.Completed or DeploymentStatus.Cancelled } => Warn(ApprovalCheckKeys.Crew, ApprovalCheckReasons.DeploymentEnded),
        _ => Pass(ApprovalCheckKeys.Crew, ApprovalCheckReasons.CrewActive),
    };

    /// <summary>Another request may be right (a first one that will be cancelled), so it is a warning and never a failure.</summary>
    private static ApprovalCheckView Duplicate(ApprovalSummaryFacts facts)
    {
        const string key = ApprovalCheckKeys.Duplicate;
        if (!facts.OtherOpen.Any)
        {
            return Pass(key, ApprovalCheckReasons.NoOtherRequest);
        }

        List<(string, string)> shown = [("hidden", facts.OtherOpen.Hidden.ToString(CultureInfo.InvariantCulture))];
        if (facts.OtherOpen.Requests.Count > 0)
        {
            shown.Add(("requests", string.Join(", ", facts.OtherOpen.Requests.Select(r => r.RequestNumber))));
        }

        if (facts.DuplicateReason is { } reason)
        {
            shown.Add(("reason", reason));
        }

        return Warn(key, ApprovalCheckReasons.DuplicateRequest, [.. shown]);
    }

    private static ApprovalCheckView MedicalDue(ApprovalSummaryFacts facts, DateOnly today)
    {
        const string key = ApprovalCheckKeys.MedicalDue;
        if (!ClearancePurposes.Contains(facts.PurposeCode))
        {
            return new ApprovalCheckView(key, ApprovalCheckState.NotApplicable, ApprovalCheckReasons.NotApplicable);
        }

        if (facts.EarlierClearance is not { ValidUntil: { } validUntil } earlier)
        {
            // A periodic medical follows an earlier one, so having none on record is worth a look.
            return facts.PurposeCode == StandardLookups.PeriodicCode
                ? Warn(key, ApprovalCheckReasons.NoEarlierMedical)
                : Pass(key, ApprovalCheckReasons.NoEarlierMedical);
        }

        (string, string)[] dates = [("last", Date(earlier.ClearedOn)), ("validUntil", Date(validUntil))];
        if (validUntil < today)
        {
            return Pass(key, ApprovalCheckReasons.MedicalEnded, dates);
        }

        return validUntil <= today.AddDays(DueWithinDays) || validUntil < facts.JoiningDate
            ? Pass(key, ApprovalCheckReasons.MedicalEndsSoon, dates)
            : Warn(key, ApprovalCheckReasons.MedicalStillValid, dates);
    }

    private static ApprovalCheckView Coverage(ApprovalSummaryFacts facts)
    {
        const string key = ApprovalCheckKeys.Coverage;
        if (facts.CoverageType is not { } type)
        {
            return Warn(key, ApprovalCheckReasons.CoverageNotSet);
        }

        // The company's share: a percentage, never an amount.
        var share = type switch
        {
            Domain.Medical.CoverageType.CompanyCovered => 100,
            Domain.Medical.CoverageType.SelfPay => 0,
            _ => facts.CompanySharePercent ?? 0,
        };
        (string, string)[] shown = [("type", type.ToString()), ("percent", share.ToString(CultureInfo.InvariantCulture))];
        return ServiceCoverageValidator.IsOverridden(facts.Policy, type, facts.CompanySharePercent)
            ? Warn(key, ApprovalCheckReasons.CoverageDiffers, shown)
            : Pass(key, ApprovalCheckReasons.CoverageSet, shown);
    }

    private static ApprovalCheckView Appointment(ApprovalSummaryFacts facts, DateTimeOffset now)
    {
        const string key = ApprovalCheckKeys.Appointment;
        if (facts is not { Clinic: { } clinic, AppointmentDate: { } date, AppointmentStartTime: { } time })
        {
            return Warn(key, ApprovalCheckReasons.NoAppointment);
        }

        (string, string)[] shown = [("date", Date(date)), ("time", time.ToString("HH:mm", CultureInfo.InvariantCulture))];
        var local = LocalNow.In(clinic.Calendar.TimeZoneId, now);
        if (date < local.Today || (date == local.Today && time <= local.Time))
        {
            return Fail(key, ApprovalCheckReasons.AppointmentPassed, shown);
        }

        if (!clinic.Calendar.SlotsOn(date).Contains(time))
        {
            return Warn(key, ApprovalCheckReasons.SlotNotOffered, shown);
        }

        // The request holds one place itself.
        return facts.OtherBookings >= clinic.Calendar.CapacityPerSlot
            ? Warn(key, ApprovalCheckReasons.SlotOverbooked, shown)
            : Pass(key, ApprovalCheckReasons.SlotAvailable, shown);
    }

    /// <summary>The same rule that refuses an approval (D4), so a suggestion to approve is never refused for its documents.</summary>
    private static ApprovalCheckView Documents(ApprovalSummaryFacts facts)
    {
        const string key = ApprovalCheckKeys.Documents;
        var open = DocumentReviewRules.Unverified(facts.Requirements, facts.Documents);
        if (open.Count == 0)
        {
            var needed = facts.Requirements.Count(r => r.Needed).ToString(CultureInfo.InvariantCulture);
            return Pass(key, ApprovalCheckReasons.DocumentsVerified, ("count", needed));
        }

        var absent = open.Where(d => d.State != UnverifiedStates.PendingReview).ToList();
        return absent.Count > 0
            ? Fail(key, ApprovalCheckReasons.DocumentsMissing, Names(absent))
            : Warn(key, ApprovalCheckReasons.DocumentsWaiting, Names(open));

        static (string, string) Names(IEnumerable<UnverifiedRequirement> of) => ("documents", string.Join(", ", of.Select(d => d.DocumentType)));
    }

    private static string Date(DateOnly date) => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static ApprovalCheckView Pass(string key, string reason, params (string Name, string Value)[] shown) => Check(key, ApprovalCheckState.Pass, reason, shown);

    private static ApprovalCheckView Warn(string key, string reason, params (string Name, string Value)[] shown) => Check(key, ApprovalCheckState.Warning, reason, shown);

    private static ApprovalCheckView Fail(string key, string reason, params (string Name, string Value)[] shown) => Check(key, ApprovalCheckState.Fail, reason, shown);

    private static ApprovalCheckView Check(string key, ApprovalCheckState state, string reason, (string Name, string Value)[] shown) =>
        new(key, state, reason, shown.Length == 0 ? null : shown.ToDictionary(s => s.Name, s => s.Value));
}

// ---- The store and the service ----

public interface IApprovalSummaryStore
{
    /// <summary>The facts of a submitted request the viewer can open; null otherwise. The clearance only when asked for.</summary>
    Task<ApprovalSummaryFacts?> FactsAsync(int requestId, RequestScopeViewer viewer, bool withClearance, CancellationToken cancellationToken);
}

public enum ApprovalSummaryOutcome
{
    Found,
    NotFound,

    /// <summary>The viewer can open it, but it isn't theirs to decide, or no longer waits.</summary>
    NotForViewer,
}

/// <param name="Code">For <see cref="ApprovalSummaryOutcome.NotForViewer"/>: why, as the decision itself would answer.</param>
public sealed record ApprovalSummaryAnswer(
    ApprovalSummaryOutcome Outcome, ApprovalSummaryView? View = null, int? CrewMemberId = null, string? Code = null);

/// <summary>The preview's Approval Info of a new request.</summary>
/// <param name="ApproverRoles">The company's roles that can approve, without Administrator.</param>
/// <param name="OwnRequest">The viewer submitted it, so someone else decides.</param>
/// <param name="Time">Null once decided.</param>
public sealed record ApprovalInfoView(
    int RequestId,
    uint Version,
    [property: JsonConverter(typeof(JsonStringEnumConverter<ApprovalItemStatus>))] ApprovalItemStatus Status,
    string? SubmittedByName,
    DateTimeOffset? SubmittedAt,
    ApprovalTimeLeft? Time,
    IReadOnlyList<string> ApproverRoles,
    bool OwnRequest,
    string? DecidedByName,
    DateTimeOffset? DecidedAt,
    IReadOnlyList<string> AllowedActions);

/// <param name="CrewMemberId">For the access log.</param>
public sealed record ApprovalInfoAnswer(ApprovalInfoView View, int CrewMemberId);

public interface IApprovalSummaries
{
    /// <summary><c>GET {id}/approval/summary</c>: only for someone who could decide the request now.</summary>
    Task<ApprovalSummaryAnswer> GetAsync(int requestId, CancellationToken cancellationToken);

    /// <summary><c>GET {id}/approval</c>, for anyone who can open the request; null otherwise.</summary>
    Task<ApprovalInfoAnswer?> InfoAsync(int requestId, CancellationToken cancellationToken);
}

public sealed class ApprovalSummaryService(
    IApprovalSummaryStore store,
    IApprovalWorklistStore worklist,
    IRequestDetailStore details,
    IWorkingCalendars calendars,
    ICurrentClient currentClient,
    ICurrentUser currentUser,
    ICurrentPermissions permissions,
    TimeProvider clock) : IApprovalSummaries
{
    public async Task<ApprovalSummaryAnswer> GetAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId)
        {
            return new ApprovalSummaryAnswer(ApprovalSummaryOutcome.NotFound);
        }

        var viewer = RequestScopeViewer.From(userId, permissions);
        var canSeeOutcome = permissions.Has(Permissions.MedicalRequestsViewClearance) || permissions.Has(Permissions.MedicalRequestsViewClinicalDocuments);
        if (await store.FactsAsync(requestId, viewer, canSeeOutcome, cancellationToken) is not { } facts)
        {
            return new ApprovalSummaryAnswer(ApprovalSummaryOutcome.NotFound);
        }

        if (!ApprovalWorklist.CanDecide(facts.Stage, facts.Submitter, viewer))
        {
            return new ApprovalSummaryAnswer(
                ApprovalSummaryOutcome.NotForViewer,
                CrewMemberId: facts.CrewMemberId,
                Code: facts.Stage != MedicalRequestStage.PendingApproval ? DecisionCodes.NotPendingApproval
                    : facts.Submitter == userId ? DecisionCodes.OwnRequest
                    : BulkCodes.NotApprover);
        }

        var calendar = await calendars.GetAsync(cancellationToken);
        var now = clock.GetUtcNow();
        return new ApprovalSummaryAnswer(
            ApprovalSummaryOutcome.Found, ApprovalSummaryRules.Evaluate(facts, canSeeOutcome, calendar.DateOf(now), now), facts.CrewMemberId);
    }

    public async Task<ApprovalInfoAnswer?> InfoAsync(int requestId, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is null || currentUser.UserId is not { } userId)
        {
            return null;
        }

        var viewer = RequestScopeViewer.From(userId, permissions);
        if (await worklist.RowsAsync([requestId], viewer, cancellationToken) is not [var row])
        {
            return null;
        }

        var item = ApprovalWorklist.Request(
            row, viewer, permissions.Has(Permissions.MedicalRequestsEscalate), await calendars.GetAsync(cancellationToken), clock.GetUtcNow());
        var roles = (await details.ApproverRolesAsync(cancellationToken)).Where(r => r.Code != SystemRoles.Administrator).Select(r => r.Name);
        return new ApprovalInfoAnswer(
            new ApprovalInfoView(
                row.RequestId, row.Version, item.Status, item.SubmittedByName, item.SubmittedAt, item.Time, [.. roles], row.Submitter == userId,
                item.DecidedByName, item.DecidedAt, item.AllowedActions),
            row.CrewMemberId);
    }
}
