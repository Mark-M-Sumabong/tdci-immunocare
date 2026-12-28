using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Approvals;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Communication;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.Approvals;

/// <summary>What the other stores need of clarifications (medical-request-actions.md, Part 3, decisions 5 and 7). Never a text.</summary>
internal static class RequestClarifications
{
    /// <summary>The sent clarifications of these requests, for the paused time and the state; without their recipients.</summary>
    public static async Task<ILookup<int, RequestClarification>> SentAsync(
        ImmunoCareDbContext db, IReadOnlyCollection<int> requestIds, CancellationToken cancellationToken)
    {
        var ids = requestIds.ToList();
        return (ids.Count == 0
                ? []
                : await db.RequestClarifications.AsNoTracking()
                    .Where(c => ids.Contains(c.MedicalRequestId) && c.Status != ClarificationStatus.Draft)
                    .ToListAsync(cancellationToken))
            .ToLookup(c => c.MedicalRequestId);
    }

    public static async Task<IReadOnlyList<ClarificationTimeFact>> TimesAsync(ImmunoCareDbContext db, int requestId, CancellationToken cancellationToken) =>
        await db.RequestClarifications.AsNoTracking()
            .Where(c => c.MedicalRequestId == requestId && c.Status != ClarificationStatus.Draft)
            .OrderBy(c => c.SentAt).ThenBy(c => c.Id)
            .Select(c => new ClarificationTimeFact(
                c.Id, c.Round, c.Status, c.SentAt!.Value,
                db.Users.Where(u => u.Id == c.RequestedBy).Select(u => u.DisplayName).FirstOrDefault(),
                c.AnsweredAt,
                db.Users.Where(u => u.Id == c.AnsweredBy).Select(u => u.DisplayName).FirstOrDefault(),
                c.EndedAt,
                db.Users.Where(u => u.Id == c.EndedBy).Select(u => u.DisplayName).FirstOrDefault()))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Ends the request's clarification with its decision or cancellation. Called under the request's row lock, before the
    /// caller's save: both or neither. The people an unanswered one waited for are told it needs no answer any more.
    /// </summary>
    public static async Task CloseAsync(
        ImmunoCareDbContext db, IRequestJournal journal, int requestId, int by, DateTimeOffset at, ClarificationEnd reason, CancellationToken cancellationToken)
    {
        var cancelled = reason == ClarificationEnd.RequestCancelled;
        var active = await db.RequestClarifications.Include(c => c.Recipients)
            .Where(c => c.MedicalRequestId == requestId
                && (c.Status == ClarificationStatus.Answered || (cancelled && c.Status == ClarificationStatus.Open)))
            .ToListAsync(cancellationToken);
        foreach (var clarification in active)
        {
            if (clarification.Status == ClarificationStatus.Open)
            {
                db.InAppNotifications.AddRange(clarification.Recipients.Select(r => r.UserId).Append(clarification.RequestedBy).Distinct()
                    .Where(userId => userId != by)
                    .Select(userId => new InAppNotification
                    {
                        ClientId = clarification.ClientId,
                        UserId = userId,
                        Kind = NotificationKind.ClarificationWithdrawn,
                        MedicalRequestId = requestId,
                        ThreadId = clarification.ThreadId,
                    }));
            }

            journal.Append(ClarificationRules.Close(clarification, by, at, reason));
        }
    }
}

/// <summary>The clarification commands' database work: one transaction under the request's row lock.</summary>
internal sealed class ClarificationStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IClarificationStore
{
    public async Task<IClarificationSession?> BeginAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        if (currentClient.ClientId is not { } clientId)
        {
            return null;
        }

        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            // The lock approve, reject and cancel also take: whoever comes second sees what the first did.
            var locked = await db.Database
                .SqlQuery<int>($"""
                    SELECT "Id" AS "Value" FROM "MedicalRequests"
                    WHERE "Id" = {requestId} AND "ClientId" = {clientId} AND "Stage" <> 'Draft'
                    FOR UPDATE
                    """)
                .ToListAsync(cancellationToken);
            var request = locked.Count == 0 ? null : await ClarificationReads.RequestAsync(db, requestId, viewer, cancellationToken);
            if (request is null)
            {
                await transaction.DisposeAsync();
                return null;
            }

            return new ClarificationSession(db, new CommunicationSession(db, transaction, clientId), request);
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }
}

/// <param name="communication">Owns the transaction; disposing it without a commit rolls everything back.</param>
internal sealed class ClarificationSession(ImmunoCareDbContext db, CommunicationSession communication, ClarifiableRequest request) : IClarificationSession
{
    public ClarifiableRequest Request => request;

