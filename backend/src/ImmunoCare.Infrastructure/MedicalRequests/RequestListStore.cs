using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The My Requests list's reads (medical-request-list.md). EF queries, so the <c>ClientId</c> query filter scopes every
/// table to the current client. Both queries start from the <c>(ClientId, CreatedBy, Stage)</c> index.
/// </summary>
internal sealed class RequestListStore(ImmunoCareDbContext db) : IRequestListStore
{
    public async Task<RequestListPage> ListAsync(RequestListQuery query, int userId, CancellationToken cancellationToken)
    {
        // L1: the requests the user created. Only Mine exists (L9); the other scopes are refused by the query's validation.
        var mine = db.MedicalRequests.AsNoTracking().Where(r => r.CreatedBy == userId);
        if (query.Search is { } text)
        {
            var pattern = LikePattern.Contains(text);
            mine = mine.Where(r => EF.Functions.ILike(r.RequestNumber, pattern, LikePattern.Escape)
                || (r.SubmissionNumber != null && EF.Functions.ILike(r.SubmissionNumber, pattern, LikePattern.Escape))
                || EF.Functions.ILike(r.CrewMember.FamilyName + ", " + r.CrewMember.GivenName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(r.CrewMember.GivenName + " " + r.CrewMember.FamilyName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(r.CrewMember.EmployeeNumber, pattern, LikePattern.Escape));
        }

        // The tab counts: the search applies, the status tab doesn't.
        var stageCounts = await mine
            .GroupBy(r => r.Stage)
            .Select(g => new { Stage = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Stage, g => g.Count, cancellationToken);

        var inTab = RequestListStatuses.Stages(query.Status) is { } stages ? mine.Where(r => stages.Contains(r.Stage)) : mine;
        var ordered = query.Sort switch
        {
            // Postgres puts nulls first when descending; drafts (no submission time) go last.
            RequestListSort.Requested => inTab.OrderBy(r => r.RequestedAt == null).ThenByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id),
            RequestListSort.Target => inTab.OrderBy(r => r.TargetCompletionDate).ThenBy(r => r.Id),
            _ => inTab.OrderByDescending(r => r.ModifiedAt ?? r.CreatedAt).ThenByDescending(r => r.Id),
        };

        // One row more than the page tells whether another page exists, without counting.
        var rows = await (
                from r in ordered
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                select new RequestListRow(
                    r.Id,
                    r.Stage,
                    r.RequestNumber,
                    r.SubmissionNumber,
                    r.RequestType,
                    r.RequestTypeOtherText,
                    r.CrewMemberId,
                    r.CrewMember.FamilyName,
                    r.CrewMember.GivenName,
                    r.CrewMember.EmployeeNumber,
                    p.Name,
                    p.SlaTargetWorkingDays,
                    db.CrewDeployments.Where(d => d.Id == r.DeploymentId).Select(d => d.Vessel.Name).FirstOrDefault(),
                    r.Clinic == null ? null : r.Clinic.Name,
                    r.AppointmentDate,
                    r.AppointmentStartTime,
                    r.RequestedAt,
                    db.MedicalRequestStatusHistory
                        .Where(h => h.MedicalRequestId == r.Id && h.ToStatus == MedicalRequestStage.Approved)
                        .Min(h => (DateTimeOffset?)h.ChangedAt),
                    r.CompletedAt,
                    r.ResultsRecordedAt,
                    r.TargetCompletionDate,
                    r.ModifiedAt ?? r.CreatedAt))
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize + 1)
            .ToListAsync(cancellationToken);

        return new RequestListPage(rows.Take(query.PageSize).ToList(), rows.Count > query.PageSize, stageCounts);
    }
}
