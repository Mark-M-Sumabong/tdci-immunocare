using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Domain.Messaging;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Approvals;

/// <summary>
/// An edit's reads and its change (medical-request-actions.md, Part 2, decisions 5 and 6). The change request's session
/// and this store share the scope's DbContext, so what is applied here is part of that session's transaction, under its
/// lock on the request. Every query is limited to the current client by the query filter.
/// </summary>
internal sealed class RequestEditStore(ImmunoCareDbContext db) : IRequestEditStore
{
    public async Task<EditableRequest?> FindAsync(int requestId, CancellationToken cancellationToken)
    {
        var row = await (
                from r in db.MedicalRequests.AsNoTracking()
                where r.Id == requestId
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                select new
                {
                    Request = r,
                    CrewName = r.CrewMember.FamilyName + ", " + r.CrewMember.GivenName,
                    PurposeName = p.Name,
                    p.SlaTargetWorkingDays,
                    PackageName = db.MedicalPackages.Where(k => k.Id == r.PackageId).Select(k => k.Name).FirstOrDefault(),
                    ClinicName = r.Clinic == null ? null : r.Clinic.Name,
                    ApprovedAt = db.MedicalRequestStatusHistory
                        .Where(h => h.MedicalRequestId == r.Id && h.ToStatus == MedicalRequestStage.Approved)
                        .Min(h => (DateTimeOffset?)h.ChangedAt),
                })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var policies = await db.CoveragePolicies.AsNoTracking().ToListAsync(cancellationToken);
        var request = row.Request;
        return new EditableRequest(
            request.Id,
            request.Stage,
            request.Version,
            request.Priority,
            request.RequestingUnitId,
            request.DeploymentId,
            request.Remarks,
            request.CoverageType,
            request.CompanySharePercent,
            new NamedReference(request.CrewMemberId, row.CrewName),
            request.RequestType,
            new NamedReference(request.PurposeId, row.PurposeName),
            request.PackageId is { } packageId ? new NamedReference(packageId, row.PackageName ?? string.Empty) : null,
            request.ClinicId is { } clinicId ? new NamedReference(clinicId, row.ClinicName ?? string.Empty) : null,
            request.AppointmentDate,
            request.AppointmentStartTime,
            request.TargetCompletionDate,
            request.RequestedAt,
            row.ApprovedAt,
            row.SlaTargetWorkingDays,
            CoverageDefault.From(policies, request.PurposeId));
    }

    public async Task<EditReferences> ReferencesAsync(int requestId, int? requestingUnitId, int? deploymentId, CancellationToken cancellationToken)
    {
        var unit = requestingUnitId is null
            ? null
            : await db.RequestingUnits.AsNoTracking()
                .Where(u => u.Id == requestingUnitId).Select(u => new { u.Name, u.IsActive }).SingleOrDefaultAsync(cancellationToken);

        // Only the request's own crew member's deployments: another's isn't found, so its vessel is never named.
        var deployment = deploymentId is null
            ? null
            : await db.CrewDeployments.AsNoTracking()
                .Where(d => d.Id == deploymentId && db.MedicalRequests.Any(r => r.Id == requestId && r.CrewMemberId == d.CrewMemberId))
                .Select(d => new { VesselName = d.Vessel.Name, d.JoiningDate, d.Status })
                .SingleOrDefaultAsync(cancellationToken);
        return new EditReferences(
            unit?.Name,
            unit?.IsActive ?? false,
            deployment?.VesselName,
            deployment?.JoiningDate,
            deployment?.Status is DeploymentStatus.Planned or DeploymentStatus.Onboard);
    }

    public Task<MedicalRequestCostEstimate?> EstimateAsync(int requestId, CancellationToken cancellationToken) =>
        db.MedicalRequestCostEstimates.AsNoTracking()
            .Include(e => e.Items)
            .SingleOrDefaultAsync(e => e.MedicalRequestId == requestId && e.IsCurrent, cancellationToken);

    public async Task ApplyAsync(int requestId, int changeRequestId, RequestEdit edit, CancellationToken cancellationToken)
    {
        // Tracked, read under the session's row lock: its UPDATE still carries "WHERE xmin = version".
        var request = await db.MedicalRequests.SingleAsync(r => r.Id == requestId, cancellationToken);
        var changed = request.ApplyEdit(edit);
        if (changed.Count == 0)
        {
            return;
        }

        if (MedicalRequestDetailEdit.ChangesCoverage(changed))
        {
            await CostEstimates.AddOnCoverageChangedAsync(db, request, edit.EditedAt, edit.EditedBy, cancellationToken);
        }

        var outbox = new MedicalRequestEditedEvent(
            request.Id, request.ClientId, request.CrewMemberId, changed, edit.EditedBy, edit.EditedAt, changeRequestId).ToOutbox();
        db.OutboxMessages.Add(new OutboxMessage
        {
            ClientId = request.ClientId,
            Type = outbox.Type,
            PayloadVersion = outbox.PayloadVersion,
            Payload = outbox.Payload,
            OccurredAt = edit.EditedAt,
        });
    }
}
