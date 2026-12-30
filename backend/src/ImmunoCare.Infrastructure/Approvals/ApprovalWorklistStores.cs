using System.Linq.Expressions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Approvals;

/// <summary>
/// The Approvals queue's reads (medical-request-actions.md, Part 3). Everything starts from
/// <see cref="RequestScopeReads"/>, so a request outside the viewer's scope reaches no tab and no count; the client filter
/// keeps every table to the session's company.
/// </summary>
internal sealed class ApprovalWorklistStore(ImmunoCareDbContext db, IWorkingCalendars calendars) : IApprovalWorklistStore
{
    /// <summary>The statuses after an approval. Cancelled isn't one: it can come before.</summary>
    private static readonly MedicalRequestStage[] AfterApproval =
    [
        MedicalRequestStage.Approved, MedicalRequestStage.Scheduled, MedicalRequestStage.InProgress, MedicalRequestStage.ForReview, MedicalRequestStage.Completed,
    ];

    public async Task<IReadOnlyList<PendingRequestFact>> PendingAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        // The rule itself is ApprovalWorklist.CanDecide; this only avoids reading what it would refuse. Someone who may
        // approve can open every submitted request, so no scope is needed.
        if (!viewer.CanApprove)
        {
            return [];
        }

        var waiting = await SubmittedInAsync(
            calendars, WhereFilter(db, db.MedicalRequests.AsNoTracking().Where(r => r.Stage == MedicalRequestStage.PendingApproval), filter), filter, cancellationToken);
        var rows = await waiting
            .Where(r => (r.SubmittedBy ?? r.CreatedBy) != viewer.UserId)
            .Select(r => new
            {
                r.Id,
                r.Stage,
                r.Priority,
                Submitter = r.SubmittedBy ?? r.CreatedBy,
                SubmittedAt = r.RequestedAt ?? r.CreatedAt,
                Steps = db.MedicalRequestProcessSnapshots.Where(s => s.MedicalRequestId == r.Id).Select(s => s.Steps).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        var clarifications = await RequestClarifications.SentAsync(db, [.. rows.Select(r => r.Id)], cancellationToken);
        return
        [
            .. rows.Select(r => new PendingRequestFact(
                r.Id, r.Stage, r.Priority, r.Submitter, r.SubmittedAt, ProcessSnapshotJson.Read(r.Steps), ClarificationRules.Paused(clarifications[r.Id]))),
        ];
    }

    public async Task<IReadOnlyDictionary<int, MedicalRequestPriority>> PrioritiesAsync(
        IReadOnlyCollection<int> requestIds, ApprovalsFilter filter, CancellationToken cancellationToken)
    {
        var ids = requestIds.ToList();
        return await WhereFilter(db, db.MedicalRequests.AsNoTracking().Where(r => ids.Contains(r.Id)), filter)
            .Select(r => new { r.Id, r.Priority })
            .ToDictionaryAsync(r => r.Id, r => r.Priority, cancellationToken);
    }

    public async Task<(IReadOnlyList<int> Ids, int Total)> PageAsync(ApprovalsListQuery query, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var matches = await TabAsync(query.Tab, await FilteredAsync(query.Filter, viewer, cancellationToken), query.Filter, cancellationToken);
        var total = await matches.CountAsync(cancellationToken);
        var ordered = query.Sort switch
        {
            ApprovalsSort.Decided => DecidedLast(matches),
            ApprovalsSort.Submitted => matches.OrderBy(r => r.RequestedAt == null).ThenByDescending(r => r.RequestedAt).ThenByDescending(r => r.Id),
            _ => matches.OrderBy(Rank).ThenBy(r => r.RequestedAt == null).ThenBy(r => r.RequestedAt).ThenBy(r => r.Id),
        };
        var ids = await ordered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).Select(r => r.Id).ToListAsync(cancellationToken);
        return (ids, total);
    }

