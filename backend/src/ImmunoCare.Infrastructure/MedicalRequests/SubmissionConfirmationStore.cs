using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The confirmation page's data (GET .../{id}/confirmation, section 14.12): the caller's own request past Draft, in
/// the current client. Drafts and anyone else's requests are not found. Names are shown even for lookups deactivated
/// since the request was submitted.
/// </summary>
internal sealed class SubmissionConfirmationStore(ImmunoCareDbContext db, ICurrentUser currentUser) : ISubmissionConfirmationStore
{
    public async Task<ConfirmationData?> GetAsync(int requestId, CancellationToken cancellationToken)
    {
        var userId = currentUser.UserId;
        var row = await (
                from r in db.MedicalRequests.AsNoTracking()
                where r.Id == requestId && userId != null && r.CreatedBy == userId && r.Stage != MedicalRequestStage.Draft
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                select new
                {
                    Request = r,
                    r.CrewMember.FamilyName,
                    r.CrewMember.GivenName,
                    r.CrewMember.EmployeeNumber,
                    PurposeName = p.Name,
                    PackageName = db.MedicalPackages.Where(k => k.Id == r.PackageId).Select(k => k.Name).SingleOrDefault(),
                    Clinic = r.Clinic == null ? null : new { r.Clinic.Id, r.Clinic.Name, r.Clinic.City },
                })
            .SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var services = await (
                from s in db.MedicalRequestServices.AsNoTracking()
                where s.MedicalRequestId == requestId
                join t in db.MedicalServiceTypes on s.ServiceTypeId equals t.Id
                orderby t.SortOrder, t.Name
                select new NamedReference(t.Id, t.Name))
            .ToListAsync(cancellationToken);
        var history = await db.MedicalRequestStatusHistory.AsNoTracking()
            .Where(h => h.MedicalRequestId == requestId)
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
            .Select(h => new StatusChangeView(h.FromStatus, h.ToStatus, h.ChangedAt))
            .ToListAsync(cancellationToken);

        var request = row.Request;
        return new ConfirmationData(
            request.Id,
            request.SubmissionNumber,
            request.RequestNumber,
            request.Stage,
            request.RequestedAt,
            new CrewReference(
                request.CrewMemberId,
                MedicalRequestDisplay.CrewMember(row.FamilyName, row.GivenName, row.EmployeeNumber),
                row.EmployeeNumber),
            new NamedReference(request.PurposeId, row.PurposeName),
            services,
            request.PackageId is { } packageId && row.PackageName is { } packageName ? new NamedReference(packageId, packageName) : null,
            row.Clinic is { } clinic ? new ClinicReference(clinic.Id, clinic.Name, clinic.City) : null,
            request.AppointmentDate,
            request.AppointmentStartTime,
            request.AppointmentTimeZoneId,
            request.CoverageType,
            request.CompanySharePercent,
            request.ReadinessSnapshot,
            history);
    }
}