    public ICommunicationSession Communication => communication;

    public async Task<IReadOnlyList<RequestClarification>> SentAsync(CancellationToken cancellationToken) =>
        await db.RequestClarifications.Include(c => c.Recipients)
            .Where(c => c.MedicalRequestId == request.Id && c.Status != ClarificationStatus.Draft)
            .OrderBy(c => c.SentAt).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);

    public Task<RequestClarification?> DraftAsync(int userId, CancellationToken cancellationToken) =>
        db.RequestClarifications.Include(c => c.Recipients)
            .SingleOrDefaultAsync(c => c.MedicalRequestId == request.Id && c.RequestedBy == userId && c.Status == ClarificationStatus.Draft, cancellationToken);

    public void Remove(RequestClarification draft) => db.RequestClarifications.Remove(draft);

    public Task<RequestDecisionFact?> DecisionAsync(CancellationToken cancellationToken) =>
        db.MedicalRequestStatusHistory.AsNoTracking()
            .Where(h => h.MedicalRequestId == request.Id && h.FromStatus == MedicalRequestStage.PendingApproval
                && (h.ToStatus == MedicalRequestStage.Approved || h.ToStatus == MedicalRequestStage.Rejected))
            .OrderBy(h => h.ChangedAt).ThenBy(h => h.Id)
            .Select(h => new RequestDecisionFact(
                h.ToStatus == MedicalRequestStage.Approved, h.ChangedAt, h.ChangedBy,
                db.Users.Where(u => u.Id == h.ChangedBy).Select(u => u.DisplayName).FirstOrDefault()))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> ReasonExistsAsync(string reasonCode, CancellationToken cancellationToken) =>
        db.ChangeReasons.AsNoTracking().AnyAsync(r => r.Set == ChangeReasonSet.Clarification && r.Code == reasonCode && r.IsActive, cancellationToken);

    public Task<IReadOnlyList<ClarificationPerson>> PeopleAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken) =>
        ClarificationReads.PeopleAsync(db, request.Id, userIds, cancellationToken);

    public async Task<bool> RevisedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        await ClarificationReads.Edits(db, request.Id).AnyAsync(c => c.FinishedAt >= since, cancellationToken)
        || await ClarificationReads.Documents(db, request.Id).AnyAsync(a => a.CreatedAt >= since, cancellationToken);

    public ValueTask DisposeAsync() => communication.DisposeAsync();
}

/// <summary>Reads the commands and the screens share.</summary>
internal static class ClarificationReads
{
    /// <summary>The request when the viewer can open it, also by having been asked about it (X-20); never a draft.</summary>
    public static async Task<ClarifiableRequest?> RequestAsync(
        ImmunoCareDbContext db, int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        await (await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken, withClarified: true))
            .Where(r => r.Id == requestId)
            .Select(r => new ClarifiableRequest(
                r.Id, r.ClientId, r.Stage, r.Version, r.SubmittedBy ?? r.CreatedBy, r.CrewMemberId, r.SubmissionNumber ?? r.RequestNumber))
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>What decides who may be asked, from their roles now.</summary>
    public static async Task<IReadOnlyList<ClarificationPerson>> PeopleAsync(
        ImmunoCareDbContext db, int requestId, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        var ids = userIds.Distinct().ToList();
        var candidates = (await RequestReaders.CandidatesAsync(db, requestId, ids, cancellationToken)).ToDictionary(c => c.UserId);
        var users = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.DisplayName,
                u.IsActive,
                Views = u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsView)),
                Responds = u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsRespondClarification)),
                Roles = u.Roles.Select(ur => ur.Role!.Code).ToList(),
            })
            .ToListAsync(cancellationToken);
        return
        [
            // Reading communication starts with opening requests at all.
            .. users.Where(u => candidates.ContainsKey(u.Id)).Select(u => new ClarificationPerson(
                u.Id, u.DisplayName, u.IsActive, candidates[u.Id].CanOpenRequest,
                candidates[u.Id].CanViewCommunication && u.Views, u.Responds, u.Roles)),
        ];
    }

    /// <summary>The applied edits of the request's details.</summary>
    public static IQueryable<ChangeRequest> Edits(ImmunoCareDbContext db, int requestId) =>
        db.ChangeRequests.AsNoTracking()
            .Where(c => c.MedicalRequestId == requestId && c.Kind == ChangeRequestKind.Edit && c.Status == ChangeRequestStatus.Applied && c.Before != null);

    /// <summary>The request's own documents, replaced ones too; not the files of messages.</summary>
    public static IQueryable<MedicalRequestAttachment> Documents(ImmunoCareDbContext db, int requestId) =>
        db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => a.MedicalRequestId == requestId && a.IncludeInRequest && a.DeletedAt == null
                && a.Stage != DocumentStage.Communication && a.Stage != DocumentStage.ChangeRequest);
}

