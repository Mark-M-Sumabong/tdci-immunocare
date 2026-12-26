using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Auditing;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.Communication;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Auditing;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.Approvals;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.Communication;

/// <summary>
/// The communication commands' database work (medical-request-audit-communication.md, B1 to B8). Every table is scoped
/// to the current client by the DbContext's filters; the journal and outbox, which have none, by an explicit ClientId.
/// </summary>
internal sealed class CommunicationStore(ImmunoCareDbContext db, ICurrentClient currentClient) : ICommunicationStore
{
    public async Task<ICommunicationSession> BeginAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Communication needs a client.");
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new CommunicationSession(db, transaction, clientId);
    }
}

/// <summary>
/// One command's transaction; disposing it without committing rolls everything back. Rows a command changes are locked
/// (<c>FOR UPDATE</c>) when read, so two edits of one message wait for each other and the second sees the first's version.
/// </summary>
internal sealed class CommunicationSession(ImmunoCareDbContext db, IDbContextTransaction transaction, int clientId) : ICommunicationSession
{
    private bool committed;

    public async Task<CommunicationThread?> ThreadAsync(int threadId, CancellationToken cancellationToken) =>
        await LockAsync("CommunicationThreads", threadId, cancellationToken)
            ? await db.CommunicationThreads.SingleOrDefaultAsync(t => t.Id == threadId, cancellationToken)
            : null;

