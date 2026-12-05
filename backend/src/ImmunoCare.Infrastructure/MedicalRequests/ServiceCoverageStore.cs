using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Step 2 of drafts in the database. Like <see cref="MedicalRequestDraftStore"/>: every query is limited to the
/// current client by the DbContext's filters and to the current user's own drafts here, and the change history of
/// each save (including added and removed services) is written in the same transaction by the interceptor.
/// </summary>
internal sealed class ServiceCoverageStore(ImmunoCareDbContext db, ICurrentUser currentUser) : IServiceCoverageStore
{
    public async Task<ServiceCoverageFacts?> GetFactsAsync(int draftId, ParsedServiceCoverage parsed, CancellationToken cancellationToken)
    {
        var purposeId = await OwnRequests().Where(r => r.Id == draftId).Select(r => (int?)r.PurposeId).SingleOrDefaultAsync(cancellationToken);
        return purposeId is { } purpose
            ? await ServiceCoverageQueries.FactsAsync(db, purpose, parsed.ServiceTypeIds, parsed.PackageId, withPolicy: true, cancellationToken)
            : null;
    }

    public async Task<DraftUpdateOutcome> UpdateAsync(int draftId, uint version, ServiceCoverageDetails details, CancellationToken cancellationToken)
    {
        var request = await OwnRequests().Include(r => r.Services).SingleOrDefaultAsync(r => r.Id == draftId, cancellationToken);
        if (request is null)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.NotFound);
        }

        if (request.Stage != MedicalRequestStage.Draft)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.NotADraft);
        }

        if (request.Version != version)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion);
        }

        request.UpdateServiceCoverage(details);
        // The request row is always updated, even when only its services changed: the UPDATE carries
        // "WHERE xmin = version", so a save by someone else in between fails, and the version moves on.
        var entry = db.Entry(request);
        entry.Property(r => r.Version).OriginalValue = version;
        entry.Property(r => r.ModifiedAt).IsModified = true;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new DraftUpdateOutcome(DraftSaveOutcome.StaleVersion);
        }

        return new DraftUpdateOutcome(DraftSaveOutcome.Saved, new DraftSaved(request.Id, request.RequestNumber, request.Stage, request.Version));
    }

    public async Task<ServiceCoverageView?> GetViewAsync(int draftId, CancellationToken cancellationToken)
    {
        var draft = await OwnRequests().AsNoTracking()
            .Where(r => r.Id == draftId && r.Stage == MedicalRequestStage.Draft)
            .Select(r => new { r.PurposeId, r.PackageId, r.CoverageType, r.CompanySharePercent, r.CoverageOverriddenFromPolicy })
            .SingleOrDefaultAsync(cancellationToken);
        if (draft is null)
        {
            return null;
        }

        // Names are shown even for service types and packages deactivated since saving.
        var services = await (
                from s in db.MedicalRequestServices.AsNoTracking()
                where s.MedicalRequestId == draftId
                join t in db.MedicalServiceTypes on s.ServiceTypeId equals t.Id
                orderby t.SortOrder, t.Name
                select new { s.ServiceTypeId, t.Code, t.Name, t.RequiresOtherText, s.OtherText })
            .ToListAsync(cancellationToken);
        var package = draft.PackageId is { } packageId
            ? await db.MedicalPackages.AsNoTracking().Where(p => p.Id == packageId)
                .Select(p => new NamedReference(p.Id, p.Name)).SingleOrDefaultAsync(cancellationToken)
            : null;

        var otherText = services.FirstOrDefault(s => s.RequiresOtherText)?.OtherText;
        var stored = new ParsedServiceCoverage(
            ServiceCoverageMode.Advance,
            services.Select(s => s.ServiceTypeId).ToList(),
            otherText,
            draft.PackageId,
            draft.CoverageType,
            draft.CompanySharePercent);
        var facts = await ServiceCoverageQueries.FactsAsync(db, draft.PurposeId, stored.ServiceTypeIds, draft.PackageId, withPolicy: false, cancellationToken);

        return new ServiceCoverageView(
            services.Select(s => new SelectedServiceView(s.ServiceTypeId, s.Code, s.Name)).ToList(),
            otherText,
            package,
            draft.CoverageType,
            draft.CompanySharePercent,
            draft.CoverageOverriddenFromPolicy,
            ServiceCoverageValidator.IsComplete(stored, facts));
    }

    /// <summary>The current user's requests (none without a signed-in user).</summary>
    private IQueryable<MedicalRequest> OwnRequests()
    {
        var userId = currentUser.UserId;
        return db.MedicalRequests.Where(r => userId != null && r.CreatedBy == userId);
    }
}

/// <summary>Step 2 queries shared by the store and the lookups, all within the current client.</summary>
internal static class ServiceCoverageQueries
{
    /// <summary>What the Step 2 rules need to know about a selection, for a draft with this purpose.</summary>
    public static async Task<ServiceCoverageFacts> FactsAsync(
        ImmunoCareDbContext db,
        int purposeId,
        IReadOnlyList<int> serviceTypeIds,
        int? packageId,
        bool withPolicy,
        CancellationToken cancellationToken)
    {
        var activeTypes = await db.MedicalServiceTypes.AsNoTracking()
            .Where(s => serviceTypeIds.Contains(s.Id) && s.IsActive)
            .ToDictionaryAsync(s => s.Id, s => s.RequiresOtherText, cancellationToken);
        var package = packageId is { } id
            ? await db.MedicalPackages.AsNoTracking().Where(p => p.Id == id)
                .Select(p => new PackageFacts(p.Id, p.IsActive, p.PurposeId, p.ServiceTypes.Select(s => s.ServiceTypeId).ToList()))
                .SingleOrDefaultAsync(cancellationToken)
            : null;
        var anyValid = (await ValidPackagesAsync(db, purposeId, serviceTypeIds, cancellationToken)).Count > 0;
        var policy = withPolicy
            ? CoverageDefault.From(await db.CoveragePolicies.AsNoTracking().ToListAsync(cancellationToken), purposeId)
            : null;

        return new ServiceCoverageFacts(purposeId, activeTypes, package, anyValid, policy);
    }

    /// <summary>The packages valid for a purpose and selection (<see cref="MedicalPackage.IsValidFor"/>), by sort order.</summary>
    public static async Task<IReadOnlyList<PackageOption>> ValidPackagesAsync(
        ImmunoCareDbContext db,
        int purposeId,
        IReadOnlyList<int> serviceTypeIds,
        CancellationToken cancellationToken)
    {
        if (serviceTypeIds.Count == 0)
        {
            return [];
        }

        // Few packages per client: load the active candidates for the purpose and test their service types here.
        var candidates = await db.MedicalPackages.AsNoTracking()
            .Where(p => p.IsActive && (p.PurposeId == null || p.PurposeId == purposeId))
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new PackageOption(p.Id, p.Code, p.Name, p.ServiceTypes.Select(s => s.ServiceTypeId).ToList()))
            .ToListAsync(cancellationToken);
        return candidates
            .Where(p => MedicalPackage.IsValidFor(true, null, p.ServiceTypeIds, purposeId, serviceTypeIds))
            .ToList();
    }
}
