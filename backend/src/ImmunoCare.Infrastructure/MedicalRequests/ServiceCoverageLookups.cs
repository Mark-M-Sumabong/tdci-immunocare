using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>Step 2's choices, all within the current client (DbContext filters).</summary>
internal sealed class ServiceCoverageLookups(ImmunoCareDbContext db) : IServiceCoverageLookups
{
    public async Task<IReadOnlyList<ServiceTypeOption>> ListServiceTypesAsync(CancellationToken cancellationToken) =>
        await db.MedicalServiceTypes.AsNoTracking()
            .Where(s => s.IsActive)
            .OrderBy(s => s.SortOrder).ThenBy(s => s.Name)
            .Select(s => new ServiceTypeOption(s.Id, s.Code, s.Name, s.Description, s.RequiresOtherText))
            .ToListAsync(cancellationToken);

    public Task<IReadOnlyList<PackageOption>> ListPackagesAsync(PackageQuery query, CancellationToken cancellationToken) =>
        ServiceCoverageQueries.ValidPackagesAsync(db, query.PurposeId, query.ServiceTypeIds, cancellationToken);

    public async Task<PackageDetails?> GetPackageAsync(int packageId, CancellationToken cancellationToken) =>
        await db.MedicalPackages.AsNoTracking()
            .Where(p => p.Id == packageId)
            .Select(p => new PackageDetails(
                p.Id,
                p.Code,
                p.Name,
                p.Description,
                p.PurposeId,
                p.ServiceTypes.Select(s => s.ServiceTypeId).ToList(),
                p.Inclusions.OrderBy(i => i.SortOrder).ThenBy(i => i.Id).Select(i => new PackageInclusionView(i.Name, i.IsConditional)).ToList()))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<CoverageDefaultView?> GetCoverageDefaultAsync(int crewMemberId, int purposeId, CancellationToken cancellationToken)
    {
        if (!await db.CrewMembers.AnyAsync(c => c.Id == crewMemberId && c.IsActive, cancellationToken)
            || !await db.MedicalRequestPurposes.AnyAsync(p => p.Id == purposeId, cancellationToken))
        {
            return null;
        }

        var policies = await db.CoveragePolicies.AsNoTracking().ToListAsync(cancellationToken);
        return CoverageDefaultView.Of(CoverageDefault.From(policies, purposeId));
    }
}

/// <summary>The package recommendation stub on top of <see cref="PackageRecommendationRules"/>.</summary>
internal sealed class PackageRecommendationService(ImmunoCareDbContext db) : IPackageRecommendations
{
    public async Task<PackageRecommendation?> GetAsync(int crewMemberId, int purposeId, int? deploymentId, CancellationToken cancellationToken)
    {
        if (!await db.CrewMembers.AnyAsync(c => c.Id == crewMemberId && c.IsActive, cancellationToken))
        {
            return null;
        }

        var purposeCode = await db.MedicalRequestPurposes.Where(p => p.Id == purposeId).Select(p => p.Code).SingleOrDefaultAsync(cancellationToken);
        if (purposeCode is null)
        {
            return null;
        }

        if (deploymentId is { } deployment
            && !await db.CrewDeployments.AnyAsync(
                d => d.Id == deployment
                     && d.CrewMemberId == crewMemberId
                     && (d.Status == DeploymentStatus.Planned || d.Status == DeploymentStatus.Onboard),
                cancellationToken))
        {
            return null;
        }

        if (PackageRecommendationRules.PackageCodeFor(purposeCode) is not { } packageCode)
        {
            return PackageRecommendation.None;
        }

        var package = await db.MedicalPackages.AsNoTracking()
            .Where(p => p.Code == packageCode && p.IsActive && (p.PurposeId == null || p.PurposeId == purposeId))
            .Select(p => new PackageOption(p.Id, p.Code, p.Name, p.ServiceTypes.Select(s => s.ServiceTypeId).ToList()))
            .SingleOrDefaultAsync(cancellationToken);
        return PackageRecommendationRules.For(package);
    }
}