    public async Task<CommunicationThread?> ThreadForAsync(int requestId, ThreadAudience audience, bool canViewClinical, CancellationToken cancellationToken)
    {
        var id = await db.CommunicationThreads.AsNoTracking()
            .Where(t => t.MedicalRequestId == requestId && t.Audience == audience && t.Status == ThreadStatus.Open
                        && (canViewClinical || t.Sensitivity == ThreadSensitivity.Standard))
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Id)
            .Select(t => (int?)t.Id)
            .FirstOrDefaultAsync(cancellationToken);
        return id is { } threadId ? await ThreadAsync(threadId, cancellationToken) : null;
    }

    public async Task<CommunicationMessage?> MessageAsync(int messageId, CancellationToken cancellationToken) =>
        await LockAsync("CommunicationMessages", messageId, cancellationToken)
            ? await db.CommunicationMessages.SingleOrDefaultAsync(m => m.Id == messageId, cancellationToken)
            : null;

    public async Task<CommunicationNoteItem?> NoteItemAsync(int itemId, CancellationToken cancellationToken) =>
        await LockAsync("CommunicationNoteItems", itemId, cancellationToken)
            ? await db.CommunicationNoteItems.SingleOrDefaultAsync(i => i.Id == itemId, cancellationToken)
            : null;

    public async Task<CommunicationRead?> ReadAsync(int threadId, int userId, CancellationToken cancellationToken)
    {
        // Two tabs marking the same thread read at once: the second waits, then finds the first's row.
        await AdvisoryLockAsync($"communication-read:{clientId}:{threadId}:{userId}", cancellationToken);
        return await db.CommunicationReads.SingleOrDefaultAsync(r => r.ThreadId == threadId && r.UserId == userId, cancellationToken);
    }

    public async Task<CommunicationThread?> ThreadByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        return await db.CommunicationThreads.AsNoTracking().SingleOrDefaultAsync(t => t.IdempotencyKey == key, cancellationToken);
    }

    public async Task<CommunicationMessage?> MessageByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        return await db.CommunicationMessages.AsNoTracking().SingleOrDefaultAsync(m => m.IdempotencyKey == key, cancellationToken);
    }

    public async Task<CommunicationNoteItem?> NoteItemByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await KeyLockAsync(key, cancellationToken);
        return await db.CommunicationNoteItems.AsNoTracking().SingleOrDefaultAsync(i => i.IdempotencyKey == key, cancellationToken);
    }

    public async Task<IReadOnlyList<MentionCandidate>> MentionCandidatesAsync(int requestId, IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        if (userIds.Count == 0)
        {
            return [];
        }

        var ids = userIds.Distinct().ToList();
        var request = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new
            {
                r.CreatedBy,
                r.SubmittedBy,
                r.Stage,
                r.RequestingUnitId,
                AssigneeUserId = db.MedicalRequestAssignments
                    .Where(a => a.MedicalRequestId == r.Id && a.EndedAt == null)
                    .Select(a => (int?)a.AssigneeUserId)
                    .FirstOrDefault(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return [];
        }

        var users = await db.Users.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new { u.Id, u.IsActive })
            .ToListAsync(cancellationToken);
        var granted = await PermissionsOfAsync(ids, cancellationToken);
        var roles = (await db.UserRoles.AsNoTracking()
                .Where(ur => ids.Contains(ur.UserId))
                .Select(ur => new { ur.UserId, ur.Role!.Code })
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.UserId, r => r.Code);
        // The same rule as opening it: approvers and escalation recipients (request actions, X-7), the responsible person,
        // the unit's team and view-all (Team Requests, T-1) too.
        var named = await ChangeRequestVisibility.NamedOnAsync(db, requestId, cancellationToken);
        var team = (await db.RequestingUnitMembers.AsNoTracking()
                .Where(m => m.RequestingUnitId == request.RequestingUnitId && ids.Contains(m.UserId))
                .Select(m => m.UserId)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        return users
            .Select(u =>
            {
                var has = granted[u.Id].ToHashSet();
                var opens = has.Contains(Permissions.MedicalRequestsView)
                            && RequestAccessRules.For(
                                new RequestAccessFacts(
                                    request.Stage, request.CreatedBy, request.SubmittedBy, request.RequestingUnitId, request.AssigneeUserId,
                                    named.UserIds.Contains(u.Id) || roles[u.Id].Any(named.RoleCodes.Contains)),
                                new RequestScopeViewer(
                                    u.Id,
                                    has.Contains(Permissions.MedicalRequestsApprove),
                                    has.Contains(Permissions.MedicalRequestsViewTeam),
                                    has.Contains(Permissions.MedicalRequestsViewAll),
                                    team.Contains(u.Id) ? [request.RequestingUnitId] : [])) != RequestAccess.None;
                return new MentionCandidate(
                    u.Id, u.IsActive, opens, has.Contains(Permissions.MedicalRequestsViewCommunication),
                    has.Contains(Permissions.MedicalRequestsViewClinicalDocuments));
            })
            .ToList();
    }

    public async Task<IReadOnlyList<int>> ApproverUserIdsAsync(int requestId, CancellationToken cancellationToken) =>
        await db.Users.AsNoTracking()
            .Where(u => u.IsActive
                        && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsApprove))
                        && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.MedicalRequestsView))
                        && db.MedicalRequests.Any(r => r.Id == requestId && r.Stage != MedicalRequestStage.Draft))
            .OrderBy(u => u.Id)
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<int>> ParticipantUserIdsAsync(int threadId, CancellationToken cancellationToken) =>
        await db.CommunicationParticipants.AsNoTracking()
            .Where(p => p.ThreadId == threadId && p.UserId != null)
            .Select(p => p.UserId!.Value)
            .ToListAsync(cancellationToken);

    public Task<bool> ContactAllowedAsync(int requestId, ExternalContactKind kind, int contactId, CancellationToken cancellationToken) =>
        kind switch
        {
            ExternalContactKind.ClinicContact => db.MedicalRequests.AsNoTracking().AnyAsync(
                r => r.Id == requestId && db.ClinicContacts.Any(c => c.Id == contactId && c.IsActive && c.ClinicId == r.ClinicId),
                cancellationToken),
            ExternalContactKind.CrewMember => db.MedicalRequests.AsNoTracking().AnyAsync(
                r => r.Id == requestId && r.CrewMemberId == contactId, cancellationToken),
            _ => Task.FromResult(false),
        };

    public async Task<IReadOnlyList<int>> UsableAttachmentIdsAsync(
        int requestId, int uploadedBy, bool allowClinical, IReadOnlyCollection<int> attachmentIds, CancellationToken cancellationToken)
    {
        var ids = attachmentIds.Distinct().ToList();
        return await db.MedicalRequestAttachments.AsNoTracking()
            .Where(a => ids.Contains(a.Id) && a.MedicalRequestId == requestId && a.Stage == DocumentStage.Communication && a.DeletedAt == null
                        && a.CreatedBy == uploadedBy
                        && (allowClinical || a.DocumentType.Sensitivity == DocumentSensitivity.Standard)
                        && !db.CommunicationMessageAttachments.Any(m => m.AttachmentId == a.Id))
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);
    }

    public Task<InAppNotification?> NotificationAsync(int notificationId, int userId, CancellationToken cancellationToken) =>
        db.InAppNotifications.SingleOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId, cancellationToken);

    public async Task<bool> ReadJournalledSinceAsync(int requestId, int threadId, int userId, DateTimeOffset since, CancellationToken cancellationToken)
    {
        // The journal has no client filter: ClientId is explicit. The thread id is an internal parameter (never shown).
        var threadText = threadId.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var rows = await db.Database.SqlQuery<int>($"""
                SELECT 1 AS "Value" FROM "MedicalRequestEvents"
                WHERE "ClientId" = {clientId} AND "MedicalRequestId" = {requestId}
                  AND "ActionCode" = {RequestEventCodes.ThreadRead} AND "ActorUserId" = {userId}
                  AND "OccurredAt" >= {since} AND "Parameters" ->> 'threadId' = {threadText}
                LIMIT 1
                """)
            .ToListAsync(cancellationToken);
        return rows.Count > 0;
    }

    public void Add(object entity) => db.Add(entity);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        committed = true;
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        if (!committed)
        {
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>Locks one row of this client until the transaction ends; false when there is none.</summary>
    private async Task<bool> LockAsync(string table, int id, CancellationToken cancellationToken)
    {
        // The table name is one of this class's constants, never input.
        var sql = $"""SELECT "Id" AS "Value" FROM "{table}" WHERE "Id" = @p0 AND "ClientId" = @p1 FOR UPDATE""";
        var rows = await db.Database
            .SqlQueryRaw<int>(sql, new Npgsql.NpgsqlParameter("p0", id), new Npgsql.NpgsqlParameter("p1", clientId))
            .ToListAsync(cancellationToken);
        return rows.Count > 0;
    }

    /// <summary>A retry racing the first attempt waits here, then finds its row instead of failing on the unique index.</summary>
    private Task KeyLockAsync(Guid key, CancellationToken cancellationToken) =>
        AdvisoryLockAsync($"communication-key:{clientId}:{key:N}", cancellationToken);

    private async Task AdvisoryLockAsync(string name, CancellationToken cancellationToken) =>
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", cancellationToken);

    private async Task<ILookup<int, string>> PermissionsOfAsync(IReadOnlyCollection<int> userIds, CancellationToken cancellationToken)
    {
        var rows = await db.UserRoles.AsNoTracking()
            .Where(ur => userIds.Contains(ur.UserId))
            .SelectMany(ur => ur.Role!.Permissions.Select(p => new { ur.UserId, p.Permission }))
            .Distinct()
            .ToListAsync(cancellationToken);
        return rows.ToLookup(r => r.UserId, r => r.Permission);
    }
}

