using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>The other open requests for a crew member and purpose: the requester's and the approver's duplicate warning.</summary>
internal static class OpenRequestQueries
{
    public static async Task<OpenRequests> OthersAsync(
        ImmunoCareDbContext db, int requestId, int crewMemberId, int purposeId, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        // The stages of MedicalRequest.IsClosed, and Draft: a draft holds nothing yet.
        var others = db.MedicalRequests.AsNoTracking().Where(r =>
            r.Id != requestId && r.CrewMemberId == crewMemberId && r.PurposeId == purposeId
            && r.Stage != MedicalRequestStage.Draft && r.Stage != MedicalRequestStage.Completed
            && r.Stage != MedicalRequestStage.Rejected && r.Stage != MedicalRequestStage.Cancelled);
        var ids = await others.Select(r => r.Id).ToListAsync(cancellationToken);
        if (ids.Count == 0)
        {
            return OpenRequests.None;
        }

        var visible = await (await RequestScopeReads.ReadableAsync(db, viewer, cancellationToken))
            .Where(r => ids.Contains(r.Id))
            .OrderByDescending(r => r.Id)
            .Select(r => new OpenRequestReference(
                r.Id, r.SubmissionNumber ?? r.RequestNumber, r.Stage,
                db.Clinics.Where(c => c.Id == r.ClinicId).Select(c => c.Name).FirstOrDefault(),
                r.AppointmentDate, r.AppointmentStartTime))
            .ToListAsync(cancellationToken);
        return new OpenRequests(visible, ids.Count - visible.Count);
    }
}
