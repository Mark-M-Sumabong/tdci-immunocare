using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Writes a request's cost estimate snapshot (medical-request-cost-tab.md, C2, E3) inside the action's transaction,
/// after its save: Submit, Approve, and a Reschedule that moves the request to another clinic. The rows come from
/// <see cref="CostEstimateSnapshots"/>. A clinic without prices gives an empty, incomplete snapshot; only a database
/// failure throws, and then the action is never committed. Reads name the client explicitly, so they work inside an
/// action (with a current client) and in the start-up backfill (without one).
/// </summary>
internal static class CostEstimates
{
    public static Task WriteOnSubmitAsync(ImmunoCareDbContext db, MedicalRequest request, DateTimeOffset at, int by, CancellationToken cancellationToken) =>
        WriteAsync(db, request, at, by, CostEstimateSnapshots.OnSubmit, cancellationToken);

    public static Task WriteOnApproveAsync(ImmunoCareDbContext db, MedicalRequest request, DateTimeOffset at, int by, CancellationToken cancellationToken) =>
        WriteAsync(db, request, at, by, CostEstimateSnapshots.OnApprove, cancellationToken);

    /// <summary>Nothing is written when the clinic is the estimate's own, or the request has no estimate.</summary>
    public static Task WriteOnRescheduleAsync(ImmunoCareDbContext db, MedicalRequest request, DateTimeOffset at, int by, CancellationToken cancellationToken) =>
        WriteAsync(db, request, at, by, CostEstimateSnapshots.OnClinicChanged, cancellationToken);

    /// <summary>
    /// Adds the snapshot of a coverage change (request actions, decision 6); the caller's save writes it with the edit.
    /// Nothing without an estimate.
    /// </summary>
    public static async Task AddOnCoverageChangedAsync(ImmunoCareDbContext db, MedicalRequest request, DateTimeOffset at, int by, CancellationToken cancellationToken)
    {
        var current = await db.MedicalRequestCostEstimates
            .Include(e => e.Items)
            .SingleOrDefaultAsync(e => e.ClientId == request.ClientId && e.MedicalRequestId == request.Id && e.IsCurrent, cancellationToken);
        if (request.CoverageType is { } coverage
            && CostEstimateSnapshots.OnCoverageChanged(current, coverage, request.CompanySharePercent, request.CoverageOverriddenFromPolicy, at, by) is { } estimate)
        {
            db.MedicalRequestCostEstimates.Add(estimate);
        }
    }

    private static async Task WriteAsync(
        ImmunoCareDbContext db,
        MedicalRequest request,
        DateTimeOffset at,
        int by,
        Func<CostEstimateInput, MedicalRequestCostEstimate?, MedicalRequestCostEstimate?> take,
        CancellationToken cancellationToken)
    {
        var current = await CurrentAsync(db, request.ClientId, request.Id, cancellationToken);
        var pricedOn = await DateOnAsync(db, request.ClientId, at, cancellationToken);
        var input = await InputAsync(db, Facts.Of(request), pricedOn, at, by, cancellationToken);
        if (take(input, current) is { } estimate)
        {
            db.MedicalRequestCostEstimates.Add(estimate);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>The request's current snapshot, tracked, so taking the next one can mark it as no longer current.</summary>
    public static Task<MedicalRequestCostEstimate?> CurrentAsync(ImmunoCareDbContext db, int clientId, int requestId, CancellationToken cancellationToken) =>
        db.MedicalRequestCostEstimates.IgnoreQueryFilters()
            .Where(e => e.ClientId == clientId && e.MedicalRequestId == requestId && e.IsCurrent)
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>The date of a moment on the client's calendar: the prices of that day apply (C1).</summary>
    public static async Task<DateOnly> DateOnAsync(ImmunoCareDbContext db, int clientId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        var zone = await ZoneAsync(db, clientId, cancellationToken);
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
    }

    public static async Task<TimeZoneInfo> ZoneAsync(ImmunoCareDbContext db, int clientId, CancellationToken cancellationToken) =>
        TimeZoneInfo.FindSystemTimeZoneById(
            await db.Clients.AsNoTracking().Where(c => c.Id == clientId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken));

    /// <summary>What a snapshot needs to know about the request.</summary>
    public sealed record Facts(
        int ClientId,
        int RequestId,
        int PurposeId,
        int? ClinicId,
        int? PackageId,
        CoverageType? CoverageType,
        int? CompanySharePercent,
        bool CoverageOverriddenFromPolicy)
    {
        public static Facts Of(MedicalRequest r) =>
            new(r.ClientId, r.Id, r.PurposeId, r.ClinicId, r.PackageId, r.CoverageType, r.CompanySharePercent, r.CoverageOverriddenFromPolicy);
    }

    /// <summary>The clinic's prices on the date for the package, the policy's terms, and the request's coverage.</summary>
    public static async Task<CostEstimateInput> InputAsync(
        ImmunoCareDbContext db, Facts request, DateOnly pricedOn, DateTimeOffset at, int? by, CancellationToken cancellationToken)
    {
        var clinicName = request.ClinicId is { } clinicId
            ? await db.Clinics.IgnoreQueryFilters().AsNoTracking()
                .Where(c => c.ClientId == request.ClientId && c.Id == clinicId).Select(c => c.Name).SingleOrDefaultAsync(cancellationToken)
            : null;
        var policies = await db.CoveragePolicies.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.ClientId == request.ClientId)
            .ToListAsync(cancellationToken);
        var policy = CoveragePolicy.Resolve(policies, request.PurposeId);

        return new CostEstimateInput(
            request.ClientId,
            request.RequestId,
            request.ClinicId,
            clinicName,
            request.PackageId,
            request.CoverageType,
            request.CompanySharePercent,
            request.CoverageOverriddenFromPolicy,
            policy is null ? CostPolicyTerms.None : new CostPolicyTerms(policy.Id, policy.Name, policy.Version, policy.LimitPerRequest),
            await LinesAsync(db, request, pricedOn, cancellationToken),
            pricedOn,
            at,
            by);
    }

    private static async Task<CostEstimateLines> LinesAsync(ImmunoCareDbContext db, Facts request, DateOnly pricedOn, CancellationToken cancellationToken)
    {
        if (request.PackageId is not { } packageId)
        {
            return CostEstimateLines.Empty;
        }

        var inclusions = await db.MedicalPackageInclusions.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.ClientId == request.ClientId && i.PackageId == packageId)
            .Select(i => new CostInclusionFacts(i.Id, i.Name, i.IsConditional, i.SortOrder))
            .ToListAsync(cancellationToken);
        if (request.ClinicId is not { } clinicId)
        {
            return new CostEstimateLines([], inclusions.Count);
        }

        var items = await db.ClinicPriceListItems.IgnoreQueryFilters().AsNoTracking()
            .Where(i => i.ClientId == request.ClientId && i.ClinicId == clinicId && i.PackageId == packageId)
            .Where(i => i.EffectiveFrom <= pricedOn && (i.EffectiveTo == null || i.EffectiveTo > pricedOn))
            .Include(i => i.CoveredInclusions)
            .ToListAsync(cancellationToken);
        try
        {
            return CostEstimateBuilder.Lines(packageId, inclusions, items, pricedOn);
        }
        catch (InvalidOperationException)
        {
            // A price list in more than one currency can't be added up (conversion is out of scope). The estimate is
            // left unpriced rather than blocking the action (C2: never blocks an action).
            return new CostEstimateLines([], inclusions.Count);
        }
    }
}

