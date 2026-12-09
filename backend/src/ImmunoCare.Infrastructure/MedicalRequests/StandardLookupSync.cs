using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Adds the standard purposes, requesting units, reschedule reasons and waive reasons (<see cref="StandardLookups"/>) a client is missing, by code.
/// Existing rows are never changed. Runs without a current client, so it selects each client's rows explicitly.
/// </summary>
internal sealed class StandardLookupSync(ImmunoCareDbContext db) : IStandardLookupSync
{
    public async Task SyncAllClientsAsync(CancellationToken cancellationToken)
    {
        var clientIds = await db.Clients.OrderBy(c => c.Id).Select(c => c.Id).ToListAsync(cancellationToken);
        foreach (var clientId in clientIds)
        {
            await SyncClientAsync(clientId, cancellationToken);
        }
    }

    public async Task SyncClientAsync(int clientId, CancellationToken cancellationToken)
    {
        var purposeCodes = await db.MedicalRequestPurposes.IgnoreQueryFilters()
            .Where(p => p.ClientId == clientId).Select(p => p.Code).ToListAsync(cancellationToken);
        var unitCodes = await db.RequestingUnits.IgnoreQueryFilters()
            .Where(u => u.ClientId == clientId).Select(u => u.Code).ToListAsync(cancellationToken);
        var reasonCodes = await db.RescheduleReasons.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId).Select(r => r.Code).ToListAsync(cancellationToken);
        var waiveCodes = await db.WaiveReasons.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId).Select(r => r.Code).ToListAsync(cancellationToken);

        db.MedicalRequestPurposes.AddRange(StandardLookups.Purposes
            .Where(p => !purposeCodes.Contains(p.Code))
            .Select(p => new MedicalRequestPurpose
            {
                ClientId = clientId, Code = p.Code, Name = p.Name, ReportingType = p.ReportingType, SortOrder = p.SortOrder,
            }));
        db.RequestingUnits.AddRange(StandardLookups.RequestingUnits
            .Where(u => !unitCodes.Contains(u.Code))
            .Select(u => new RequestingUnit { ClientId = clientId, Code = u.Code, Name = u.Name, SortOrder = u.SortOrder }));
        db.RescheduleReasons.AddRange(StandardLookups.RescheduleReasons
            .Where(r => !reasonCodes.Contains(r.Code))
            .Select(r => new RescheduleReason { ClientId = clientId, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder }));
        db.WaiveReasons.AddRange(StandardLookups.WaiveReasons
            .Where(r => !waiveCodes.Contains(r.Code))
            .Select(r => new WaiveReason { ClientId = clientId, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder }));

        await db.SaveChangesAsync(cancellationToken);
    }
}