    public async Task<ApprovalsCounts> CountsAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var requests = await FilteredAsync(filter, viewer, cancellationToken);
        async Task<int> Count(ApprovalsTab tab) => await (await TabAsync(tab, requests, filter, cancellationToken)).CountAsync(cancellationToken);
        return new ApprovalsCounts(
            0, await Count(ApprovalsTab.Approved), await Count(ApprovalsTab.Rejected), await Count(ApprovalsTab.Escalated), await Count(ApprovalsTab.All));
    }

    public async Task<IReadOnlyList<ApprovalRequestRow>> RowsAsync(
        IReadOnlyCollection<int> requestIds, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        if (requestIds.Count == 0)
        {
            return [];
        }

        var ids = requestIds.ToList();
        var who = await RequestScopeReads.WithUnitsAsync(db, viewer, cancellationToken);
        var codes = (await ChangeRequestVisibility.RoleCodesAsync(db, viewer.UserId, cancellationToken)).ToArray();
        var named = ChangeRequestVisibility.NamedRequestIds(db, viewer.UserId, codes);
        var asked = RequestScopeReads.ClarifiedRequestIds(db, viewer.UserId);
        var rows = await (
                from r in RequestScopeReads.In(db, RequestScope.Accessible, who, codes, withClarified: true)
                where ids.Contains(r.Id)
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                join u in db.RequestingUnits on r.RequestingUnitId equals u.Id
                select new
                {
                    r.Id,
                    Number = r.SubmissionNumber ?? r.RequestNumber,
                    r.Version,
                    r.Stage,
                    r.Priority,
                    r.CrewMemberId,
                    r.CrewMember.FamilyName,
                    r.CrewMember.GivenName,
                    r.CrewMember.EmployeeNumber,
                    Purpose = new NamedReference(p.Id, p.Name),
                    Unit = new NamedReference(u.Id, u.Name),
                    Vessel = db.CrewDeployments.Where(d => d.Id == r.DeploymentId).Select(d => d.Vessel.Name).FirstOrDefault(),
                    r.ClinicId,
                    ClinicName = r.Clinic == null ? null : r.Clinic.Name,
                    r.AppointmentDate,
                    r.AppointmentStartTime,
                    r.TargetCompletionDate,
                    r.CreatedBy,
                    r.SubmittedBy,
                    SubmittedByName = db.Users.Where(x => x.Id == (r.SubmittedBy ?? r.CreatedBy)).Select(x => x.DisplayName).FirstOrDefault(),
                    r.RequestedAt,
                    Steps = db.MedicalRequestProcessSnapshots.Where(s => s.MedicalRequestId == r.Id).Select(s => s.Steps).FirstOrDefault(),
                    EscalationOpen = db.ChangeRequests.Any(c => c.MedicalRequestId == r.Id && c.Kind == ChangeRequestKind.Escalation
                        && (c.Status == ChangeRequestStatus.Open || c.Status == ChangeRequestStatus.InReview)),
                    r.RequestingUnitId,
                    Assignee = db.MedicalRequestAssignments
                        .Where(a => a.MedicalRequestId == r.Id && a.EndedAt == null).Select(a => (int?)a.AssigneeUserId).FirstOrDefault(),
                    Named = named.Contains(r.Id),
                    Asked = asked.Contains(r.Id),
                })
            .ToListAsync(cancellationToken);

        var clarifications = await RequestClarifications.SentAsync(db, ids, cancellationToken);

        // Read apart: as a part of the query above, PostgreSQL ranks every decision of the company first.
        var decisions = (await Decisions
                .Where(h => ids.Contains(h.MedicalRequestId))
                .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
                .Select(h => new
                {
                    h.MedicalRequestId,
                    Fact = new RequestDecisionFact(
                        h.ToStatus == MedicalRequestStage.Approved, h.ChangedAt, h.ChangedBy,
                        db.Users.Where(x => x.Id == h.ChangedBy).Select(x => x.DisplayName).FirstOrDefault()),
                })
                .ToListAsync(cancellationToken))
            .GroupBy(h => h.MedicalRequestId)
            .ToDictionary(g => g.Key, g => g.First().Fact);
        return [.. rows.Select(r => new ApprovalRequestRow(
            r.Id,
            r.Number,
            r.Version,
            r.Stage,
            r.Priority,
            r.CrewMemberId,
            $"{r.FamilyName.Trim()}, {r.GivenName.Trim()}",
            r.EmployeeNumber,
            r.Purpose,
            r.Unit,
            r.Vessel,
            r.ClinicId is null
                ? null
                : new TrackingClinicView(r.ClinicId, r.ClinicName, r.AppointmentDate, r.AppointmentStartTime?.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture)),
            r.TargetCompletionDate,
            r.SubmittedBy ?? r.CreatedBy,
            r.SubmittedByName,
            r.RequestedAt,
            ProcessSnapshotJson.Read(r.Steps),
            ClarificationRules.Paused(clarifications[r.Id]),
            ClarificationRules.StateOf([.. clarifications[r.Id]]),
            decisions.GetValueOrDefault(r.Id),
            r.EscalationOpen,
            RequestAccessRules.For(new RequestAccessFacts(r.Stage, r.CreatedBy, r.SubmittedBy, r.RequestingUnitId, r.Assignee, r.Named) { ClarificationSentToViewer = r.Asked }, who)))];
    }

    public async Task<ApprovalsFilterOptionsView> FilterOptionsAsync(RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        // The scope is read once, then the names of what it found, as the hub does.
        var used = await (await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken))
            .Select(r => new { r.RequestingUnitId, r.PurposeId, r.ClinicId })
            .Distinct()
            .ToListAsync(cancellationToken);
        var units = used.Select(u => u.RequestingUnitId).Distinct().ToList();
        var purposes = used.Select(u => u.PurposeId).Distinct().ToList();
        var clinics = used.Where(u => u.ClinicId is not null).Select(u => u.ClinicId!.Value).Distinct().ToList();
        return new ApprovalsFilterOptionsView(
            await db.RequestingUnits.AsNoTracking().Where(u => units.Contains(u.Id)).OrderBy(u => u.Name).ThenBy(u => u.Id)
                .Select(u => new NamedReference(u.Id, u.Name)).ToListAsync(cancellationToken),
            await db.MedicalRequestPurposes.AsNoTracking().Where(p => purposes.Contains(p.Id)).OrderBy(p => p.Name).ThenBy(p => p.Id)
                .Select(p => new NamedReference(p.Id, p.Name)).ToListAsync(cancellationToken),
            await db.Clinics.AsNoTracking().Where(c => clinics.Contains(c.Id)).OrderBy(c => c.Name).ThenBy(c => c.Id)
                .Select(c => new NamedReference(c.Id, c.Name)).ToListAsync(cancellationToken));
    }

    // ---- The queries ----

    /// <summary>The scope with every filter but the dates, which mean something else in Approved and Rejected.</summary>
    private async Task<IQueryable<MedicalRequest>> FilteredAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        WhereFilter(db, await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken), filter);

    /// <summary>The filter on requests waiting for approval, with the dates of their submission; for the clarification tabs too.</summary>
    internal static Task<IQueryable<MedicalRequest>> WaitingAsync(
        ImmunoCareDbContext db, IWorkingCalendars calendars, IQueryable<MedicalRequest> requests, ApprovalsFilter filter, CancellationToken cancellationToken) =>
        SubmittedInAsync(calendars, WhereFilter(db, requests.Where(r => r.Stage == MedicalRequestStage.PendingApproval), filter), filter, cancellationToken);

    private static IQueryable<MedicalRequest> WhereFilter(ImmunoCareDbContext db, IQueryable<MedicalRequest> requests, ApprovalsFilter filter)
    {
        if (filter.RequestingUnitId is { } unitId)
        {
            requests = requests.Where(r => r.RequestingUnitId == unitId);
        }

        if (filter.ServiceTypeId is { } purposeId)
        {
            requests = requests.Where(r => r.PurposeId == purposeId);
        }

        if (filter.ClinicId is { } clinicId)
        {
            requests = requests.Where(r => r.ClinicId == clinicId);
        }

        if (filter.Priorities is { } priorities)
        {
            requests = requests.Where(r => priorities.Contains(r.Priority));
        }

        return filter.Text is { } text ? RequestTrackingStore.WithText(db, requests, text) : requests;
    }

    /// <summary>A tab's requests, by the dates that fit it.</summary>
    private async Task<IQueryable<MedicalRequest>> TabAsync(
        ApprovalsTab tab, IQueryable<MedicalRequest> requests, ApprovalsFilter filter, CancellationToken cancellationToken)
    {
        switch (tab)
        {
            case ApprovalsTab.Approved:
                return await DecidedInAsync(requests, MedicalRequestStage.Approved, AfterApproval, filter, cancellationToken);
            case ApprovalsTab.Rejected:
                return await DecidedInAsync(requests, MedicalRequestStage.Rejected, [MedicalRequestStage.Rejected], filter, cancellationToken);
            case ApprovalsTab.Escalated:
                return await SubmittedInAsync(
                    calendars,
                    requests.Where(r => db.ChangeRequests.Any(c => c.MedicalRequestId == r.Id && c.Kind == ChangeRequestKind.Escalation
                        && (c.Status == ChangeRequestStatus.Open || c.Status == ChangeRequestStatus.InReview))),
                    filter, cancellationToken);
            case ApprovalsTab.All:
                return await SubmittedInAsync(calendars, requests, filter, cancellationToken);
            default:
                throw new ArgumentOutOfRangeException(nameof(tab), tab, "Pending isn't a scoped tab.");
        }
    }

    /// <summary>
    /// Requests the history says were decided so, whatever happened later. Older ones without a recorded decision count by
    /// their status, as <see cref="ApprovalWorklist.StatusOf"/> shows them; they have no date, so a date range leaves them out.
    /// </summary>
    private async Task<IQueryable<MedicalRequest>> DecidedInAsync(
        IQueryable<MedicalRequest> requests, MedicalRequestStage decision, MedicalRequestStage[] statuses, ApprovalsFilter filter, CancellationToken cancellationToken)
    {
        var decisions = db.MedicalRequestStatusHistory.Where(h => h.FromStatus == MedicalRequestStage.PendingApproval);
        if (filter.From is null && filter.To is null)
        {
            return requests.Where(r => decisions.Any(h => h.MedicalRequestId == r.Id && h.ToStatus == decision)
                || (statuses.Contains(r.Stage) && !decisions.Any(h => h.MedicalRequestId == r.Id
                    && (h.ToStatus == MedicalRequestStage.Approved || h.ToStatus == MedicalRequestStage.Rejected))));
        }

        var (from, to) = await DaysAsync(calendars, filter, cancellationToken);
        return requests.Where(r => decisions.Any(h => h.MedicalRequestId == r.Id && h.ToStatus == decision && h.ChangedAt >= from && h.ChangedAt < to));
    }

    private static async Task<IQueryable<MedicalRequest>> SubmittedInAsync(
        IWorkingCalendars calendars, IQueryable<MedicalRequest> requests, ApprovalsFilter filter, CancellationToken cancellationToken)
    {
        if (filter.From is null && filter.To is null)
        {
            return requests;
        }

        var (from, to) = await DaysAsync(calendars, filter, cancellationToken);
        return requests.Where(r => r.RequestedAt >= from && r.RequestedAt < to);
    }

    /// <summary>Whole days on the company's calendar.</summary>
    private static async Task<(DateTimeOffset From, DateTimeOffset To)> DaysAsync(IWorkingCalendars calendars, ApprovalsFilter filter, CancellationToken cancellationToken)
    {
        var calendar = await calendars.GetAsync(cancellationToken);
        return (
            filter.From is { } from ? calendar.StartOf(from).ToUniversalTime() : DateTimeOffset.MinValue,
            filter.To is { } to ? calendar.StartOf(to.AddDays(1)).ToUniversalTime() : DateTimeOffset.MaxValue);
    }

    /// <summary>The first approval or rejection of a new request is its decision.</summary>
    private IQueryable<MedicalRequestStatusChange> Decisions =>
        db.MedicalRequestStatusHistory.AsNoTracking().Where(h => h.FromStatus == MedicalRequestStage.PendingApproval
            && (h.ToStatus == MedicalRequestStage.Approved || h.ToStatus == MedicalRequestStage.Rejected));

    /// <summary>The latest decision first; requests without a recorded one last.</summary>
    private IQueryable<MedicalRequest> DecidedLast(IQueryable<MedicalRequest> requests) =>
        from r in requests
        join d in Decisions.GroupBy(h => h.MedicalRequestId).Select(g => new { RequestId = g.Key, At = (DateTimeOffset?)g.Min(h => h.ChangedAt) })
            on r.Id equals d.RequestId into found
        from d in found.DefaultIfEmpty()
        orderby d.At == null, d.At descending, r.Id descending
        select r;

    // Priorities are stored as text; the order is ApprovalWorklist.Rank.
    private static readonly Expression<Func<MedicalRequest, int>> Rank = r =>
        r.Priority == MedicalRequestPriority.Critical ? 0 : r.Priority == MedicalRequestPriority.Urgent ? 1 : 2;
}

