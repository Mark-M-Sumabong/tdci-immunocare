using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The Request Full Details page's reads (medical-request-detail.md, section 3). EF queries rather than hand-written
/// SQL, so the <c>ClientId</c> query filter scopes every table to the current client. Names are shown even for
/// lookups deactivated since the request was submitted.
/// </summary>
internal sealed class RequestDetailStore(ImmunoCareDbContext db) : IRequestDetailStore
{
    public async Task<RequestDetailData?> FindAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        // Decision 8: a draft only for its creator; a submitted request for its creator, or anyone who can approve.
        // Request actions X-7: also anyone named on a step of one of its approvals, or told of an escalation.
        // Team Requests T-1: also its submitter and its responsible person, the unit's team, and holders of view-all.
        var codes = (await Approvals.ChangeRequestVisibility.RoleCodesAsync(db, viewer.UserId, cancellationToken)).ToArray();
        viewer = await RequestScopeReads.WithUnitsAsync(db, viewer, cancellationToken);
        var visible = RequestScopeReads.Readable(db, viewer, codes);
        var named = Approvals.ChangeRequestVisibility.NamedRequestIds(db, viewer.UserId, codes);
        var asked = RequestScopeReads.ClarifiedRequestIds(db, viewer.UserId);
        var row = await (
                from r in visible
                where r.Id == requestId
                join p in db.MedicalRequestPurposes on r.PurposeId equals p.Id
                join u in db.RequestingUnits on r.RequestingUnitId equals u.Id
                select new
                {
                    Request = r,
                    Crew = new CrewSummaryData(
                        r.CrewMember.Id, r.CrewMember.FamilyName, r.CrewMember.GivenName, r.CrewMember.EmployeeNumber,
                        r.CrewMember.Position, r.CrewMember.IsActive),
                    PurposeName = p.Name,
                    p.SlaTargetWorkingDays,
                    UnitName = u.Name,
                    Deployment = db.CrewDeployments
                        .Where(d => d.Id == r.DeploymentId)
                        .Select(d => new { VesselName = d.Vessel.Name, d.JoiningDate })
                        .SingleOrDefault(),
                    Package = db.MedicalPackages
                        .Where(k => k.Id == r.PackageId)
                        .Select(k => new { k.Name, k.TypicalTurnaroundWorkingDays })
                        .SingleOrDefault(),
                    ClinicName = r.Clinic == null ? null : r.Clinic.Name,
                    ClinicAddress = r.Clinic == null ? null : r.Clinic.Address,
                    ClinicCity = r.Clinic == null ? null : r.Clinic.City,
                    ClinicPhone = r.Clinic == null ? null : r.Clinic.Phone,
                    ClinicEmail = r.Clinic == null ? null : r.Clinic.Email,
                    AssigneeUserId = db.MedicalRequestAssignments
                        .Where(a => a.MedicalRequestId == r.Id && a.EndedAt == null)
                        .Select(a => (int?)a.AssigneeUserId)
                        .FirstOrDefault(),
                    NamesViewer = named.Contains(r.Id),
                    Asked = asked.Contains(r.Id),
                    AwaitsAnswer = db.RequestClarifications.Any(c => c.MedicalRequestId == r.Id && c.Status == ClarificationStatus.Open
                        && ((r.SubmittedBy ?? r.CreatedBy) == viewer.UserId || c.Recipients.Any(p => p.UserId == viewer.UserId))),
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
            .Select(h => new StatusChangeView(
                h.FromStatus, h.ToStatus, h.ChangedAt, h.ChangedBy, h.Note,
                // The journal has no client filter, so the client is named here. The key is JournalProjection.Key's.
                db.MedicalRequestEvents
                    .Where(e => e.ClientId == h.ClientId && e.SourceKey == "status:" + h.Id.ToString())
                    .Select(e => e.ActorRoles)
                    .FirstOrDefault()))
            .ToListAsync(cancellationToken);

        var request = row.Request;

        // M11: only a request checked in with Check In has an examination record; its counts drive the Next Action.
        ExaminationData? examination = null;
        if (request is { Stage: MedicalRequestStage.InProgress, CheckedInAt: { } checkedInAt })
        {
            var statuses = await db.MedicalRequestProcedures.AsNoTracking()
                .Where(p => p.MedicalRequestId == requestId && p.Kind != ProcedureKind.Evaluation)
                .Select(p => p.Status)
                .ToListAsync(cancellationToken);
            examination = new ExaminationData(checkedInAt, request.CheckedInBy, statuses.Count, statuses.Count(ProcedureStatuses.IsFinished));
        }

        // R11: only a request whose results were recorded with Record Results has a results record.
        ResultsData? results = null;
        if (request is { ResultsRecordedAt: { } recordedAt, MedicalResult: { } medicalResult, Clearance: { } clearance, ResultsReleasedAt: { } releasedAt })
        {
            var linked = await (
                    from d in db.MedicalRequestResultDocuments.AsNoTracking()
                    where d.MedicalRequestId == requestId
                    join a in db.MedicalRequestAttachments on d.MedicalRequestAttachmentId equals a.Id
                    orderby a.CreatedAt, a.Id
                    select new { a.Id, TypeCode = a.DocumentType.Code })
                .ToListAsync(cancellationToken);
            results = new ResultsData(
                medicalResult, clearance, request.RestrictionSummary, releasedAt, request.ClearanceValidUntil, recordedAt, request.ResultsRecordedBy,
                linked.Select(d => d.Id).ToList(),
                linked.FirstOrDefault(d => d.TypeCode == StandardDocumentTypes.ClearanceCertificateCode)?.Id);
        }

        // F10: only a request finalized with Finalize & Release has a finalization record. The disposition's name is shown
        // even if the reason was deactivated since; the receiving team is the client's current setting.
        FinalizationData? finalization = null;
        if (request is { Stage: MedicalRequestStage.Completed, FinalizedBy: { } finalizedBy, CompletedAt: { } finalizedAt })
        {
            var disposition = request.DispositionCode is { } code
                ? await db.DispositionReasons.AsNoTracking().Where(r => r.Code == code).Select(r => r.Name).SingleOrDefaultAsync(cancellationToken) ?? code
                : null;
            var team = await db.Clients.AsNoTracking()
                .Where(c => c.Id == request.ClientId).Select(c => c.ReceivingTeamName).SingleOrDefaultAsync(cancellationToken);
            finalization = new FinalizationData(finalizedAt, finalizedBy, request.ClosingNote, disposition, ReceivingTeams.Of(team));
        }

        // C6: only a request cancelled with Cancel has a cancellation record; the reason's name is kept even if deactivated.
        CancellationData? cancellation = null;
        if (request is { Stage: MedicalRequestStage.Cancelled, CancelledAt: { } cancelledAt, CancelledBy: { } cancelledBy, CancelReasonCode: { } reasonCode })
        {
            var reasonName = await db.CancelReasons.AsNoTracking()
                .Where(r => r.Code == reasonCode).Select(r => r.Name).SingleOrDefaultAsync(cancellationToken);
            cancellation = new CancellationData(cancelledAt, cancelledBy, reasonCode, reasonName ?? reasonCode);
        }

        // Decision 3 of the request actions: at most one of these waits for approval per request.
        var pendingChange = await db.ChangeRequests.AsNoTracking()
            .Where(c => c.MedicalRequestId == requestId
                        && c.Status == ChangeRequestStatus.PendingApproval
                        && (c.Kind == ChangeRequestKind.Edit || c.Kind == ChangeRequestKind.Reschedule || c.Kind == ChangeRequestKind.Cancellation))
            .Select(c => (ChangeRequestKind?)c.Kind)
            .FirstOrDefaultAsync(cancellationToken);

        // Decision 11: at most one is open, whatever else waits.
        var escalationLevel = await db.ChangeRequests.AsNoTracking()
            .Where(c => c.MedicalRequestId == requestId && c.Kind == ChangeRequestKind.Escalation
                        && (c.Status == ChangeRequestStatus.Open || c.Status == ChangeRequestStatus.InReview))
            .Select(c => c.EscalationLevel)
            .FirstOrDefaultAsync(cancellationToken);

        var access = new RequestAccessFacts(
            request.Stage, request.CreatedBy, request.SubmittedBy, request.RequestingUnitId, row.AssigneeUserId, row.NamesViewer)
        {
            ClarificationSentToViewer = row.Asked,
        };
        return new RequestDetailData(
            request.Id,
            request.Stage,
            request.RequestNumber,
            request.SubmissionNumber,
            request.CreatedBy,
            request.SubmittedBy,
            row.Crew,
            new NamedReference(request.PurposeId, row.PurposeName),
            row.SlaTargetWorkingDays,
            services,
            row.Deployment is { } deployment ? new DeploymentSummaryView(deployment.VesselName, deployment.JoiningDate) : null,
            row.UnitName,
            request.RequestType,
            request.RequestTypeOtherText,
            request.Priority,
            request.CoverageType,
            request.CompanySharePercent,
            request.RequestedAt,
            request.TargetCompletionDate,
            request.AppointmentDate,
            row.ClinicName,
            row.Package?.TypicalTurnaroundWorkingDays,
            request.CompletedAt,
            request.ReadinessSnapshot,
            history,
            new RequestedScheduleData(
                row.ClinicAddress, row.ClinicCity, request.AppointmentStartTime, request.AppointmentTimeZoneId, row.Package?.Name,
                request.ClinicId, row.ClinicPhone, row.ClinicEmail),
            request.Version,
            // S10: only a request confirmed with Confirm Schedule has a confirmation record.
            request.ScheduleConfirmedAt is { } confirmedAt
                ? new ScheduleConfirmationData(request.ScheduleReference, confirmedAt, request.ScheduleConfirmedBy, request.RescheduleCount)
                : null,
            examination,
            results,
            finalization,
            cancellation,
            pendingChange,
            escalationLevel,
            request.ReopenedFromId is { } fromId ? await LinkAsync(db.MedicalRequests.Where(r => r.Id == fromId)) : null,
            request.Stage == MedicalRequestStage.Cancelled ? await LinkAsync(db.MedicalRequests.Where(r => r.ReopenedFromId == requestId)) : null,
            request.Stage == MedicalRequestStage.Cancelled && await db.ChangeRequests.AsNoTracking().AnyAsync(
                c => c.MedicalRequestId == requestId && c.Kind == ChangeRequestKind.Reopen && c.Status == ChangeRequestStatus.PendingApproval, cancellationToken),
            // T-3: those who only read it get no actions.
            ReadOnly: RequestAccessRules.For(access, viewer) != RequestAccess.Act)
        {
            OnlyThroughClarification = RequestAccessRules.OnlyThroughClarification(access, viewer),
            AwaitsViewersAnswer = row.AwaitsAnswer,
        };

        // Decision 16: both ways, by number; CanOpen says whether to link it.
        Task<RequestLinkView?> LinkAsync(IQueryable<MedicalRequest> other) =>
            other.AsNoTracking()
                .Select(r => new RequestLinkView(r.Id, r.SubmissionNumber ?? r.RequestNumber, visible.Any(v => v.Id == r.Id)))
                .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<RequestDocumentData>> IncludedAttachmentsAsync(int requestId, CancellationToken cancellationToken) =>
        await db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => a.MedicalRequestId == requestId && a.IncludeInRequest && a.DeletedAt == null && a.Stage != DocumentStage.Communication)
            // D5: a replaced document isn't current; only the Documents tab's history lists it (its file stays readable).
            .Where(a => !db.MedicalRequestAttachments.Any(n => n.MedicalRequestId == a.MedicalRequestId && n.ReplacesAttachmentId == a.Id))
            .OrderBy(a => a.CreatedAt).ThenBy(a => a.Id)
            .Select(a => new RequestDocumentData(
                a.Id, a.OriginalFileName, a.DocumentType.Name, a.ContentType, a.SizeBytes, a.CreatedAt, a.Stage, a.DocumentType.Sensitivity, a.CreatedBy))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ScheduledProcedureView>> ProceduresAsync(int requestId, CancellationToken cancellationToken) =>
        await (
                from p in db.MedicalRequestProcedures.AsNoTracking()
                where p.MedicalRequestId == requestId
                orderby p.SortOrder, p.Id
                select new ScheduledProcedureView(
                    p.Id,
                    p.Name,
                    p.Kind,
                    p.IsConditional,
                    p.Status,
                    p.CompletedAt,
                    // The reason's name; its code when the client's lookup no longer has it.
                    p.WaiveReasonCode == null
                        ? null
                        : db.WaiveReasons.Where(w => w.Code == p.WaiveReasonCode).Select(w => w.Name).FirstOrDefault() ?? p.WaiveReasonCode,
                    // R4: the result with its code's name (the evaluation's code is the medical result: no name). Only
                    // the examinationResults section sends it, and only with clinical access.
                    p.ResultCode == null || p.ResultStatus == null
                        ? null
                        : new ProcedureResultData(
                            p.ResultCode,
                            db.ResultCodes.Where(c => c.Kind == p.Kind && c.Code == p.ResultCode).Select(c => c.Name).FirstOrDefault(),
                            p.ResultStatus.Value)))
            .ToListAsync(cancellationToken);

    public Task<IncludedDocumentFile?> IncludedAttachmentAsync(int requestId, int attachmentId, CancellationToken cancellationToken) =>
        db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => a.Id == attachmentId && a.MedicalRequestId == requestId && a.IncludeInRequest && a.DeletedAt == null && a.Stage != DocumentStage.Communication)
            .Select(a => new IncludedDocumentFile(a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.StorageKey, a.DocumentType.Sensitivity))
            .SingleOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyDictionary<int, string>> UserNamesAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        return await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);
    }

    public async Task<IReadOnlyList<ApproverRole>> ApproverRolesAsync(CancellationToken cancellationToken) =>
        await db.Roles.AsNoTracking()
            .Where(r => r.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsApprove))
            .OrderBy(r => r.Name)
            .Select(r => new ApproverRole(r.Code, r.Name))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<string>> UserApproverRolesAsync(int userId, CancellationToken cancellationToken) =>
        await db.UserRoles.AsNoTracking()
            .Where(ur => ur.UserId == userId && ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsApprove))
            .Select(ur => ur.Role!.Name)
            .Distinct()
            .OrderBy(name => name)
            .ToListAsync(cancellationToken);

    /// <summary>
    /// The Request Details tab's extras (medical-request-details-tab.md, section 3.1): the client's name, the remarks,
    /// the deployment's position and status, and the package's components without deliverables (Q5), in order.
    /// </summary>
    public async Task<RequestDetailsExtras> RequestDetailsExtrasAsync(int requestId, CancellationToken cancellationToken)
    {
        var row = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new
            {
                r.Remarks,
                r.PackageId,
                Company = db.Clients.Where(c => c.Id == r.ClientId).Select(c => c.Name).SingleOrDefault(),
                Deployment = db.CrewDeployments
                    .Where(d => d.Id == r.DeploymentId)
                    .Select(d => new { d.Position, Status = (DeploymentStatus?)d.Status })
                    .SingleOrDefault(),
            })
            .SingleAsync(cancellationToken);

        IReadOnlyList<RequestComponentView> components = row.PackageId is { } packageId
            ? await db.MedicalPackageInclusions.AsNoTracking()
                .Where(i => i.PackageId == packageId && i.Kind != ProcedureKind.Deliverable)
                .OrderBy(i => i.SortOrder).ThenBy(i => i.Id)
                .Select(i => new RequestComponentView(i.Name, i.IsConditional))
                .ToListAsync(cancellationToken)
            : [];
        return new RequestDetailsExtras(row.Company ?? string.Empty, row.Remarks, row.Deployment?.Position, row.Deployment?.Status, components);
    }
}