/// <summary>
/// Gives every submitted request with a package and no estimate its snapshot (Q8), marked <c>Backfilled</c>: the
/// prices of its approval date, frozen there, or of its submission date when it wasn't approved. Runs at start-up,
/// after the migrations, without a current client; only adds what is missing, so running it again changes nothing.
/// </summary>
internal sealed class CostEstimateBackfill(ImmunoCareDbContext db, ILogger<CostEstimateBackfill> logger) : ICostEstimateBackfill
{
    private const int BatchSize = 200;

    public async Task<CostBackfillResult> RunAsync(CancellationToken cancellationToken)
    {
        var added = 0;
        var withoutPackage = 0;
        var clientIds = await db.Clients.AsNoTracking().OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(cancellationToken);
        foreach (var clientId in clientIds)
        {
            var missing = await db.MedicalRequests.IgnoreQueryFilters().AsNoTracking()
                .Where(r => r.ClientId == clientId && r.Stage != MedicalRequestStage.Draft)
                .Where(r => !db.MedicalRequestCostEstimates.IgnoreQueryFilters().Any(e => e.ClientId == r.ClientId && e.MedicalRequestId == r.Id))
                .OrderBy(r => r.Id)
                .Select(r => new { r.Id, r.PackageId })
                .ToListAsync(cancellationToken);
            withoutPackage += missing.Count(r => r.PackageId is null);
            var toPrice = missing.Where(r => r.PackageId is not null).Select(r => r.Id).ToList();
            if (toPrice.Count == 0)
            {
                continue;
            }

            var zone = await CostEstimates.ZoneAsync(db, clientId, cancellationToken);
            foreach (var batch in toPrice.Chunk(BatchSize))
            {
                var requests = await db.MedicalRequests.IgnoreQueryFilters().AsNoTracking()
                    .Where(r => r.ClientId == clientId && batch.Contains(r.Id))
                    .Select(r => new
                    {
                        Facts = new CostEstimates.Facts(
                            r.ClientId, r.Id, r.PurposeId, r.ClinicId, r.PackageId, r.CoverageType, r.CompanySharePercent, r.CoverageOverriddenFromPolicy),
                        r.RequestedAt,
                        r.CreatedAt,
                    })
                    .ToListAsync(cancellationToken);
                var approvals = await db.MedicalRequestStatusHistory.IgnoreQueryFilters().AsNoTracking()
                    .Where(h => h.ClientId == clientId && batch.Contains(h.MedicalRequestId) && h.ToStatus == MedicalRequestStage.Approved)
                    .GroupBy(h => h.MedicalRequestId)
                    .Select(g => new { RequestId = g.Key, At = g.Min(h => h.ChangedAt) })
                    .ToDictionaryAsync(a => a.RequestId, a => a.At, cancellationToken);

                foreach (var request in requests)
                {
                    DateTimeOffset? approvedAt = approvals.TryGetValue(request.Facts.RequestId, out var approval) ? approval : null;
                    var at = approvedAt ?? request.RequestedAt ?? request.CreatedAt;
                    var pricedOn = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(at, zone).DateTime);
                    var input = await CostEstimates.InputAsync(db, request.Facts, pricedOn, at, null, cancellationToken);
                    db.MedicalRequestCostEstimates.Add(CostEstimateSnapshots.Backfilled(input, approvedAt));
                    added++;
                }

                await db.SaveChangesAsync(cancellationToken);
                db.ChangeTracker.Clear();
            }
        }

        if (added > 0)
        {
            // Counts only: never a request, crew member or client name.
            logger.LogInformation("Cost estimates backfilled: {Added} added, {WithoutPackage} requests without a package.", added, withoutPackage);
        }

        return new CostBackfillResult(added, withoutPackage);
    }
}
