using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// What submission adds for process tracking (medical-request-process-tracking.md, D1, change C1): the request's
/// snapshot of its purpose's active definition, or the client's default. Runs inside the submission's transaction,
/// before its save. Without any definition (not expected: the start-up sync adds them) the standard steps are kept.
/// </summary>
internal static class ProcessSnapshots
{
    public static async Task AddAsync(ImmunoCareDbContext db, MedicalRequest request, CancellationToken cancellationToken)
    {
        if (await db.MedicalRequestProcessSnapshots.AnyAsync(s => s.MedicalRequestId == request.Id, cancellationToken))
        {
            return;
        }

        var definition = await db.ProcessDefinitions.AsNoTracking()
            .Where(d => d.IsActive && (d.PurposeId == request.PurposeId || d.PurposeId == null))
            .OrderBy(d => d.PurposeId == null)
            .Select(d => new
            {
                d.Id,
                d.Version,
                Steps = d.Steps.OrderBy(s => s.SortOrder)
                    .Select(s => new ProcessStep(s.Key, s.Name, s.ResponsibleRole, s.TargetWorkingDays, s.Description, s.StartsWhen))
                    .ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);

        db.MedicalRequestProcessSnapshots.Add(new MedicalRequestProcessSnapshot
        {
            ClientId = request.ClientId,
            MedicalRequestId = request.Id,
            ProcessDefinitionId = definition?.Id,
            DefinitionVersion = definition?.Version ?? 0,
            Steps = ProcessSnapshotJson.Write(definition?.Steps ?? StandardProcessDefinition.Steps),
        });
    }
}

/// <summary>The Process Tracking tab's reads (section 15). Scoped to the current client by the query filter.</summary>
internal sealed class ProcessTrackingStore(ImmunoCareDbContext db) : IProcessTrackingStore
{
    public async Task<ProcessTrackingData?> ReadAsync(int requestId, CancellationToken cancellationToken)
    {
        var row = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new
            {
                r.CreatedAt,
                Steps = db.MedicalRequestProcessSnapshots.Where(s => s.MedicalRequestId == r.Id).Select(s => s.Steps).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        return row is null ? null : new ProcessTrackingData(row.CreatedAt, row.Steps);
    }

    /// <summary>One query for every user (no N+1): each user's role names in the current client, sorted.</summary>
    public async Task<IReadOnlyDictionary<int, IReadOnlyList<string>>> UserRoleNamesAsync(
        IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        var rows = await db.UserRoles.AsNoTracking()
            .Where(ur => ids.Contains(ur.UserId))
            .Select(ur => new { ur.UserId, ur.Role!.Name })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.UserId).ToDictionary(
            g => g.Key,
            g => (IReadOnlyList<string>)g.Select(r => r.Name).Distinct().Order(StringComparer.Ordinal).ToList());
    }
}
