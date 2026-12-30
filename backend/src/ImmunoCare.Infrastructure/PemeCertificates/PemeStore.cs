using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.PemeCertificates;

/// <summary>
/// PEME &amp; Certificates' own reads (peme-certificates.md, section 7). EF queries, so the client filter scopes every table to the
/// session's company. They only fetch: every rule is in <see cref="PemeRules"/> and <see cref="PemeBoard"/>.
/// </summary>
internal sealed class PemeStore(ImmunoCareDbContext db) : IPemeStore
{
    private static readonly MedicalRequestStage[] Open = [.. WorkforceRequest.OpenStages];
    private static readonly MedicalRequestStage[] OpenAndCompleted = [.. Open, MedicalRequestStage.Completed];

    public async Task<IReadOnlyList<PemeRequestRow>> PemesAsync(RequestScopeViewer viewer, bool completed, CancellationToken cancellationToken)
    {
        var stages = completed ? OpenAndCompleted : Open;
        var requests = await (
                from r in await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken)
                where stages.Contains(r.Stage)
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                where p.Code == StandardLookups.PemeCode
                join c in db.CrewMembers on r.CrewMemberId equals c.Id
                select new
                {
                    r.Id, Number = r.SubmissionNumber ?? r.RequestNumber, r.CrewMemberId, c.EmployeeNumber, c.FamilyName, c.GivenName, c.Position,
                    r.ClinicId, ClinicName = r.Clinic == null ? null : r.Clinic.Name, r.Stage, r.RequestedAt, r.CreatedAt, r.TargetCompletionDate,
                    r.AppointmentDate, r.AppointmentStartTime, r.AppointmentTimeZoneId, r.CheckedInAt, r.ResultsRecordedAt, r.Clearance,
                    r.ClearanceValidUntil, r.CompletedAt,
                })
            .ToListAsync(cancellationToken);
        if (requests.Count == 0)
        {
            return [];
        }

        var open = requests.Where(r => r.Stage != MedicalRequestStage.Completed).Select(r => r.Id).ToList();
        var all = requests.Select(r => r.Id).ToList();
        var changes = (await db.MedicalRequestStatusHistory.AsNoTracking()
                .Where(h => open.Contains(h.MedicalRequestId))
                .GroupBy(h => new { h.MedicalRequestId, h.ToStatus })
                .Select(g => new { g.Key.MedicalRequestId, g.Key.ToStatus, At = g.Max(h => h.ChangedAt) })
                .ToListAsync(cancellationToken))
            .ToDictionary(h => (h.MedicalRequestId, h.ToStatus), h => h.At);
        var questions = (await db.RequestClarifications.AsNoTracking()
                .Where(c => open.Contains(c.MedicalRequestId) && (c.Status == ClarificationStatus.Open || c.AnsweredAt != null))
                .Select(c => new { c.MedicalRequestId, c.Status, c.SentAt, c.AnsweredAt })
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.MedicalRequestId);
        var tests = await db.MedicalRequestProcedures.AsNoTracking()
            .Where(p => all.Contains(p.MedicalRequestId) && p.Kind != ProcedureKind.Evaluation)
            .GroupBy(p => p.MedicalRequestId)
            .Select(g => new
            {
                g.Key,
                Tests = g.Count(),
                Finished = g.Count(p => p.Status == ProcedureStatus.Completed || p.Status == ProcedureStatus.Waived || p.Status == ProcedureStatus.NotRequired),
                LastAt = g.Max(p => p.Status == ProcedureStatus.Completed || p.Status == ProcedureStatus.Waived || p.Status == ProcedureStatus.NotRequired
                    ? (DateTimeOffset?)(p.CompletedAt ?? p.StatusChangedAt) : null),
            })
            .ToDictionaryAsync(t => t.Key, cancellationToken);
        var planned = (await db.CrewDeployments.AsNoTracking()
                .Where(d => d.Status == DeploymentStatus.Planned)
                .Select(d => new { d.CrewMemberId, Planned = new PlannedDeployment(d.Id, new NamedReference(d.VesselId, d.Vessel.Name), d.Position, d.JoiningDate) })
                .ToListAsync(cancellationToken))
            .ToLookup(d => d.CrewMemberId, d => d.Planned);

