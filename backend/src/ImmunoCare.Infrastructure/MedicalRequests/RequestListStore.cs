using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The request lists' reads (medical-request-list.md, medical-request-approvals.md). EF queries, so the <c>ClientId</c>
/// query filter scopes every table to the current client. My Requests starts from the <c>(ClientId, CreatedBy, Stage)</c>
/// index, the approvals queue from <c>(ClientId, Stage)</c>.
/// </summary>
internal sealed class RequestListStore(ImmunoCareDbContext db) : IRequestListStore
{
    public async Task<RequestListPage> ListAsync(RequestListQuery query, int userId, CancellationToken cancellationToken)
    {
        var scoped = query.Scope switch
        {
            // L1: the requests the user created.
            RequestListScope.Mine => db.MedicalRequests.AsNoTracking().Where(r => r.CreatedBy == userId),
            // A1: waiting for approval and not submitted by the caller (the creator when no submitter is recorded): the
            // decision service's own rule, so every row can be decided. A row with neither recorded (seeded or older
            // data) isn't the caller's, so it is listed, as the decision service lets it be decided. The explicit null
            // test is needed because SQL's NULL <> id is never true.
            RequestListScope.Approvals => db.MedicalRequests.AsNoTracking()
                .Where(r => r.Stage == MedicalRequestStage.PendingApproval
                    && ((r.SubmittedBy ?? r.CreatedBy) == null || (r.SubmittedBy ?? r.CreatedBy) != userId)),
            _ => throw new NotSupportedException($"The {query.Scope} list isn't built yet."),
        };

        if (query.Search is { } text)
        {
            var pattern = LikePattern.Contains(text);
            scoped = scoped.Where(r => EF.Functions.ILike(r.RequestNumber, pattern, LikePattern.Escape)
                || (r.SubmissionNumber != null && EF.Functions.ILike(r.SubmissionNumber, pattern, LikePattern.Escape))
                || EF.Functions.ILike(r.CrewMember.FamilyName + ", " + r.CrewMember.GivenName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(r.CrewMember.GivenName + " " + r.CrewMember.FamilyName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(r.CrewMember.EmployeeNumber, pattern, LikePattern.Escape));
        }

        return query.Scope == RequestListScope.Approvals
            ? await ApprovalsAsync(scoped, query, userId, cancellationToken)
            : await MineAsync(scoped, query, cancellationToken);
    }

    private async Task<RequestListPage> MineAsync(IQueryable<MedicalRequest> mine, RequestListQuery query, CancellationToken cancellationToken)
    {
        // The tab counts: the search applies, the status tab doesn't.
        var stageCounts = await mine
            .GroupBy(r => r.Stage)
            .Select(g => new { Stage = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Stage, g => g.Count, cancellationToken);

        var inTab = RequestListStatuses.Stages(query.Status) is { } stages ? mine.Where(r => stages.Contains(r.Stage)) : mine;
        IQueryable<MedicalRequest> ordered = query.Sort switch
        {
            // Postgres puts nulls first when descending; drafts (no submission time) go last.
            RequestListSort.Requested => inTab.OrderBy(r => r.RequestedAt == null).ThenByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id),
            RequestListSort.Target => inTab.OrderBy(r => r.TargetCompletionDate).ThenBy(r => r.Id),
            _ => inTab.OrderByDescending(r => r.ModifiedAt ?? r.CreatedAt).ThenByDescending(r => r.Id),
        };

        var (rows, hasMore) = await PageAsync(ordered, query, cancellationToken);
        return new RequestListPage(rows, hasMore, stageCounts);
    }

    private async Task<RequestListPage> ApprovalsAsync(
        IQueryable<MedicalRequest> queue, RequestListQuery query, int userId, CancellationToken cancellationToken)
    {
        // A2: the tab counts, per priority; the search applies, the priority tab doesn't.
        var priorityCounts = await queue
            .GroupBy(r => r.Priority)
            .Select(g => new { Priority = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Priority, g => g.Count, cancellationToken);

        var inTab = RequestListStatuses.PriorityOf(query.Priority) is { } priority ? queue.Where(r => r.Priority == priority) : queue;

        // A3: priority is stored as text, so it is ranked explicitly. Waiting longest is the oldest submission.
        IQueryable<MedicalRequest> ordered = query.Sort switch
        {
            RequestListSort.Waiting => inTab.OrderBy(r => r.RequestedAt).ThenBy(r => r.Id),
            RequestListSort.Target => inTab.OrderBy(r => r.TargetCompletionDate).ThenBy(r => r.Id),
            _ => inTab
                .OrderBy(r => r.Priority == MedicalRequestPriority.Critical ? 0 : r.Priority == MedicalRequestPriority.Urgent ? 1 : 2)
                .ThenBy(r => r.RequestedAt)
                .ThenBy(r => r.Id),
        };

        var (rows, hasMore) = await PageAsync(ordered, query, cancellationToken);
        // A8: the caller's own requests waiting for someone else's approval; a number only, for the empty state.
        var ownPending = await db.MedicalRequests.AsNoTracking()
            .CountAsync(r => r.Stage == MedicalRequestStage.PendingApproval && (r.SubmittedBy ?? r.CreatedBy) == userId, cancellationToken);

        return new RequestListPage(rows, hasMore, new Dictionary<MedicalRequestStage, int>(), priorityCounts, ownPending);
    }

    private async Task<(IReadOnlyList<RequestListRow> Rows, bool HasMore)> PageAsync(
        IQueryable<MedicalRequest> ordered, RequestListQuery query, CancellationToken cancellationToken)
    {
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
                    r.ModifiedAt ?? r.CreatedAt,
                    r.Priority,
                    db.Users.Where(u => u.Id == (r.SubmittedBy ?? r.CreatedBy)).Select(u => u.DisplayName).FirstOrDefault(),
                    db.RequestingUnits.Where(u => u.Id == r.RequestingUnitId).Select(u => u.Name).FirstOrDefault()))
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize + 1)
            .ToListAsync(cancellationToken);

        return (rows.Take(query.PageSize).ToList(), rows.Count > query.PageSize);
    }
}
