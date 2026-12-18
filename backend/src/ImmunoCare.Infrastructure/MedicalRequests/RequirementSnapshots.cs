using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// What submission adds for document verification (medical-request-document-verification.md, D1 and D2): the
/// request's requirements snapshot, evaluated with <see cref="RequirementSnapshotBuilder"/>, and Pending Review on its
/// included request-creation documents. Runs inside the submission's transaction, before its save.
/// </summary>
internal static class RequirementSnapshots
{
    public static async Task AddAsync(ImmunoCareDbContext db, MedicalRequest request, CancellationToken cancellationToken)
    {
        if (await db.MedicalRequestDocumentRequirements.AnyAsync(r => r.MedicalRequestId == request.Id, cancellationToken))
        {
            return;
        }

        if (request.PackageId is { } packageId)
        {
            var rules = await db.PackageRequiredDocumentTypes.AsNoTracking()
                .Where(r => r.PackageId == packageId)
                .Select(r => new RequirementRuleFacts(r.DocumentTypeId, r.Level, r.Condition, r.DocumentType.SortOrder))
                .ToListAsync(cancellationToken);
            var inputs = await InputsAsync(db, request, cancellationToken);
            db.MedicalRequestDocumentRequirements.AddRange(RequirementSnapshotBuilder.Build(rules, inputs).Select(row => new MedicalRequestDocumentRequirement
            {
                ClientId = request.ClientId,
                MedicalRequestId = request.Id,
                DocumentTypeId = row.DocumentTypeId,
                Level = row.Level,
                Condition = row.Condition,
                Evaluation = row.Evaluation,
                SortOrder = row.SortOrder,
            }));
        }

        var documents = await db.MedicalRequestAttachments
            .Where(a => a.MedicalRequestId == request.Id && a.IncludeInRequest && a.DeletedAt == null && a.Stage == DocumentStage.RequestCreation)
            .ToListAsync(cancellationToken);
        foreach (var document in documents)
        {
            document.StartReview();
        }
    }

    /// <summary>The condition inputs (D1): codes as stored, the vessel's flag through the deployment; vessel type and age are unknown.</summary>
    private static async Task<RequirementInputs> InputsAsync(ImmunoCareDbContext db, MedicalRequest request, CancellationToken cancellationToken)
    {
        var purpose = await db.MedicalRequestPurposes.AsNoTracking()
            .Where(p => p.Id == request.PurposeId).Select(p => p.Code).SingleOrDefaultAsync(cancellationToken);
        var package = await db.MedicalPackages.AsNoTracking()
            .Where(p => p.Id == request.PackageId).Select(p => p.Code).SingleOrDefaultAsync(cancellationToken);
        var serviceTypeIds = request.Services.Select(s => s.ServiceTypeId).ToList();
        if (serviceTypeIds.Count == 0)
        {
            serviceTypeIds = await db.MedicalRequestServices.AsNoTracking()
                .Where(s => s.MedicalRequestId == request.Id).Select(s => s.ServiceTypeId).ToListAsync(cancellationToken);
        }

        var services = await db.MedicalServiceTypes.AsNoTracking()
            .Where(t => serviceTypeIds.Contains(t.Id)).Select(t => t.Code).ToListAsync(cancellationToken);
        var flag = request.DeploymentId is { } deploymentId
            ? await db.CrewDeployments.AsNoTracking()
                .Where(d => d.Id == deploymentId).Select(d => d.Vessel.FlagState).SingleOrDefaultAsync(cancellationToken)
            : null;
        return new RequirementInputs(purpose, package, services, request.Priority.ToString(), flag);
    }
}
