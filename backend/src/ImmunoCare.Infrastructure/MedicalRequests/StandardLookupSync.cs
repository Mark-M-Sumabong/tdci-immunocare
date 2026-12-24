using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// Adds the standard purposes, requesting units, reschedule, waive, correction and disposition reasons, result codes and the default
/// validity rule (<see cref="StandardLookups"/>) and the SLA settings a client is missing, by code, then the standard process
/// definition (<see cref="StandardProcessDefinitionSync"/>).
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
        var resultCodes = await db.ResultCodes.IgnoreQueryFilters()
            .Where(c => c.ClientId == clientId).Select(c => new { c.Kind, c.Code }).ToListAsync(cancellationToken);
        var correctionCodes = await db.ResultCorrectionReasons.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId).Select(r => r.Code).ToListAsync(cancellationToken);
        var dispositionCodes = await db.DispositionReasons.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId).Select(r => r.Code).ToListAsync(cancellationToken);
        var cancelCodes = await db.CancelReasons.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId).Select(r => r.Code).ToListAsync(cancellationToken);
        var rejectionCodes = await db.DocumentRejectionReasons.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId).Select(r => r.Code).ToListAsync(cancellationToken);
        var hasDefaultRule = await db.ClearanceValidityRules.IgnoreQueryFilters()
            .AnyAsync(r => r.ClientId == clientId && r.PurposeId == null, cancellationToken);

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
        db.ResultCodes.AddRange(StandardLookups.ResultCodes
            .Where(c => !resultCodes.Any(e => e.Kind == c.Kind && e.Code == c.Code))
            .Select(c => new ResultCode
            {
                ClientId = clientId, Kind = c.Kind, Code = c.Code, Name = c.Name, SuggestedStatus = c.SuggestedStatus, SortOrder = c.SortOrder,
            }));
        db.ResultCorrectionReasons.AddRange(StandardLookups.ResultCorrectionReasons
            .Where(r => !correctionCodes.Contains(r.Code))
            .Select(r => new ResultCorrectionReason { ClientId = clientId, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder }));
        db.DispositionReasons.AddRange(StandardLookups.DispositionReasons
            .Where(r => !dispositionCodes.Contains(r.Code))
            .Select(r => new DispositionReason { ClientId = clientId, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder }));
        db.CancelReasons.AddRange(StandardLookups.CancelReasons
            .Where(r => !cancelCodes.Contains(r.Code))
            .Select(r => new CancelReason { ClientId = clientId, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder }));
        db.DocumentRejectionReasons.AddRange(StandardLookups.DocumentRejectionReasons
            .Where(r => !rejectionCodes.Contains(r.Code))
            .Select(r => new DocumentRejectionReason { ClientId = clientId, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder }));
        // The SLA tab's settings (S12), flagged for business review; a client's own values are never changed.
        if (!await db.ClientSlaSettings.IgnoreQueryFilters().AnyAsync(x => x.ClientId == clientId, cancellationToken))
        {
            db.ClientSlaSettings.Add(new ClientSlaSettings { ClientId = clientId });
        }

        if (!hasDefaultRule)
        {
            db.ClearanceValidityRules.Add(new ClearanceValidityRule
            {
                ClientId = clientId,
                DefaultMonths = StandardLookups.DefaultValidityRule.DefaultMonths,
                MaxMonths = StandardLookups.DefaultValidityRule.MaxMonths,
            });
        }

        // Request actions (decision 1 and the reason lists): reasons by list and code, and one policy per action type
        // the client has none for. Both marked for review; a client's own rows are never changed.
        var changeReasons = await db.ChangeReasons.IgnoreQueryFilters()
            .Where(r => r.ClientId == clientId).Select(r => new { r.Set, r.Code }).ToListAsync(cancellationToken);
        db.ChangeReasons.AddRange(StandardApprovals.Reasons
            .Where(r => !changeReasons.Any(e => e.Set == r.Set && e.Code == r.Code))
            .Select(r => new ChangeReason { ClientId = clientId, Set = r.Set, Code = r.Code, Name = r.Name, SortOrder = r.SortOrder }));
        var policyActions = await db.ApprovalPolicies.IgnoreQueryFilters()
            .Where(p => p.ClientId == clientId).Select(p => p.ActionType).Distinct().ToListAsync(cancellationToken);
        db.ApprovalPolicies.AddRange(StandardApprovals.Policies
            .Where(p => !policyActions.Contains(p.ActionType))
            .Select(p => StandardApprovals.ToPolicy(p, clientId)));

        // The escalation matrix (decision 10): only for a client without one. Adding a level to a matrix the client
        // shortened would change where its escalations go.
        if (!await db.EscalationLevels.IgnoreQueryFilters().AnyAsync(l => l.ClientId == clientId, cancellationToken))
        {
            db.EscalationLevels.AddRange(StandardApprovals.EscalationLevels.Select(l => StandardApprovals.ToLevel(l, clientId)));
        }

        await db.SaveChangesAsync(cancellationToken);

        // The process definition (process tracking, D1) needs the purposes saved above.
        await StandardProcessDefinitionSync.SyncClientAsync(db, clientId, cancellationToken);
    }
}