/// <summary>The facts behind the Approval Summary.</summary>
internal sealed class ApprovalSummaryStore(ImmunoCareDbContext db, IWorkingCalendars calendars) : IApprovalSummaryStore
{
    public async Task<ApprovalSummaryFacts?> FactsAsync(int requestId, RequestScopeViewer viewer, bool withClearance, CancellationToken cancellationToken)
    {
        var request = await (
                from r in await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken)
                where r.Id == requestId
                select new
                {
                    r.Version,
                    r.Stage,
                    Submitter = r.SubmittedBy ?? r.CreatedBy,
                    r.CrewMemberId,
                    CrewActive = r.CrewMember.IsActive,
                    r.PurposeId,
                    PurposeCode = db.MedicalRequestPurposes.Where(p => p.Id == r.PurposeId).Select(p => p.Code).First(),
                    Services = db.MedicalRequestServices.Where(s => s.MedicalRequestId == r.Id).Select(s => s.ServiceTypeId).ToList(),
                    Deployment = db.CrewDeployments.Where(d => d.Id == r.DeploymentId)
                        .Select(d => new { Status = (DeploymentStatus?)d.Status, JoiningDate = (DateOnly?)d.JoiningDate }).FirstOrDefault(),
                    r.CoverageType,
                    r.CompanySharePercent,
                    r.ClinicId,
                    r.AppointmentDate,
                    r.AppointmentStartTime,
                })
            .SingleOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return null;
        }

        var clinic = request.ClinicId is { } clinicId ? await ClinicQueries.FactsAsync(db, clinicId, cancellationToken) : null;
        var others = clinic is not null && request is { AppointmentDate: { } date, AppointmentStartTime: { } time }
            ? await SlotBookingQueries.CountAsync(db, requestId, clinic.Id, date, time, cancellationToken)
            : 0;
        var policies = await db.CoveragePolicies.AsNoTracking().ToListAsync(cancellationToken);
        var clearance = withClearance
            ? await db.CrewMedicalClearances.AsNoTracking()
                .Where(c => c.CrewMemberId == request.CrewMemberId && c.PurposeId == request.PurposeId && !c.Superseded && c.MedicalRequestId != requestId)
                .OrderByDescending(c => c.ClearedOn).ThenByDescending(c => c.Id)
                .Select(c => new { c.ClearedOn, c.ValidUntil })
                .FirstOrDefaultAsync(cancellationToken)
            : null;
        var calendar = await calendars.GetAsync(cancellationToken);
        return new ApprovalSummaryFacts(
            requestId,
            request.Version,
            request.Stage,
            request.Submitter,
            request.CrewMemberId,
            request.CrewActive,
            request.PurposeCode,
            HasDepartment: true, // the database requires it
            request.Services,
            request.Deployment?.Status,
            request.Deployment?.JoiningDate,
            request.CoverageType,
            request.CompanySharePercent,
            CoverageDefault.From(policies, request.PurposeId),
            clinic,
            request.AppointmentDate,
            request.AppointmentStartTime,
            others,
            await DocumentReviewReads.RequirementsAsync(db, requestId, cancellationToken),
            await DocumentReviewReads.DocumentsAsync(db, requestId, cancellationToken),
            clearance is null ? null : new EarlierClearance(calendar.DateOf(clearance.ClearedOn), clearance.ValidUntil))
        {
            OtherOpen = await OpenRequestQueries.OthersAsync(db, requestId, request.CrewMemberId, request.PurposeId, viewer, cancellationToken),
            DuplicateReason = await db.MedicalRequestStatusHistory.AsNoTracking()
                .Where(h => h.MedicalRequestId == requestId && h.FromStatus == MedicalRequestStage.Draft && h.ToStatus == MedicalRequestStage.PendingApproval)
                .Select(h => h.Note)
                .FirstOrDefaultAsync(cancellationToken),
        };
    }
}

