using System.Globalization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// When a crew member can be cleared, until when, and whether a clearance still holds (crew-medical-records.md, E6). All
// pure; the clock is passed in as the client's date.

/// <summary>Of an issued clearance, worked out on every read.</summary>
public enum DeploymentClearanceValidity
{
    Valid,

    /// <summary>Valid from is still to come.</summary>
    NotYetValid,

    Expired,
    Revoked,

    /// <summary>"Medical readiness changed": the crew member couldn't be cleared like this today.</summary>
    NotValid,
}

public static class DeploymentClearanceRules
{
    public const string PastDate = "Choose today or a later date.";
    public const string BeforeFrom = "This can't be before Valid from.";
    public const string EndBeforeJoin = "This can't be before the join date.";
    public const string RestrictionsNeeded = "Describe the restrictions: the crew member is fit with restrictions.";
    public const string UnknownDeployment = "This assignment is not available any more.";
    public const string UnknownApprover = "Choose an officer from the list.";

    /// <summary>
    /// Fit, and every required certificate valid or expiring: a missing or expired one blocks, critical or not. That is
    /// stricter than the hub's readiness, which only looks at the critical ones.
    /// </summary>
    public static bool IsReady(CrewRecordFacts facts, DateOnly today) =>
        facts.MedicalStatus is CrewMedicalStatus.FitToWork or CrewMedicalStatus.FitWithRestrictions
        && !facts.CriticalMissing && !facts.NonCriticalMissing
        && !(facts.CriticalExpiry < today) && !(facts.NonCriticalExpiry < today);

    public static bool HasRestrictions(CrewRecordFacts facts) => facts.MedicalStatus == CrewMedicalStatus.FitWithRestrictions;

    /// <summary>A <see cref="ReadinessReasons"/> code; also for the certificates that aren't critical.</summary>
    public static string ReasonOf(CrewRecordFacts facts, DateOnly today) => ReadinessReasons.Of(facts, today) switch
    {
        ReadinessReasons.Ready or ReadinessReasons.Restrictions when facts.NonCriticalExpiry < today => ReadinessReasons.CertificateExpired,
        ReadinessReasons.Ready or ReadinessReasons.Restrictions when facts.NonCriticalMissing => ReadinessReasons.CertificateMissing,
        var reason => reason,
    };

    /// <summary>The earliest expiry of the required certificates; null when none expires.</summary>
    public static DateOnly? CertificatesValidUntil(CrewRecordFacts facts) =>
        (facts.CriticalExpiry, facts.NonCriticalExpiry) switch
        {
            ({ } critical, { } other) => critical < other ? critical : other,
            var (critical, other) => critical ?? other,
        };

    /// <summary>The latest Valid until: that expiry, or the company's longest clearance, whichever comes first.</summary>
    public static DateOnly LatestValidUntil(CrewRecordFacts facts, DateOnly validFrom, int maxMonths)
    {
        var longest = validFrom.AddMonths(maxMonths);
        return CertificatesValidUntil(facts) is { } expiry && expiry < longest ? expiry : longest;
    }

    /// <summary>The crew member could be cleared like this today. A clearance without restrictions doesn't cover someone who has some now.</summary>
    public static bool StillReady(DeploymentClearance clearance, CrewRecordFacts facts, DateOnly today) =>
        IsReady(facts, today) && (clearance.WithRestrictions || !HasRestrictions(facts));

    /// <param name="facts">Null when the crew member isn't active any more.</param>
    /// <returns>Null for one that was never issued.</returns>
    public static DeploymentClearanceValidity? ValidityOf(DeploymentClearance clearance, CrewRecordFacts? facts, DateOnly today) => clearance.Status switch
    {
        DeploymentClearanceStatus.Revoked => DeploymentClearanceValidity.Revoked,
        not DeploymentClearanceStatus.Issued => null,
        _ when clearance.ValidUntil < today => DeploymentClearanceValidity.Expired,
        _ when facts is null || !StillReady(clearance, facts, today) => DeploymentClearanceValidity.NotValid,
        _ when clearance.ValidFrom > today => DeploymentClearanceValidity.NotYetValid,
        _ => DeploymentClearanceValidity.Valid,
    };

    /// <summary>What is wrong with the dates that are filled in.</summary>
    public static void CheckDates(DeploymentClearance clearance, CrewRecordFacts facts, int maxMonths, DateOnly today, FieldErrors errors)
    {
        if (clearance.EndDate < clearance.JoinDate)
        {
            errors.Add(ClearanceFields.EndDate, EndBeforeJoin);
        }

        if (clearance.ValidFrom is not { } from)
        {
            return;
        }

        if (from < today)
        {
            errors.Add(ClearanceFields.ValidFrom, PastDate);
        }

        if (clearance.ValidUntil < from)
        {
            errors.Add(ClearanceFields.ValidUntil, BeforeFrom);
        }
        else if (LatestValidUntil(facts, from, maxMonths) is var latest && clearance.ValidUntil > latest)
        {
            errors.Add(ClearanceFields.ValidUntil, TooLate(latest));
        }
    }

    public static string TooLate(DateOnly latest) =>
        $"This can't be later than {latest.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}: the earliest expiry of a required certificate, or the longest a clearance may run.";

    /// <summary>What a submission also needs.</summary>
    public static void CheckComplete(DeploymentClearance clearance, bool withRestrictions, FieldErrors errors)
    {
        void Need(bool missing, string field, string message)
        {
            if (missing && !errors.Has(field))
            {
                errors.Add(field, message);
            }
        }

        Need(clearance.Vessel is null, ClearanceFields.Vessel, "Enter the vessel or assignment.");
        Need(clearance.JoinDate is null, ClearanceFields.JoinDate, "Choose the planned join date.");
        Need(clearance.ValidFrom is null, ClearanceFields.ValidFrom, "Choose the first valid day.");
        Need(clearance.ValidUntil is null, ClearanceFields.ValidUntil, "Choose the last valid day.");
        Need(clearance.ApproverId is null, ClearanceFields.ApproverId, "Choose the approving medical officer.");
        Need(withRestrictions && clearance.Restrictions is null, ClearanceFields.Restrictions, RestrictionsNeeded);
    }

    /// <summary>A typed code: without spaces and hyphens, in capitals, with the letters that are easily misread put right.</summary>
    public static string? NormalizeCode(string? code) => code is null
        ? null
        : new string([.. code.ToUpperInvariant().Where(c => c is not (' ' or '-')).Select(c => c switch { 'O' => '0', 'I' or 'L' => '1', _ => c })]);
}
