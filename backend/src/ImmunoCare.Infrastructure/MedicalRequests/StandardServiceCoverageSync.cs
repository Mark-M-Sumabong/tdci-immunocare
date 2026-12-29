using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.CrewRecords;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Adds the standard service types and packages (<see cref="StandardServiceCoverage"/>) a client is missing, by code.
/// Runs without a current client, so it selects each client's rows explicitly. Step 4's document types follow
/// (<see cref="StandardDocumentTypeSync"/>).
/// </summary>
internal sealed class StandardServiceCoverageSync(ImmunoCareDbContext db) : IStandardServiceCoverageSync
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
        var existingTypes = await db.MedicalServiceTypes.IgnoreQueryFilters()
            .Where(s => s.ClientId == clientId).Select(s => s.Code).ToListAsync(cancellationToken);
        db.MedicalServiceTypes.AddRange(StandardServiceCoverage.ServiceTypes
            .Where(s => !existingTypes.Contains(s.Code))
            .Select(s => new MedicalServiceType
            {
                ClientId = clientId,
                Code = s.Code,
                Name = s.Name,
                Description = s.Description,
                RequiresOtherText = s.RequiresOtherText,
                SortOrder = s.SortOrder,
            }));
        await db.SaveChangesAsync(cancellationToken);

        var existingPackages = await db.MedicalPackages.IgnoreQueryFilters()
            .Where(p => p.ClientId == clientId).Select(p => p.Code).ToListAsync(cancellationToken);
        var missing = StandardServiceCoverage.Packages.Where(p => !existingPackages.Contains(p.Code)).ToList();
        if (missing.Count > 0)
        {
            await AddPackagesAsync(clientId, missing, cancellationToken);
        }

        // Step 4: the document types, and what the standard packages require (they need the packages first).
        await StandardDocumentTypeSync.SyncClientAsync(db, clientId, cancellationToken);

        // Crew Medical Records: the certificate types, their requirements and the update reasons.
        await StandardCrewRecordSync.SyncClientAsync(db, clientId, cancellationToken);
    }

    private async Task AddPackagesAsync(int clientId, List<StandardPackage> missing, CancellationToken cancellationToken)
    {
        var typeIds = await db.MedicalServiceTypes.IgnoreQueryFilters()
            .Where(s => s.ClientId == clientId).ToDictionaryAsync(s => s.Code, s => s.Id, cancellationToken);
        var purposeIds = await db.MedicalRequestPurposes.IgnoreQueryFilters()
            .Where(p => p.ClientId == clientId).ToDictionaryAsync(p => p.Code, p => p.Id, cancellationToken);
        foreach (var standard in missing)
        {
            // A package whose purpose or service types the client doesn't have (renamed codes) is skipped.
            int? purposeId = null;
            if (standard.PurposeCode is { } purposeCode)
            {
                if (!purposeIds.TryGetValue(purposeCode, out var id))
                {
                    continue;
                }

                purposeId = id;
            }

            if (!standard.ServiceTypeCodes.All(typeIds.ContainsKey))
            {
                continue;
            }

            db.MedicalPackages.Add(new MedicalPackage
            {
                ClientId = clientId,
                Code = standard.Code,
                Name = standard.Name,
                PurposeId = purposeId,
                SortOrder = standard.SortOrder,
                TypicalTurnaroundWorkingDays = standard.TypicalTurnaroundWorkingDays,
                ServiceTypes = standard.ServiceTypeCodes
                    .Select(code => new MedicalPackageServiceType { ClientId = clientId, ServiceTypeId = typeIds[code] })
                    .ToList(),
                Inclusions = standard.Inclusions
                    .Select((inclusion, index) => new MedicalPackageInclusion
                    {
                        ClientId = clientId, Name = inclusion.Name, IsConditional = inclusion.IsConditional, Kind = inclusion.Kind,
                        SortOrder = (index + 1) * 10,
                    })
                    .ToList(),
            });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
