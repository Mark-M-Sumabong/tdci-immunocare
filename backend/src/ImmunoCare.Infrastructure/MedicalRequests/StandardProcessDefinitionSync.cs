using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Adds the standard process definition (medical-request-process-tracking.md, D1) a client is missing: its default
/// (no purpose) and one per <see cref="StandardProcessDefinition.PurposeCodes"/>, version 1, active, flagged for
/// business review. A client that already has a definition for a purpose (any version) keeps its own. Runs after the
/// purposes are added, without a current client.
/// </summary>
internal static class StandardProcessDefinitionSync
{
    public static async Task SyncClientAsync(ImmunoCareDbContext db, int clientId, CancellationToken cancellationToken)
    {
        var existing = await db.ProcessDefinitions.IgnoreQueryFilters()
            .Where(d => d.ClientId == clientId).Select(d => d.PurposeId).Distinct().ToListAsync(cancellationToken);
        var purposes = await db.MedicalRequestPurposes.IgnoreQueryFilters()
            .Where(p => p.ClientId == clientId && StandardProcessDefinition.PurposeCodes.Contains(p.Code))
            .Select(p => (int?)p.Id)
            .ToListAsync(cancellationToken);

        foreach (var purposeId in purposes.Prepend(null).Where(id => !existing.Contains(id)))
        {
            db.ProcessDefinitions.Add(new ProcessDefinition
            {
                ClientId = clientId,
                PurposeId = purposeId,
                Version = 1,
                IsActive = true,
                NeedsBusinessReview = true,
                Steps = StandardProcessDefinition.Steps.Select((s, i) => new ProcessDefinitionStep
                {
                    ClientId = clientId,
                    SortOrder = i + 1,
                    Key = s.Key,
                    Name = s.Name,
                    ResponsibleRole = s.ResponsibleRole,
                    TargetWorkingDays = s.TargetWorkingDays,
                    Description = s.Description,
                    StartsWhen = s.StartsWhen,
                }).ToList(),
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
