using System.Text.RegularExpressions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace ImmunoCare.Infrastructure.Tracking;

/// <summary>
/// The hub's reads (medical-request-tracking.md, section 4.1). Each starts from <see cref="RequestScopeReads"/>, so a
/// request outside the viewer's scope can't reach a list, a count or a search. EF queries, so the client filter scopes
/// every table to the session's company.
/// </summary>
internal sealed partial class RequestTrackingStore(ImmunoCareDbContext db, IWorkingCalendars calendars) : IRequestTrackingStore
{
    /// <summary>How many requests' facts are read at once.</summary>
    private const int FactsBatch = 1000;

    [GeneratedRegex("^[0-9-]+$")]
    private static partial Regex LastDigits();

    public async Task<TrackingPage> ListAsync(
        TrackingFilter filter, RequestScopeViewer viewer, TrackingSort sort, bool descending, int page, int pageSize, CancellationToken cancellationToken)
    {
        var matches = await MatchesAsync(filter, viewer, cancellationToken);
        var total = await matches.CountAsync(cancellationToken);
        var ordered = Ordered(matches, sort, descending);
        var rows = await (
                from r in ordered
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                select new
                {
                    r.Id,
                    Number = r.SubmissionNumber ?? r.RequestNumber,
                    r.Stage,
                    r.CrewMemberId,
                    r.CrewMember.FamilyName,
                    r.CrewMember.GivenName,
                    r.CrewMember.EmployeeNumber,
                    r.PurposeId,
                    PurposeName = p.Name,
                    r.ClinicId,
                    ClinicName = r.Clinic == null ? null : r.Clinic.Name,
                    r.AppointmentDate,
                    r.AppointmentStartTime,
                    Assignee = db.MedicalRequestAssignments
                        .Where(a => a.MedicalRequestId == r.Id && a.EndedAt == null)
                        .Select(a => new { a.AssigneeUserId, Name = db.Users.Where(u => u.Id == a.AssigneeUserId).Select(u => u.DisplayName).FirstOrDefault() })
                        .FirstOrDefault(),
                    r.RequestedAt,
                })
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        return new TrackingPage(
            [.. rows.Select(r => new TrackingRow(
                r.Id, r.Number, r.Stage, r.CrewMemberId, r.FamilyName, r.GivenName, r.EmployeeNumber, r.PurposeId, r.PurposeName, r.ClinicId, r.ClinicName,
                r.AppointmentDate, r.AppointmentStartTime, r.Assignee?.AssigneeUserId, r.Assignee?.Name, r.RequestedAt))],
            total);
    }

    public async Task<TrackingGroupPage> GroupsAsync(
        TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, int page, int pageSize, CancellationToken cancellationToken)
    {
        var matches = await MatchesAsync(filter, viewer, cancellationToken);

        // The scope is read once, then the names of what it found. Asking for each crew member whether the scope holds a
        // request of theirs would let the planner evaluate the scope again for every one.
        var counts = (group == TrackingGroup.Crew
                ? await matches
                    .GroupBy(r => new { Key = r.CrewMemberId, r.Stage })
                    .Select(g => new { g.Key.Key, g.Key.Stage, Count = g.Count() })
                    .ToListAsync(cancellationToken)
                : await matches.Where(r => r.ClinicId != null)
                    .GroupBy(r => new { Key = r.ClinicId!.Value, r.Stage })
                    .Select(g => new { g.Key.Key, g.Key.Stage, Count = g.Count() })
                    .ToListAsync(cancellationToken))
            .ToLookup(c => c.Key);
        var keys = counts.Select(c => c.Key).ToList();
        var skip = (page - 1) * pageSize;
        List<(int Key, string Name, string? Code)> groups = group == TrackingGroup.Crew
            ? (await db.CrewMembers.AsNoTracking()
                    .Where(c => keys.Contains(c.Id))
                    .OrderBy(c => c.FamilyName).ThenBy(c => c.GivenName).ThenBy(c => c.Id)
                    .Skip(skip).Take(pageSize)
                    .Select(c => new { c.Id, c.FamilyName, c.GivenName, c.EmployeeNumber })
                    .ToListAsync(cancellationToken))
                .ConvertAll(c => (c.Id, $"{c.FamilyName.Trim()}, {c.GivenName.Trim()}", (string?)c.EmployeeNumber))
            : (await db.Clinics.AsNoTracking()
                    .Where(c => keys.Contains(c.Id))
                    .OrderBy(c => c.Name).ThenBy(c => c.Id)
                    .Skip(skip).Take(pageSize)
                    .Select(c => new { c.Id, c.Name })
                    .ToListAsync(cancellationToken))
                .ConvertAll(c => (c.Id, c.Name, (string?)null));
        return new TrackingGroupPage(
            [.. groups.Select(g => new TrackingGroupRow(g.Key, g.Name, g.Code, counts[g.Key].ToDictionary(c => c.Stage, c => c.Count)))],
            keys.Count);
    }