/// <summary>The communication reads (B1, B7, B9): EF queries, so the client filter scopes every table.</summary>
internal sealed class CommunicationReadStore(ImmunoCareDbContext db, ICurrentClient currentClient) : ICommunicationReadStore
{
    /// <summary>B9's list is the request's own history: a few dozen rows. A limit keeps a pathological request bounded.</summary>
    internal const int SystemEventLimit = 500;

    private static readonly RequestEventCategory[] SystemCategories = [.. CommunicationQueryService.SystemCategories];

    public async Task<IReadOnlyList<ThreadRow>> ThreadsAsync(int requestId, CancellationToken cancellationToken)
    {
        var rows = await db.CommunicationThreads.AsNoTracking()
            .Where(t => t.MedicalRequestId == requestId)
            .Select(t => new
            {
                Thread = t,
                Last = db.CommunicationMessages.Where(m => m.ThreadId == t.Id).Max(m => (DateTimeOffset?)m.PostedAt),
            })
            .ToListAsync(cancellationToken);
        return rows
            .Select(r => new ThreadRow(r.Thread, r.Last is { } last && last > r.Thread.CreatedAt ? last : r.Thread.CreatedAt))
            .OrderByDescending(r => r.LastActivityAt).ThenByDescending(r => r.Thread.Id)
            .ToList();
    }

