using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.PemeCertificates;

// Which certificates run out, and whether a renewal will finish in time (peme-certificates.md, section 3.1). All pure; the
// clock is passed in as the client's date. The status itself stays CrewCompliance's.

/// <summary>Whether an open medical request will replace a certificate; worked out on read, never stored.</summary>
public enum CertificateRenewal
{
    NotStarted,

    /// <summary>A request gives it, but its target date has passed or is after the expiry date.</summary>
    WontFinishInTime,

    InProgress,
}

/// <param name="Request">The one that counts; null when not started. Only shown to someone who may open it.</param>
public sealed record CertificateRenewalResult(CertificateRenewal Renewal, WorkforceRequest? Request)
{
    public static readonly CertificateRenewalResult NotStarted = new(CertificateRenewal.NotStarted, null);
}

/// <summary>One certificate a crew member holds or needs, as everyone on this page reads it.</summary>
/// <param name="ExpiresOn">The last valid day; null when missing or when it doesn't expire.</param>
/// <param name="ToBeConfirmed">A rule might require it, but the crew data doesn't say yet.</param>
/// <param name="Renewal">Null when a renewal means nothing: it doesn't expire, or no request can be told to renew it.</param>
public sealed record CrewCertificateRow(
    CrewCertificateType Type,
    CertificateStatus Status,
    DateOnly? IssuedOn,
    DateOnly? ExpiresOn,
    bool Required,
    bool Critical,
    bool ToBeConfirmed,
    CertificateRenewalResult? Renewal)
{
    /// <summary>
    /// Having one that isn't required says something about a person (a special exam, a drug test), so it takes the right to
    /// read crew records.
    /// </summary>
    public bool NeedsRecordAccess => !Required && !ToBeConfirmed;

    /// <summary>In the list. One that is only to be confirmed, and that they don't have, is shown in the side panel alone.</summary>
    public bool IsListed => Required || Status != CertificateStatus.Missing;
}

public static class CertificateRenewalRules
{
    /// <summary>To renew: expired, or expiring from today up to and including this many days ahead.</summary>
    public const int RenewWithinDays = WorkforceRules.ExpiringDays;

    /// <summary>What comes next, and the Renewal in progress tile, look this far ahead.</summary>
    public const int AheadDays = 90;

    /// <summary>
    /// The crew member's certificates this viewer may see. The rest is left out here, before anything searches, filters or
    /// counts, so no number gives it away.
    /// </summary>
    /// <param name="lines">From <see cref="CrewCompliance.Lines"/>, for today.</param>
    /// <param name="requests">The crew member's open requests, whoever may open them.</param>
    /// <param name="canViewRecords">Holds <c>crew-records.view</c>.</param>
    public static IReadOnlyList<CrewCertificateRow> RowsFor(
        IReadOnlyCollection<CertificateLine> lines,
        IReadOnlyCollection<WorkforceRequest> requests,
        IReadOnlyDictionary<int, CrewCertificateType> types,
        bool canViewRecords,
        DateOnly today) =>
    [
        .. CrewCompliance.WithoutProblems(lines)
            .Select(l => RowOf(l, types[l.CertificateTypeId], requests, today))
            .Where(r => canViewRecords || !r.NeedsRecordAccess),
    ];

    /// <summary>
    /// The best open request that gives this certificate, by its target date: one on the expiry day is in time. An outcome
    /// already recorded in it changes nothing, because showing that would reveal it.
    /// </summary>
    /// <param name="expiresOn">Null when missing: any target still to come will do, as for one that has expired.</param>
    public static CertificateRenewalResult RenewalOf(string typeCode, DateOnly? expiresOn, IEnumerable<WorkforceRequest> requests, DateOnly today)
    {
        var deadline = expiresOn is { } expiry && expiry >= today ? expiry : DateOnly.MaxValue;
        bool InTime(WorkforceRequest request) => request.TargetDate >= today && request.TargetDate <= deadline;
        var best = requests
            .Where(r => r.IsOpen && FinalizedRecords.CertificateTypesFor(r.PurposeCode).Contains(typeCode))
            .OrderBy(r => InTime(r) ? 0 : r.TargetDate >= today ? 1 : 2).ThenBy(r => r.TargetDate).ThenBy(r => r.Id)
            .FirstOrDefault();
        return best is null
            ? CertificateRenewalResult.NotStarted
            : new CertificateRenewalResult(InTime(best) ? CertificateRenewal.InProgress : CertificateRenewal.WontFinishInTime, best);
    }

    /// <summary>The list to work from. A missing one isn't in it: there is nothing to renew.</summary>
    public static bool IsToRenew(CrewCertificateRow row, DateOnly today) =>
        row.Required && ExpiresWithin(row, RenewWithinDays, today) && row.Renewal?.Renewal != CertificateRenewal.InProgress;

    /// <summary>The Renewal in progress tile: what would otherwise need attention, and is under way in time.</summary>
    public static bool IsBeingRenewed(CrewCertificateRow row, DateOnly today) =>
        row.Required && ExpiresWithin(row, AheadDays, today) && row.Renewal?.Renewal == CertificateRenewal.InProgress;

    /// <summary>After <see cref="CrewCompliance.ExpiringDays"/>, up to and including <see cref="AheadDays"/>.</summary>
    public static bool IsNext(CrewCertificateRow row, DateOnly today) =>
        row.Required && row.Status == CertificateStatus.Valid && ExpiresWithin(row, AheadDays, today);

    /// <summary>A medical request can give it, and none that will be on time is under way.</summary>
    public static bool CanRequest(CrewCertificateRow row) =>
        RenewalRules.PurposeCodeFor(row.Type.Code, null) is not null
        && (row.Status == CertificateStatus.Missing || row.ExpiresOn is not null)
        && row.Renewal?.Renewal != CertificateRenewal.InProgress;

    /// <summary>Expired ones too.</summary>
    private static bool ExpiresWithin(CrewCertificateRow row, int days, DateOnly today) => row.ExpiresOn <= today.AddDays(days);

    private static CrewCertificateRow RowOf(
        CertificateLine line, CrewCertificateType type, IReadOnlyCollection<WorkforceRequest> requests, DateOnly today)
    {
        // Any request for another medical service gives an Other Certificate, so none can be told to renew this one.
        var renewable = type.Code != StandardCrewRecords.OtherCode && (line.Certificate is null || line.Certificate.ExpiresOn is not null);
        return new CrewCertificateRow(
            type, line.Status, line.Certificate?.IssuedOn, line.Certificate?.ExpiresOn, line.Required, line.IsCritical, line.ToBeConfirmed,
            renewable ? RenewalOf(type.Code, line.Certificate?.ExpiresOn, requests, today) : null);
    }
}