    public async Task<IReadOnlyDictionary<int, int>> GroupMembersAsync(
        TrackingFilter filter, RequestScopeViewer viewer, TrackingGroup group, IReadOnlyCollection<int> keys, CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
        {
            return new Dictionary<int, int>();
        }

        var wanted = keys.ToList();
        var matches = await MatchesAsync(filter, viewer, cancellationToken);
        return group == TrackingGroup.Crew
            ? await matches.Where(r => wanted.Contains(r.CrewMemberId))
                .Select(r => new { r.Id, Key = r.CrewMemberId })
                .ToDictionaryAsync(r => r.Id, r => r.Key, cancellationToken)
            : await matches.Where(r => r.ClinicId != null && wanted.Contains(r.ClinicId.Value))
                .Select(r => new { r.Id, Key = r.ClinicId!.Value })
                .ToDictionaryAsync(r => r.Id, r => r.Key, cancellationToken);
    }

    public async Task<IReadOnlyList<int>> IdsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        await (await MatchesAsync(filter, viewer, cancellationToken)).Select(r => r.Id).ToListAsync(cancellationToken);

    public async Task<TrackingFilterOptionsView> FilterOptionsAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        // As in GroupsAsync: the scope is read once, then the names of what it found.
        var used = await (await MatchesAsync(filter, viewer, cancellationToken))
            .Select(r => new { r.PurposeId, r.ClinicId })
            .Distinct()
            .ToListAsync(cancellationToken);
        var purposes = used.Select(u => u.PurposeId).Distinct().ToList();
        var clinics = used.Where(u => u.ClinicId is not null).Select(u => u.ClinicId!.Value).Distinct().ToList();
        return new TrackingFilterOptionsView(
            await db.MedicalRequestPurposes.AsNoTracking()
                .Where(p => purposes.Contains(p.Id)).OrderBy(p => p.Name).ThenBy(p => p.Id)
                .Select(p => new NamedReference(p.Id, p.Name)).ToListAsync(cancellationToken),
            await db.Clinics.AsNoTracking()
                .Where(c => clinics.Contains(c.Id)).OrderBy(c => c.Name).ThenBy(c => c.Id)
                .Select(c => new NamedReference(c.Id, c.Name)).ToListAsync(cancellationToken));
    }

    public async Task<IReadOnlyDictionary<MedicalRequestStage, int>> StageCountsAsync(
        TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        await (await MatchesAsync(filter, viewer, cancellationToken))
            .GroupBy(r => r.Stage)
            .Select(g => new { Stage = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Stage, g => g.Count, cancellationToken);

    public async Task<IReadOnlyList<decimal>> TurnaroundDaysAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var matches = await MatchesAsync(filter, viewer, cancellationToken);
        return await (
                from r in matches
                where r.Stage == MedicalRequestStage.Completed
                join o in db.MedicalRequestSlaOutcomes on r.Id equals o.MedicalRequestId
                where o.OverallDays != null
                select o.OverallDays!.Value)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ClearedRequest>> ClearedAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var cleared = await (await MatchesAsync(filter, viewer, cancellationToken))
            .Where(r => r.Stage == MedicalRequestStage.Completed && r.Clearance == MedicalClearance.Cleared && r.ResultsRecordedAt != null)
            .Select(r => new { r.Id, r.CrewMemberId, r.ClearanceValidUntil, RecordedAt = r.ResultsRecordedAt!.Value })
            .ToListAsync(cancellationToken);
        if (cleared.Count == 0)
        {
            return [];
        }

        // Every outcome of those crew members, in or out of the scope: a newer one elsewhere must be able to say no.
        var crew = cleared.Select(c => c.CrewMemberId).Distinct().ToList();
        var outcomes = (await db.MedicalRequests.AsNoTracking()
                .Where(r => crew.Contains(r.CrewMemberId) && r.Clearance != null && r.ResultsRecordedAt != null)
                .Select(r => new { r.CrewMemberId, r.Id, r.Stage, Clearance = r.Clearance!.Value, r.ClearanceValidUntil, RecordedAt = r.ResultsRecordedAt!.Value })
                .ToListAsync(cancellationToken))
            .ToLookup(o => o.CrewMemberId, o => new RecordedOutcome(o.Id, o.Stage, o.Clearance, o.ClearanceValidUntil, o.RecordedAt));
        return [.. cleared.Select(c => new ClearedRequest(
            new RecordedOutcome(c.Id, MedicalRequestStage.Completed, MedicalClearance.Cleared, c.ClearanceValidUntil, c.RecordedAt),
            [.. outcomes[c.CrewMemberId]]))];
    }

    public async Task<IReadOnlyList<TrackingFacts>> FactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken)
    {
        var facts = new List<TrackingFacts>(requestIds.Count);
        foreach (var ids in requestIds.Chunk(FactsBatch))
        {
            facts.AddRange(await BatchAsync(ids, cancellationToken));
        }

        return facts;
    }

    private async Task<IEnumerable<TrackingFacts>> BatchAsync(int[] ids, CancellationToken cancellationToken)
    {
        var requests = await db.MedicalRequests.AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .Select(r => new
            {
                r.Id,
                r.Stage,
                r.RequestedAt,
                r.CompletedAt,
                r.ResultsRecordedAt,
                r.AppointmentDate,
                r.AppointmentTimeZoneId,
                Target = db.MedicalRequestPurposes.Where(p => p.Id == r.PurposeId).Select(p => p.SlaTargetWorkingDays).FirstOrDefault(),
                Steps = db.MedicalRequestProcessSnapshots.Where(s => s.MedicalRequestId == r.Id).Select(s => s.Steps).FirstOrDefault(),
                EscalationOpen = db.ChangeRequests.Any(c => c.MedicalRequestId == r.Id && c.Kind == ChangeRequestKind.Escalation
                    && (c.Status == ChangeRequestStatus.Open || c.Status == ChangeRequestStatus.InReview)),
            })
            .ToListAsync(cancellationToken);
        // The notes are never read: the rules need only what and when.
        var history = (await db.MedicalRequestStatusHistory.AsNoTracking()
                .Where(h => ids.Contains(h.MedicalRequestId))
                .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
                .Select(h => new { h.MedicalRequestId, h.FromStatus, h.ToStatus, h.ChangedAt, h.ChangedBy })
                .ToListAsync(cancellationToken))
            .ToLookup(h => h.MedicalRequestId, h => new StatusChangeView(h.FromStatus, h.ToStatus, h.ChangedAt, h.ChangedBy));
        var requirements = await DocumentReviewReads.RequirementsAsync(db, ids, cancellationToken);
        var documents = await DocumentReviewReads.DocumentStatesAsync(db, ids, cancellationToken);
        var clarifications = await RequestClarifications.SentAsync(db, ids, cancellationToken);
        return requests.Select(r => new TrackingFacts(
            r.Id,
            r.RequestedAt,
            [.. history[r.Id]],
            new RequestIssueFacts(
                SlaCalculator.FactsFor(r.Stage, [.. history[r.Id]], r.RequestedAt, r.CompletedAt, r.Target, r.ResultsRecordedAt),
                r.AppointmentDate,
                r.AppointmentTimeZoneId,
                r.EscalationOpen,
                ProcessSnapshotJson.Read(r.Steps),
                [.. requirements[r.Id]],
                [.. documents[r.Id]])
            {
                Paused = ClarificationRules.Paused(clarifications[r.Id]),
            }));
    }

    public async Task<IReadOnlyList<TrackingExportFacts>> ExportFactsAsync(IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken)
    {
        var ids = requestIds.ToList();
        return await (
                from r in db.MedicalRequests.AsNoTracking()
                where ids.Contains(r.Id)
                join u in db.RequestingUnits on r.RequestingUnitId equals u.Id
                select new TrackingExportFacts(
                    r.Id,
                    u.Name,
                    r.TargetCompletionDate,
                    r.CompletedAt,
                    r.Stage == MedicalRequestStage.Completed
                        ? db.MedicalRequestSlaOutcomes.Where(o => o.MedicalRequestId == r.Id).Select(o => o.OverallDays).FirstOrDefault()
                        : null))
            .ToListAsync(cancellationToken);
    }

    public async Task<TrackingMatchData> MatchAsync(int requestId, CancellationToken cancellationToken) =>
        await (
                from r in db.MedicalRequests.AsNoTracking()
                where r.Id == requestId
                join u in db.RequestingUnits on r.RequestingUnitId equals u.Id
                select new TrackingMatchData(
                    r.CrewMember.Position,
                    db.CrewDeployments.Where(d => d.Id == r.DeploymentId).Select(d => d.Vessel.Name).FirstOrDefault(),
                    u.Name))
            .SingleAsync(cancellationToken);

    /// <summary>The scope's requests that match the filter: the start of every read here.</summary>
    private async Task<IQueryable<MedicalRequest>> MatchesAsync(TrackingFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var requests = await RequestScopeReads.InAsync(db, filter.Scope, viewer, cancellationToken);
        if (filter.Stages is { } stages)
        {
            requests = requests.Where(r => stages.Contains(r.Stage));
        }

        if (filter.ServiceTypeId is { } purposeId)
        {
            requests = requests.Where(r => r.PurposeId == purposeId);
        }

        if (filter.ClinicId is { } clinicId)
        {
            requests = requests.Where(r => r.ClinicId == clinicId);
        }

        if (filter.CrewId is { } crewId)
        {
            requests = requests.Where(r => r.CrewMemberId == crewId);
        }

        if (filter.From is not null || filter.To is not null)
        {
            // Whole days on the company's calendar.
            var calendar = await calendars.GetAsync(cancellationToken);
            if (filter.From is { } from)
            {
                var start = calendar.StartOf(from).ToUniversalTime();
                requests = requests.Where(r => r.RequestedAt >= start);
            }

            if (filter.To is { } to)
            {
                var end = calendar.StartOf(to.AddDays(1)).ToUniversalTime();
                requests = requests.Where(r => r.RequestedAt < end);
            }
        }

        if (filter.Ids is { } chosen)
        {
            var ids = chosen.ToList();
            requests = requests.Where(r => ids.Contains(r.Id));
        }

        if (filter.Text is { } text)
        {
            requests = WithText(db, requests, text);
        }

        return filter.Search is { } search ? Found(requests, search) : requests;
    }

    /// <summary>The search box of the hub and the Approvals queue: number, crew, clinic or purpose.</summary>
    internal static IQueryable<MedicalRequest> WithText(ImmunoCareDbContext db, IQueryable<MedicalRequest> requests, string text)
    {
        var pattern = LikePattern.Contains(text);
        return requests.Where(r =>
            (r.SubmissionNumber != null && EF.Functions.ILike(r.SubmissionNumber, pattern, LikePattern.Escape))
            || EF.Functions.ILike(r.CrewMember.EmployeeNumber, pattern, LikePattern.Escape)
            || EF.Functions.ILike(r.CrewMember.FamilyName + ", " + r.CrewMember.GivenName, pattern, LikePattern.Escape)
            || EF.Functions.ILike(r.CrewMember.GivenName + " " + r.CrewMember.FamilyName, pattern, LikePattern.Escape)
            || (r.Clinic != null && EF.Functions.ILike(r.Clinic.Name, pattern, LikePattern.Escape))
            || db.MedicalRequestPurposes.Any(p => p.Id == r.PurposeId && EF.Functions.ILike(p.Name, pattern, LikePattern.Escape)));
    }

    /// <summary>"Track Another Request" (decision 3).</summary>
    private static IQueryable<MedicalRequest> Found(IQueryable<MedicalRequest> requests, TrackingSearchTerm search)
    {
        switch (search.By)
        {
            case TrackingSearchBy.RequestId when LastDigits().IsMatch(search.Value):
                return requests.Where(r => r.SubmissionNumber != null && r.SubmissionNumber.EndsWith(search.Value));
            case TrackingSearchBy.RequestId:
                // The whole number. A draft's number is stored elsewhere and never matches.
                var number = search.Value.ToUpperInvariant();
                return requests.Where(r => r.SubmissionNumber == number);
            case TrackingSearchBy.CrewId:
                var prefix = LikePattern.EscapeText(search.Value) + "%";
                return requests.Where(r => EF.Functions.ILike(r.CrewMember.EmployeeNumber, prefix, LikePattern.Escape));
            case TrackingSearchBy.CrewName:
                var name = LikePattern.Contains(search.Value);
                return requests.Where(r => EF.Functions.ILike(r.CrewMember.FamilyName + ", " + r.CrewMember.GivenName, name, LikePattern.Escape)
                    || EF.Functions.ILike(r.CrewMember.GivenName + " " + r.CrewMember.FamilyName, name, LikePattern.Escape));
            case TrackingSearchBy.ClinicRef:
                // Lower case on both sides, as IX_MedicalRequests_ScheduleReference_Lower.
                var reference = search.Value.ToLowerInvariant();
                return requests.Where(r => r.ScheduleReference != null && r.ScheduleReference.ToLower() == reference);
            default:
                throw new ArgumentOutOfRangeException(nameof(search), search.By, null);
        }
    }

    /// <summary>Every order ends with the id, so pages never repeat or skip a row. Missing values go last either way.</summary>
    private static IQueryable<MedicalRequest> Ordered(IQueryable<MedicalRequest> requests, TrackingSort sort, bool descending) => (sort, descending) switch
    {
        (TrackingSort.Requested, false) => requests.OrderBy(r => r.RequestedAt == null).ThenBy(r => r.RequestedAt).ThenBy(r => r.Id),
        (TrackingSort.Requested, true) => requests.OrderBy(r => r.RequestedAt == null).ThenByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id),
        (TrackingSort.Appointment, false) =>
            requests.OrderBy(r => r.AppointmentDate == null).ThenBy(r => r.AppointmentDate).ThenBy(r => r.AppointmentStartTime).ThenBy(r => r.Id),
        (TrackingSort.Appointment, true) =>
            requests.OrderBy(r => r.AppointmentDate == null).ThenByDescending(r => r.AppointmentDate).ThenByDescending(r => r.AppointmentStartTime).ThenByDescending(r => r.Id),
        (TrackingSort.Crew, false) => requests.OrderBy(r => r.CrewMember.FamilyName).ThenBy(r => r.CrewMember.GivenName).ThenBy(r => r.Id),
        (TrackingSort.Crew, true) =>
            requests.OrderByDescending(r => r.CrewMember.FamilyName).ThenByDescending(r => r.CrewMember.GivenName).ThenByDescending(r => r.Id),
        (TrackingSort.Target, false) => requests.OrderBy(r => r.TargetCompletionDate).ThenBy(r => r.Id),
        (TrackingSort.Target, true) => requests.OrderByDescending(r => r.TargetCompletionDate).ThenByDescending(r => r.Id),
        // Statuses are stored as text, so the workflow's order is given: the steps, then Rejected and Cancelled.
        (TrackingSort.Status, false) => ByStatus(requests).ThenBy(r => r.Id),
        (TrackingSort.Status, true) => ByStatusDescending(requests).ThenByDescending(r => r.Id),
        _ => throw new ArgumentOutOfRangeException(nameof(sort), sort, null),
    };

    private static IOrderedQueryable<MedicalRequest> ByStatus(IQueryable<MedicalRequest> requests) => requests.OrderBy(StatusRank);

    private static IOrderedQueryable<MedicalRequest> ByStatusDescending(IQueryable<MedicalRequest> requests) => requests.OrderByDescending(StatusRank);

    private static readonly System.Linq.Expressions.Expression<Func<MedicalRequest, int>> StatusRank = r =>
        r.Stage == MedicalRequestStage.PendingApproval ? 0
        : r.Stage == MedicalRequestStage.Approved ? 1
        : r.Stage == MedicalRequestStage.Scheduled ? 2
        : r.Stage == MedicalRequestStage.InProgress ? 3
        : r.Stage == MedicalRequestStage.ForReview ? 4
        : r.Stage == MedicalRequestStage.Completed ? 5
        : r.Stage == MedicalRequestStage.Rejected ? 6 : 7;
}

/// <summary>The counts' minute in this server's memory. Two visits at once may both count; the later answer stays.</summary>
internal sealed class TrackingCountCache(IMemoryCache memory) : ITrackingCountCache
{
    public static readonly TimeSpan KeptFor = TimeSpan.FromSeconds(60);

    public async Task<T> GetAsync<T>(object key, Func<Task<T>> count, bool fresh = false) where T : class
    {
        if (!fresh && memory.TryGetValue(key, out T? kept) && kept is not null)
        {
            return kept;
        }

        var counted = await count();
        memory.Set(key, counted, KeptFor);
        return counted;
    }
}