/// <summary>The clarification screens' reads.</summary>
internal sealed class ClarificationReadStore(ImmunoCareDbContext db, IWorkingCalendars calendars) : IClarificationReadStore
{
    public async Task<IReadOnlyList<ClarificationFact>> ActiveAsync(ApprovalsFilter filter, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var accessible = await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken, withClarified: true);
        var waiting = await ApprovalWorklistStore.WaitingAsync(db, calendars, accessible, filter, cancellationToken);
        var rows = await (
                from c in db.RequestClarifications.AsNoTracking()
                where c.Status == ClarificationStatus.Open || c.Status == ClarificationStatus.Answered
                    || (c.Status == ClarificationStatus.Draft && c.RequestedBy == viewer.UserId)
                join r in waiting on c.MedicalRequestId equals r.Id
                select new
                {
                    c.Id,
                    c.MedicalRequestId,
                    c.Version,
                    c.Status,
                    c.Round,
                    c.ReasonCode,
                    ReasonName = db.ChangeReasons.Where(x => x.Set == ChangeReasonSet.Clarification && x.Code == c.ReasonCode).Select(x => x.Name).FirstOrDefault(),
                    c.RequestedBy,
                    RequestedByName = db.Users.Where(u => u.Id == c.RequestedBy).Select(u => u.DisplayName).FirstOrDefault(),
                    Recipients = c.Recipients.Select(x => x.UserId).ToList(),
                    Requester = r.SubmittedBy ?? r.CreatedBy,
                    r.Priority,
                    c.SentAt,
                    c.DueAt,
                    c.AnsweredAt,
                    AnsweredByName = db.Users.Where(u => u.Id == c.AnsweredBy).Select(u => u.DisplayName).FirstOrDefault(),
                    SavedAt = c.ModifiedAt ?? c.CreatedAt,
                })
            .ToListAsync(cancellationToken);
        return
        [
            .. rows.Select(c => new ClarificationFact(
                c.Id, c.MedicalRequestId, c.Version, c.Status, c.Round, c.ReasonCode, c.ReasonName ?? c.ReasonCode, c.RequestedBy, c.RequestedByName,
                c.Recipients, c.Requester, c.Priority, c.SentAt, c.DueAt, c.AnsweredAt, c.AnsweredByName, c.SavedAt)),
        ];
    }

    public async Task<IReadOnlyList<ClarificationResponseFact>> ResponsesAsync(
        RequestScopeViewer viewer, DateTimeOffset from, CancellationToken cancellationToken)
    {
        var accessible = await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken, withClarified: true);
        var since = from.ToUniversalTime();
        return await db.RequestClarifications.AsNoTracking()
            .Where(c => c.Status != ClarificationStatus.Draft
                && (c.Status == ClarificationStatus.Open || c.AnsweredAt >= since || c.DueAt >= since)
                && accessible.Any(r => r.Id == c.MedicalRequestId))
            .Select(c => new ClarificationResponseFact(c.SentAt!.Value, c.DueAt!.Value, c.AnsweredAt, c.EndedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<RequestClarificationsData?> OfRequestAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        if (await ClarificationReads.RequestAsync(db, requestId, viewer, cancellationToken) is not { } request)
        {
            return null;
        }

        // Without the clarifications they were sent, could they open it?
        var askedOnly = !await (await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken))
            .AnyAsync(r => r.Id == requestId, cancellationToken);
        var (sent, draft) = await ClarificationsAsync(requestId, viewer.UserId, cancellationToken);
        var people = sent.SelectMany(c => c.Recipients.Select(r => (int?)r.UserId).Append(c.RequestedBy).Append(c.AnsweredBy).Append(c.EndedBy))
            .OfType<int>().Distinct().ToList();
        var names = await db.Users.AsNoTracking().Where(u => people.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.DisplayName, cancellationToken);
        var reasons = await db.ChangeReasons.AsNoTracking()
            .Where(r => r.Set == ChangeReasonSet.Clarification)
            .ToDictionaryAsync(r => r.Code, r => r.Name, cancellationToken);
        var (fields, documents) = sent.Any(c => c.AnsweredWithRevision)
            ? await ChangesAsync(requestId, sent.Min(c => c.SentAt!.Value), withRemarks: !askedOnly, cancellationToken)
            : ([], []);
        return new RequestClarificationsData(request, sent, draft, names, reasons, fields, documents, askedOnly);
    }

    public async Task<ClarificationOptionsData?> OptionsAsync(int requestId, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        if (await ClarificationReads.RequestAsync(db, requestId, viewer, cancellationToken) is not { } request)
        {
            return null;
        }

        var (sent, draft) = await ClarificationsAsync(requestId, viewer.UserId, cancellationToken);
        var details = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new
            {
                r.CoverageType,
                ClinicName = r.Clinic == null ? null : r.Clinic.Name,
                JoiningDate = db.CrewDeployments.Where(d => d.Id == r.DeploymentId).Select(d => (DateOnly?)d.JoiningDate).FirstOrDefault(),
                r.TargetCompletionDate,
                Responsible = db.MedicalRequestAssignments
                    .Where(a => a.MedicalRequestId == r.Id && a.EndedAt == null).Select(a => (int?)a.AssigneeUserId).FirstOrDefault(),
            })
            .SingleAsync(cancellationToken);
        var readers = await db.Users.AsNoTracking()
            .Where(u => u.IsActive && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsViewCommunication)))
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
        // Only the writer's own files, in the order they were attached; one deleted since is left out.
        var fileIds = draft?.DraftAttachmentIds ?? [];
        var files = fileIds.Count == 0
            ? []
            : await db.MedicalRequestAttachments.AsNoTracking()
                .Where(a => fileIds.Contains(a.Id) && a.MedicalRequestId == requestId && a.CreatedBy == viewer.UserId && a.DeletedAt == null)
                .Select(a => new ClarificationDraftFileView(a.Id, a.OriginalFileName, a.DocumentType.Name, a.SizeBytes))
                .ToListAsync(cancellationToken);
        return new ClarificationOptionsData(
            request,
            sent,
            draft,
            await db.ChangeReasons.AsNoTracking()
                .Where(r => r.Set == ChangeReasonSet.Clarification && r.IsActive)
                .OrderBy(r => r.SortOrder).ThenBy(r => r.Code)
                .Select(r => new NamedCode(r.Code, r.Name))
                .ToListAsync(cancellationToken),
            await ClarificationReads.PeopleAsync(db, requestId, readers, cancellationToken),
            details.Responsible,
            details.CoverageType,
            details.ClinicName,
            details.JoiningDate,
            details.TargetCompletionDate,
            await DocumentReviewReads.RequirementsAsync(db, requestId, cancellationToken),
            await DocumentReviewReads.DocumentsAsync(db, requestId, cancellationToken),
            [.. files.OrderBy(f => fileIds.IndexOf(f.Id))]);
    }

    /// <summary>The sent ones, oldest first, and the user's own draft; nobody else's draft is read.</summary>
    private async Task<(IReadOnlyList<RequestClarification> Sent, RequestClarification? Draft)> ClarificationsAsync(
        int requestId, int userId, CancellationToken cancellationToken)
    {
        var all = await db.RequestClarifications.AsNoTracking().Include(c => c.Recipients)
            .Where(c => c.MedicalRequestId == requestId && (c.Status != ClarificationStatus.Draft || c.RequestedBy == userId))
            .OrderBy(c => c.SentAt).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        return ([.. all.Where(c => c.Status != ClarificationStatus.Draft)], all.Find(c => c.Status == ClarificationStatus.Draft));
    }

    private async Task<(IReadOnlyList<RevisedFieldFact> Fields, IReadOnlyList<RevisedDocumentFact> Documents)> ChangesAsync(
        int requestId, DateTimeOffset since, bool withRemarks, CancellationToken cancellationToken)
    {
        var edits = await ClarificationReads.Edits(db, requestId)
            .Where(c => c.FinishedAt >= since)
            .Select(c => new AppliedEdit(c.FinishedAt!.Value, c.Payload, c.Before!))
            .ToListAsync(cancellationToken);
        var (unitIds, deploymentIds) = RevisedEdits.Ids(edits);
        var units = await db.RequestingUnits.AsNoTracking()
            .Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        var vessels = await db.CrewDeployments.AsNoTracking()
            .Where(d => deploymentIds.Contains(d.Id)).Select(d => new { d.Id, d.Vessel.Name }).ToDictionaryAsync(d => d.Id, d => d.Name, cancellationToken);
        var documents = await ClarificationReads.Documents(db, requestId)
            .Where(a => a.CreatedAt >= since)
            .Select(a => new RevisedDocumentFact(a.DocumentType.Name, a.DocumentType.Sensitivity, a.CreatedAt, a.ReplacesAttachmentId != null))
            .ToListAsync(cancellationToken);
        return (RevisedEdits.Facts(edits, units, vessels, withRemarks), documents);
    }
}
