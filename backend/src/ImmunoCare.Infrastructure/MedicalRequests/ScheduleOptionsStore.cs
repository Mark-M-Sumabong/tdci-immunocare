using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The schedule dialogs' reads (medical-request-detail.md, section 10.3). Read-only, limited to the current client by
/// the DbContext's filters; visibility follows decision 8.
/// </summary>
internal sealed class ScheduleOptionsStore(ImmunoCareDbContext db) : IScheduleOptionsStore
{
    public async Task<ScheduleOptionsRequest?> GetRequestAsync(
        int requestId, int viewerUserId, bool viewerCanApprove, CancellationToken cancellationToken)
    {
        var row = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId && r.Stage != MedicalRequestStage.Draft && (r.CreatedBy == viewerUserId || viewerCanApprove
                || db.MedicalRequestAssignments.Any(a => a.MedicalRequestId == r.Id && a.AssigneeUserId == viewerUserId && a.EndedAt == null)))
            .Select(r => new
            {
                r.Id,
                r.Stage,
                Confirmed = r.ScheduleConfirmedAt != null,
                r.ClinicId,
                r.AppointmentDate,
                r.AppointmentStartTime,
                r.AppointmentTimeZoneId,
                r.TargetCompletionDate,
                r.RescheduleCount,
                Turnaround = db.MedicalPackages.Where(p => p.Id == r.PackageId).Select(p => p.TypicalTurnaroundWorkingDays).FirstOrDefault(),
                JoiningDate = db.CrewDeployments.Where(d => d.Id == r.DeploymentId).Select(d => (DateOnly?)d.JoiningDate).FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var services = await db.MedicalRequestServices.AsNoTracking()
            .Where(s => s.MedicalRequestId == row.Id)
            .Select(s => s.ServiceTypeId)
            .ToListAsync(cancellationToken);
        return new ScheduleOptionsRequest(
            row.Id,
            row.Stage,
            row.Confirmed,
            row.ClinicId,
            row.AppointmentDate,
            row.AppointmentStartTime,
            row.AppointmentTimeZoneId,
            services,
            new ScheduleWarningFacts(row.TargetCompletionDate, row.Turnaround, row.JoiningDate),
            row.RescheduleCount);
    }

    public Task<IReadOnlyList<RescheduleReasonView>> ListReasonsAsync(CancellationToken cancellationToken) => ReasonsAsync(db, cancellationToken);

    /// <summary>The client's active reschedule reasons, in their order.</summary>
    internal static async Task<IReadOnlyList<RescheduleReasonView>> ReasonsAsync(ImmunoCareDbContext db, CancellationToken cancellationToken) =>
        await db.RescheduleReasons.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new RescheduleReasonView(r.Code, r.Name))
            .ToListAsync(cancellationToken);
}