/// <summary>The tiles' facts.</summary>
internal sealed class ApprovalsDashboardStore(ImmunoCareDbContext db) : IApprovalsDashboardStore
{
    public Task<bool> HasUnitsAsync(int userId, CancellationToken cancellationToken) =>
        db.RequestingUnitMembers.AsNoTracking().AnyAsync(m => m.UserId == userId, cancellationToken);

    public async Task<ApprovalsDashboardFacts> FactsAsync(
        RequestScopeViewer viewer, RequestScope? teamScope, ApprovalsPeriods periods, WorkingCalendar calendar, CancellationToken cancellationToken)
    {
        var today = periods.Today.ToUniversalTime();
        var accessible = await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken);

        // Still waiting, or left Pending Approval only since today began.
        var atDayStart = viewer.CanApprove
            ? await accessible.CountAsync(
                r => r.RequestedAt < today
                     && (r.SubmittedBy ?? r.CreatedBy) != viewer.UserId
                     && (r.Stage == MedicalRequestStage.PendingApproval
                         || db.MedicalRequestStatusHistory.Any(h => h.MedicalRequestId == r.Id && h.FromStatus == MedicalRequestStage.PendingApproval && h.ChangedAt >= today)),
                cancellationToken)
            : 0;

        var previousDay = calendar.StartOf(periods.PreviousWorkingDay);
        var since = (previousDay < periods.PreviousAverageFrom ? previousDay : periods.PreviousAverageFrom).ToUniversalTime();
        var approved = await (
                from h in db.MedicalRequestStatusHistory.AsNoTracking()
                where h.FromStatus == MedicalRequestStage.PendingApproval && h.ToStatus == MedicalRequestStage.Approved && h.ChangedAt >= since
                join r in accessible on h.MedicalRequestId equals r.Id
                select new { r.Id, SubmittedAt = r.RequestedAt ?? r.CreatedAt, h.ChangedAt })
            .ToListAsync(cancellationToken);

