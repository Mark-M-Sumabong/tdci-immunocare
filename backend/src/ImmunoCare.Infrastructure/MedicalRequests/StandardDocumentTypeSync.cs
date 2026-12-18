using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Adds the standard document types (<see cref="StandardDocumentTypes"/>) a client is missing, by code, and the
/// required types of a standard package that has none yet (section 13.5), and the standard required final documents
/// of a client that has none (medical-request-detail.md, section 13, F4). Rows a client has edited are never
/// changed. Runs after <see cref="StandardServiceCoverageSync"/> has added the packages, without a current client.
/// </summary>
internal static class StandardDocumentTypeSync
{
    public static async Task SyncClientAsync(ImmunoCareDbContext db, int clientId, CancellationToken cancellationToken)
    {
        var existing = await db.DocumentTypes.IgnoreQueryFilters()
            .Where(t => t.ClientId == clientId).Select(t => t.Code).ToListAsync(cancellationToken);
        db.DocumentTypes.AddRange(StandardDocumentTypes.All
            .Where(t => !existing.Contains(t.Code))
            .Select(t => new DocumentType { ClientId = clientId, Code = t.Code, Name = t.Name, SortOrder = t.SortOrder, Sensitivity = t.Sensitivity }));
        await db.SaveChangesAsync(cancellationToken);

        var packageCodes = StandardDocumentTypes.RequiredByPackage.Keys.ToList();
        var packages = await db.MedicalPackages.IgnoreQueryFilters()
            .Where(p => p.ClientId == clientId && packageCodes.Contains(p.Code))
            .Select(p => new { p.Id, p.Code })
            .ToListAsync(cancellationToken);
        var packageIds = packages.Select(p => p.Id).ToList();
        var configured = await db.PackageRequiredDocumentTypes.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId && packageIds.Contains(r.PackageId))
            .Select(r => r.PackageId).Distinct().ToListAsync(cancellationToken);
        var typeIds = await db.DocumentTypes.IgnoreQueryFilters()
            .Where(t => t.ClientId == clientId).ToDictionaryAsync(t => t.Code, t => t.Id, cancellationToken);

        foreach (var package in packages.Where(p => !configured.Contains(p.Id)))
        {
            // A package that already has required types is the client's own list: left as it is.
            db.PackageRequiredDocumentTypes.AddRange(StandardDocumentTypes.RequiredByPackage[package.Code]
                .Where(r => typeIds.ContainsKey(r.DocumentTypeCode))
                .Select(r => new PackageRequiredDocumentType
                {
                    ClientId = clientId, PackageId = package.Id, DocumentTypeId = typeIds[r.DocumentTypeCode], Level = r.Level, Condition = r.Condition,
                }));
        }

        await db.SaveChangesAsync(cancellationToken);

        // The required final documents (section 13, F4): only for a client with none yet; its own list is left as it is.
        if (await db.FinalDocumentRequirements.IgnoreQueryFilters().AnyAsync(r => r.ClientId == clientId, cancellationToken))
        {
            return;
        }

        var purposeCodes = StandardDocumentTypes.FinalRequirementsByPurpose.Keys.ToList();
        var purposes = await db.MedicalRequestPurposes.IgnoreQueryFilters()
            .Where(p => p.ClientId == clientId && purposeCodes.Contains(p.Code))
            .Select(p => new { p.Id, p.Code })
            .ToListAsync(cancellationToken);
        foreach (var purpose in purposes)
        {
            db.FinalDocumentRequirements.AddRange(StandardDocumentTypes.FinalRequirementsByPurpose[purpose.Code]
                .Where(r => typeIds.ContainsKey(r.DocumentTypeCode))
                .Select(r => new FinalDocumentRequirement
                {
                    ClientId = clientId, PurposeId = purpose.Id, DocumentTypeId = typeIds[r.DocumentTypeCode], ClearedOnly = r.ClearedOnly,
                }));
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