/// <summary>The current client's working calendar: its time zone and all its holidays (a few rows a year).</summary>
internal sealed class WorkingCalendars(ImmunoCareDbContext db, ICurrentClient currentClient) : IWorkingCalendars
{
    public async Task<WorkingCalendar> GetAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId
            ?? throw new InvalidOperationException("The working calendar needs a current client.");
        var timeZoneId = await db.Clients.AsNoTracking()
            .Where(c => c.Id == clientId)
            .Select(c => c.TimeZoneId)
            .SingleAsync(cancellationToken);
        var holidays = await db.ClientHolidays.AsNoTracking().Select(h => h.Date).ToListAsync(cancellationToken);
        return new WorkingCalendar(TimeZoneInfo.FindSystemTimeZoneById(timeZoneId), holidays);
    }
}

/// <summary>Reads the access log for decision 7. The log isn't client-filtered, so the client is named here.</summary>
internal sealed class RequestViewHistory(
    ImmunoCareDbContext db,
    ICurrentUser currentUser,
    ICurrentClient currentClient,
    TimeProvider clock) : IRequestViewHistory
{
    public async Task<bool> ViewedRecentlyAsync(int requestId, TimeSpan window, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is not { } userId || currentClient.ClientId is not { } clientId)
        {
            return false;
        }

        var since = clock.GetUtcNow() - window;
        // "request 12:" never matches "request 123: …": the colon ends the id.
        var prefix = $"request {requestId.ToString(System.Globalization.CultureInfo.InvariantCulture)}:";
        return await db.AccessLogs.AsNoTracking().AnyAsync(
            a => a.ClientId == clientId
                 && a.UserId == userId
                 && a.Event == AccessEvents.MedicalRequestViewed
                 && a.OccurredAt >= since
                 && a.Detail != null && a.Detail.StartsWith(prefix),
            cancellationToken);
    }
}
