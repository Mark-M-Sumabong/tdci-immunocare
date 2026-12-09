using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Adds the standard document types (<see cref="StandardDocumentTypes"/>) a client is missing, by code, and the
/// required types of a standard package that has none yet (section 13.5). Rows a client has edited are never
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
                .Where(typeIds.ContainsKey)
                .Select(code => new PackageRequiredDocumentType { ClientId = clientId, PackageId = package.Id, DocumentTypeId = typeIds[code] }));
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