    public async Task<IReadOnlyList<ParticipantRow>> ParticipantsAsync(IReadOnlyCollection<int> threadIds, CancellationToken cancellationToken)
    {
        var ids = threadIds.ToList();
        return await db.CommunicationParticipants.AsNoTracking()
            .Where(p => ids.Contains(p.ThreadId))
            .OrderBy(p => p.ThreadId).ThenBy(p => p.Id)
            .Select(p => new ParticipantRow(
                p.ThreadId,
                p.Kind,
                p.UserId,
                p.ContactId,
                p.Kind == ParticipantKind.User
                    ? db.Users.Where(u => u.Id == p.UserId).Select(u => u.DisplayName).FirstOrDefault()
                    : p.Kind == ParticipantKind.ClinicContact
                        ? db.ClinicContacts.Where(c => c.Id == p.ContactId).Select(c => c.Name).FirstOrDefault()
                        : db.CrewMembers.Where(c => c.Id == p.ContactId).Select(c => c.GivenName + " " + c.FamilyName).FirstOrDefault(),
                p.Kind == ParticipantKind.ClinicContact
                    ? db.ClinicContacts.Where(c => c.Id == p.ContactId).Select(c => c.Title).FirstOrDefault()
                    : p.Kind == ParticipantKind.CrewMember
                        ? db.CrewMembers.Where(c => c.Id == p.ContactId).Select(c => c.Position).FirstOrDefault()
                        : null))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<UnreadRow>> UnreadRowsAsync(IReadOnlyCollection<int> threadIds, int userId, CancellationToken cancellationToken)
    {
        var ids = threadIds.ToList();
        return await db.CommunicationMessages.AsNoTracking()
            .Where(m => ids.Contains(m.ThreadId)
                        && m.Id > (db.CommunicationReads
                            .Where(r => r.ThreadId == m.ThreadId && r.UserId == userId)
                            .Select(r => (int?)r.LastReadMessageId)
                            .FirstOrDefault() ?? 0))
            .Select(m => new UnreadRow(m.ThreadId, m.Id, m.ActorUserId, m.RetractedAt != null))
            .ToListAsync(cancellationToken);
    }

    public async Task<(IReadOnlyList<MessageRow> Rows, bool HasOlder)> MessagesAsync(
        int threadId, int? before, int? after, int pageSize, CancellationToken cancellationToken)
    {
        var thread = db.CommunicationMessages.AsNoTracking().Where(m => m.ThreadId == threadId);
        List<CommunicationMessage> page;
        if (after is { } afterId)
        {
            page = await thread.Where(m => m.Id > afterId).OrderBy(m => m.Id).Take(pageSize).ToListAsync(cancellationToken);
        }
        else
        {
            var older = before is { } beforeId ? thread.Where(m => m.Id < beforeId) : thread;
            page = await older.OrderByDescending(m => m.Id).Take(pageSize).ToListAsync(cancellationToken);
            page.Reverse();
        }

        var hasOlder = page.Count > 0
            ? await thread.AnyAsync(m => m.Id < page[0].Id, cancellationToken)
            : before is { } b && await thread.AnyAsync(m => m.Id < b, cancellationToken);
        if (page.Count == 0)
        {
            return ([], hasOlder);
        }

        var ids = page.Select(m => m.Id).ToList();
        var attachments = (await (
                    from l in db.CommunicationMessageAttachments.AsNoTracking()
                    where ids.Contains(l.MessageId)
                    join a in db.MedicalRequestAttachments on l.AttachmentId equals a.Id
                    orderby l.Id
                    select new { l.MessageId, View = new MessageAttachmentView(a.Id, a.OriginalFileName, a.ContentType, a.SizeBytes, a.DocumentType.Name) })
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.MessageId, x => x.View);

        var clinicContactIds = page.Where(m => m.OnBehalfOfKind == ExternalContactKind.ClinicContact).Select(m => m.OnBehalfOfId!.Value).Distinct().ToList();
        var crewIds = page.Where(m => m.OnBehalfOfKind == ExternalContactKind.CrewMember).Select(m => m.OnBehalfOfId!.Value).Distinct().ToList();
        var clinicContacts = await db.ClinicContacts.AsNoTracking()
            .Where(c => clinicContactIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => (Name: c.Name, Detail: c.Title), cancellationToken);
        var crew = await db.CrewMembers.AsNoTracking()
            .Where(c => crewIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => (Name: c.GivenName + " " + c.FamilyName, Detail: (string?)c.Position), cancellationToken);

        // The outbox has no client filter: ClientId is explicit.
        var clientId = currentClient.ClientId;
        var outboxIds = page.Where(m => m.OutboxMessageId != null).Select(m => m.OutboxMessageId!.Value).ToList();
        var processed = await db.OutboxMessages.AsNoTracking()
            .Where(o => outboxIds.Contains(o.Id) && o.ClientId == clientId)
            .ToDictionaryAsync(o => o.Id, o => o.ProcessedAt != null, cancellationToken);

        var rows = page
            .Select(m =>
            {
                (string Name, string? Detail)? contact = m.OnBehalfOfKind switch
                {
                    ExternalContactKind.ClinicContact when clinicContacts.TryGetValue(m.OnBehalfOfId!.Value, out var c) => c,
                    ExternalContactKind.CrewMember when crew.TryGetValue(m.OnBehalfOfId!.Value, out var c) => c,
                    _ => null,
                };
                bool? delivered = m.OutboxMessageId is { } o ? processed.GetValueOrDefault(o) : null;
                return new MessageRow(m, contact?.Name, contact?.Detail, [.. attachments[m.Id]], delivered);
            })
            .ToList();
        return (rows, hasOlder);
    }

    public async Task<IReadOnlyList<(CommunicationNoteItem Item, int? SourceThreadId)>> NoteItemsAsync(int requestId, CancellationToken cancellationToken)
    {
        var rows = await db.CommunicationNoteItems.AsNoTracking()
            .Where(i => i.MedicalRequestId == requestId)
            .OrderByDescending(i => i.CreatedAt).ThenByDescending(i => i.Id)
            .Select(i => new
            {
                Item = i,
                ThreadId = db.CommunicationMessages.Where(m => m.Id == i.SourceMessageId).Select(m => (int?)m.ThreadId).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return rows.Select(r => (r.Item, r.ThreadId)).ToList();
    }

    public async Task<IReadOnlyList<NotificationRow>> NotificationsAsync(int requestId, int userId, CancellationToken cancellationToken)
    {
        var rows = await db.InAppNotifications.AsNoTracking()
            .Where(n => n.MedicalRequestId == requestId && n.UserId == userId
                        && (n.Kind == NotificationKind.Mention || n.Kind == NotificationKind.ApproverNotified || n.Kind == NotificationKind.Broadcast))
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .ToListAsync(cancellationToken);
        return rows.Select(n => new NotificationRow(n, n.CreatedBy)).ToList();
    }

    public async Task<IReadOnlyList<MedicalRequestEvent>> SystemEventsAsync(int requestId, CancellationToken cancellationToken)
    {
        // The journal has no client filter: ClientId is explicit.
        var clientId = currentClient.ClientId;
        return await db.MedicalRequestEvents.AsNoTracking()
            .Where(e => e.ClientId == clientId && e.MedicalRequestId == requestId && SystemCategories.Contains(e.Category))
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.Id)
            .Take(SystemEventLimit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<int>> ActiveUserIdsAsync(string? search, int limit, CancellationToken cancellationToken)
    {
        // Users are client-filtered: only the session's client's people.
        var users = db.Users.AsNoTracking().Where(u => u.IsActive);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = LikePattern.Contains(search.Trim());
            users = users.Where(u => EF.Functions.ILike(u.DisplayName, pattern, LikePattern.Escape));
        }

        return await users.OrderBy(u => u.DisplayName).ThenBy(u => u.Id).Select(u => u.Id).Take(limit).ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PersonView>> ContactsAsync(int requestId, CancellationToken cancellationToken)
    {
        // Requests, contacts and crew are client-filtered: another client's request finds nobody.
        var request = await db.MedicalRequests.AsNoTracking()
            .Where(r => r.Id == requestId)
            .Select(r => new { r.ClinicId, r.CrewMemberId })
            .FirstOrDefaultAsync(cancellationToken);
        if (request is null)
        {
            return [];
        }

        var contacts = await db.ClinicContacts.AsNoTracking()
            .Where(c => c.ClinicId == request.ClinicId && c.IsActive)
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Select(c => new PersonView(nameof(ExternalContactKind.ClinicContact), c.Name, c.Title, null, c.Id))
            .ToListAsync(cancellationToken);
        var crew = await db.CrewMembers.AsNoTracking()
            .Where(c => c.Id == request.CrewMemberId)
            .Select(c => new PersonView(nameof(ExternalContactKind.CrewMember), c.GivenName + " " + c.FamilyName, c.Position, null, c.Id))
            .ToListAsync(cancellationToken);
        return [.. contacts, .. crew];
    }
}
