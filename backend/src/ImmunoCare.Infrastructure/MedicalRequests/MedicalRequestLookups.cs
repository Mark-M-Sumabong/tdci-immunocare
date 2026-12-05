using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>Step 1's choices, from the current client's data only (the DbContext's query filters).</summary>
internal sealed class MedicalRequestLookups(ImmunoCareDbContext db) : IMedicalRequestLookups
{
    public async Task<CrewPage> SearchCrewAsync(CrewSearch search, CancellationToken cancellationToken)
    {
        var crew = db.CrewMembers.AsNoTracking().Where(c => c.IsActive);
        if (search.Text is { } text)
        {
            var pattern = LikePattern.Contains(text);
            crew = crew.Where(c => EF.Functions.ILike(c.FamilyName + ", " + c.GivenName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(c.GivenName + " " + c.FamilyName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(c.EmployeeNumber, pattern, LikePattern.Escape));
        }

        // One row more than the page tells whether another page exists, without counting.
        var rows = await crew
            .OrderBy(c => c.FamilyName).ThenBy(c => c.GivenName).ThenBy(c => c.Id)
            .Skip((search.Page - 1) * search.PageSize)
            .Take(search.PageSize + 1)
            .Select(c => new { c.Id, c.EmployeeNumber, c.FamilyName, c.GivenName, c.Position })
            .ToListAsync(cancellationToken);

        var items = rows.Take(search.PageSize)
            .Select(c => new CrewOption(
                c.Id, c.EmployeeNumber, c.FamilyName, c.GivenName, c.Position,
                MedicalRequestDisplay.CrewMember(c.FamilyName, c.GivenName, c.EmployeeNumber)))
            .ToList();
        return new CrewPage(items, search.Page, search.PageSize, rows.Count > search.PageSize);
    }

    public async Task<IReadOnlyList<LookupOption>> ListPurposesAsync(CancellationToken cancellationToken) =>
        await db.MedicalRequestPurposes.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new LookupOption(p.Id, p.Code, p.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<LookupOption>> ListRequestingUnitsAsync(CancellationToken cancellationToken) =>
        await db.RequestingUnits.AsNoTracking()
            .Where(u => u.IsActive)
            .OrderBy(u => u.SortOrder).ThenBy(u => u.Name)
            .Select(u => new LookupOption(u.Id, u.Code, u.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<DeploymentOption>> ListDeploymentsAsync(int crewMemberId, CancellationToken cancellationToken)
    {
        var rows = await db.CrewDeployments.AsNoTracking()
            .Where(d => d.CrewMemberId == crewMemberId
                        && d.CrewMember.IsActive
                        && (d.Status == DeploymentStatus.Planned || d.Status == DeploymentStatus.Onboard))
            .OrderBy(d => d.JoiningDate).ThenBy(d => d.Id)
            .Select(d => new { d.Id, VesselName = d.Vessel.Name, d.Position, d.JoiningDate, d.Status })
            .ToListAsync(cancellationToken);

        return rows
            .Select(d => new DeploymentOption(
                d.Id, d.VesselName, d.Position, d.JoiningDate, d.Status,
                MedicalRequestDisplay.Deployment(d.VesselName, d.Status, d.JoiningDate)))
            .ToList();
    }
}

/// <summary>The static recommendation rules, for a crew member and purpose visible in the current client.</summary>
internal sealed class MedicalRequestRecommendationService(ImmunoCareDbContext db) : IMedicalRequestRecommendations
{
    public async Task<Recommendation?> GetAsync(int crewMemberId, int purposeId, CancellationToken cancellationToken)
    {
        if (!await db.CrewMembers.AnyAsync(c => c.Id == crewMemberId && c.IsActive, cancellationToken))
        {
            return null;
        }

        var purposeCode = await db.MedicalRequestPurposes
            .Where(p => p.Id == purposeId)
            .Select(p => p.Code)
            .SingleOrDefaultAsync(cancellationToken);
        return purposeCode is null ? null : RecommendationRules.For(purposeCode);
    }
}