        var clarifications = await RequestClarifications.SentAsync(db, [.. approved.Select(a => a.Id).Distinct()], cancellationToken);

        var escalations = db.ChangeRequests.AsNoTracking()
            .Where(c => c.Kind == ChangeRequestKind.Escalation && accessible.Any(r => r.Id == c.MedicalRequestId));
        var escalatedNow = await escalations.CountAsync(c => c.Status == ChangeRequestStatus.Open || c.Status == ChangeRequestStatus.InReview, cancellationToken);
        var escalatedBefore = await escalations.CountAsync(
            c => c.SubmittedAt < today && (c.Status == ChangeRequestStatus.Open || c.Status == ChangeRequestStatus.InReview || c.FinishedAt >= today), cancellationToken);

        return new ApprovalsDashboardFacts(
            atDayStart,
            [.. approved.Select(a => new ApprovedRequestFact(a.SubmittedAt, a.ChangedAt, ClarificationRules.Paused(clarifications[a.Id])))],
            escalatedNow,
            escalatedBefore,
            teamScope is { } scope ? await SlaAsync(scope, viewer, cancellationToken) : null);
    }

    /// <summary>The open requests past approval, whose clock can run.</summary>
    private async Task<IReadOnlyList<SlaFacts>> SlaAsync(RequestScope scope, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var rows = await (await RequestScopeReads.InAsync(db, scope, viewer, cancellationToken))
            .Where(r => r.Stage == MedicalRequestStage.Approved || r.Stage == MedicalRequestStage.Scheduled
                || r.Stage == MedicalRequestStage.InProgress || r.Stage == MedicalRequestStage.ForReview)
            .Select(r => new
            {
                r.Stage,
                r.RequestedAt,
                r.CompletedAt,
                r.ResultsRecordedAt,
                Target = db.MedicalRequestPurposes.Where(p => p.Id == r.PurposeId).Select(p => p.SlaTargetWorkingDays).FirstOrDefault(),
                ApprovedAt = db.MedicalRequestStatusHistory
                    .Where(h => h.MedicalRequestId == r.Id && h.ToStatus == MedicalRequestStage.Approved).Min(h => (DateTimeOffset?)h.ChangedAt),
            })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => SlaCalculator.FactsFor(
            r.Stage,
            r.ApprovedAt is { } at ? [new StatusChangeView(MedicalRequestStage.PendingApproval, MedicalRequestStage.Approved, at, null)] : [],
            r.RequestedAt, r.CompletedAt, r.Target, r.ResultsRecordedAt))];
    }
}