        return [.. requests.Select(r =>
        {
            var done = tests.GetValueOrDefault(r.Id);
            return new PemeRequestRow(
                r.Id, r.Number, r.CrewMemberId, r.EmployeeNumber, r.FamilyName, r.GivenName, r.Position,
                r.ClinicId is { } clinic && r.ClinicName is { } name ? new NamedReference(clinic, name) : null,
                r.AppointmentStartTime,
                new PemeFacts(
                    r.Stage,
                    // Requests from before the history was kept have none.
                    changes.TryGetValue((r.Id, r.Stage), out var since) ? since : r.RequestedAt ?? r.CreatedAt,
                    r.TargetCompletionDate,
                    r.AppointmentDate,
                    r.AppointmentTimeZoneId,
                    questions[r.Id].Where(q => q.Status == ClarificationStatus.Open).Max(q => q.SentAt),
                    questions[r.Id].Max(q => q.AnsweredAt),
                    r.CheckedInAt is not null,
                    done?.Tests ?? 0,
                    done?.Finished ?? 0,
                    done?.LastAt,
                    r.ResultsRecordedAt,
                    r.Clearance),
                r.CompletedAt,
                r.ClearanceValidUntil,
                [.. planned[r.CrewMemberId]]);
        })];
    }

    public async Task<IReadOnlyList<NamedReference>> ClinicsAsync(CancellationToken cancellationToken) =>
        await db.Clinics.AsNoTracking()
            .Where(c => c.IsActive)
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new NamedReference(c.Id, c.Name))
            .ToListAsync(cancellationToken);

    public async Task<CertificateRulesView> RulesAsync(int clientId, CancellationToken cancellationToken)
    {
        var types = await db.CrewCertificateTypes.AsNoTracking()
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .ToListAsync(cancellationToken);
        var requirements = (await db.CertificateRequirements.AsNoTracking()
                .Where(r => r.IsActive)
                .OrderBy(r => r.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.CertificateTypeId);
        var purposes = await db.MedicalRequestPurposes.AsNoTracking()
            .Where(p => p.IsActive)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .Select(p => new { p.Id, p.Name })
            .ToListAsync(cancellationToken);
        var validity = await ResultCodes.ValidityRulesAsync(db, cancellationToken);
        var settings = await db.Clients.AsNoTracking()
            .Where(c => c.Id == clientId)
            .Select(c => new { c.ReadinessMarginDays, c.ReadinessTargetPercent })
            .SingleAsync(cancellationToken);
        static ClearanceValidityView Clearance(string? purpose, ValidityRuleFacts rule) => new(purpose, new ValidityMonthsView(rule.DefaultMonths, rule.MaxMonths));
        return new CertificateRulesView(
            [.. types.Select(t => new CertificateTypeRuleView(
                t.Code, t.Name, t.NeedsExpiry,
                t.UsesClearanceValidity ? null : new ValidityMonthsView(t.DefaultMonths, t.MaxMonths),
                [.. requirements[t.Id].Select(r => new CertificateRequirementView(
                    r.IsCritical,
                    r.Condition is null,
                    [.. (ConditionRule.Parse(r.Condition)?.All ?? []).Select(c => new RequirementConditionView(c.Input, c.Op, c.Values))]))]))],
            [
                Clearance(null, validity.FirstOrDefault(v => v.PurposeId is null) ?? ClearanceValidity.Fallback),
                .. from p in purposes join v in validity on p.Id equals v.PurposeId select Clearance(p.Name, v),
            ],
            CrewCompliance.ExpiringDays,
            CertificateRenewalRules.RenewWithinDays,
            settings.ReadinessMarginDays,
            settings.ReadinessTargetPercent);
    }
}
