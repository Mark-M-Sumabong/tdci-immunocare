using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.CrewRecords;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Workforce;

/// <summary>
/// Workforce Readiness' reads (workforce-readiness.md, section 7). EF queries, so the client filter scopes every table to
/// the session's company. They only fetch: every rule is in <see cref="WorkforceRules"/> and <see cref="WorkforceBoard"/>.
/// </summary>
internal sealed class WorkforceStore(ImmunoCareDbContext db) : IWorkforceStore
{
    private static readonly MedicalRequestStage[] Open = [.. WorkforceRequest.OpenStages];

    public async Task<WorkforceData> LoadAsync(int clientId, int? crewId, CancellationToken cancellationToken)
    {
        // The other reads take the whole company and are matched to the active crew here. Asking the database for "active
        // crew only" each time made it walk the crew list for every row until its statistics caught up.
        var crew = await db.CrewMembers.AsNoTracking()
            .Where(c => c.IsActive && (crewId == null || c.Id == crewId))
            .Select(c => new { c.Id, c.EmployeeNumber, c.FamilyName, c.GivenName, c.Position })
            .ToListAsync(cancellationToken);
        var profiles = await db.CrewMedicalProfiles.AsNoTracking()
            .Where(p => crewId == null || p.CrewMemberId == crewId)
            .ToDictionaryAsync(p => p.CrewMemberId, cancellationToken);
        var deployments = (await db.CrewDeployments.AsNoTracking()
                .Where(d => (d.Status == DeploymentStatus.Planned || d.Status == DeploymentStatus.Onboard) && (crewId == null || d.CrewMemberId == crewId))
                .Select(d => new { d.CrewMemberId, d.Status, Planned = new PlannedDeployment(d.Id, new NamedReference(d.VesselId, d.Vessel.Name), d.Position, d.JoiningDate) })
                .ToListAsync(cancellationToken))
            .ToLookup(d => d.CrewMemberId);
        var requests = await (
                from r in db.MedicalRequests.AsNoTracking()
                where Open.Contains(r.Stage) && (crewId == null || r.CrewMemberId == crewId)
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                select new { r.CrewMemberId, Request = new WorkforceRequest(r.Id, r.Stage, p.Code, r.TargetCompletionDate) })
            .ToListAsync(cancellationToken);
        var settings = await db.Clients.AsNoTracking()
            .Where(c => c.Id == clientId)
            .Select(c => new { c.ReadinessTargetPercent, c.ReadinessMarginDays })
            .SingleAsync(cancellationToken);
        return new WorkforceData(
            [.. crew.Select(c => new WorkforceCrewRow(
                c.Id, c.EmployeeNumber, c.FamilyName, c.GivenName, c.Position,
                profiles.GetValueOrDefault(c.Id)?.Facts,
                // The records hub shows the same one.
                deployments[c.Id].Where(d => d.Status == DeploymentStatus.Onboard)
                    .OrderBy(d => d.Planned.JoiningDate).ThenBy(d => d.Planned.Id).FirstOrDefault()?.Planned.Vessel,
                [.. deployments[c.Id].Where(d => d.Status == DeploymentStatus.Planned).Select(d => d.Planned)]))],
            requests.ToLookup(r => r.CrewMemberId, r => r.Request),
            await db.CrewCertificateTypes.AsNoTracking().ToListAsync(cancellationToken),
            settings.ReadinessTargetPercent,
            settings.ReadinessMarginDays);
    }

    public async Task<IReadOnlyDictionary<int, WorkforceRecords>> RecordsAsync(
        int clientId, IReadOnlyCollection<int> crewIds, CancellationToken cancellationToken)
    {
        var ids = crewIds.ToList();
        var certificates = (await db.CrewCertificates.AsNoTracking()
                .Where(c => c.State == CertificateState.Current && ids.Contains(c.CrewMemberId))
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.CrewMemberId);
        var rules = await CrewRecordRules.ReadAsync(db, clientId, cancellationToken);
        var requirements = await CrewProfiles.RequirementsAsync(db, clientId, ids, rules, cancellationToken);
        return ids.ToDictionary(id => id, id => new WorkforceRecords([.. certificates[id]], requirements[id]));
    }

    public async Task<IReadOnlyDictionary<int, string>> OpenableAsync(
        IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var ids = requestIds.ToList();
        return await (await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken))
            .Where(r => ids.Contains(r.Id))
            .ToDictionaryAsync(r => r.Id, r => r.SubmissionNumber ?? r.RequestNumber, cancellationToken);
    }

    public async Task<WorkforceFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken) => new(
        await db.Vessels.AsNoTracking()
            .Where(v => v.IsActive)
            .OrderBy(v => v.Name).ThenBy(v => v.Id)
            .Select(v => new NamedReference(v.Id, v.Name))
            .ToListAsync(cancellationToken),
        await db.CrewMembers.AsNoTracking()
            .Where(c => c.IsActive)
            .Select(c => c.Position)
            .Distinct()
            .OrderBy(p => p)
            .ToListAsync(cancellationToken));
}
