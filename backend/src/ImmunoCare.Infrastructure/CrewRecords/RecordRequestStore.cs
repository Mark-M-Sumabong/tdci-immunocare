using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>
/// The Record Requests list (record-requests.md): both tables' matching rows are put in one order and paged by the database;
/// what a page shows is read afterwards. EF queries, so the client filter scopes every table to the session's company.
/// </summary>
internal sealed class RecordRequestStore(ImmunoCareDbContext db) : IRecordRequestStore
{
    /// <summary>What orders a row, whichever table it is from.</summary>
    private sealed class Key
    {
        public required bool IsUpdate { get; init; }

        public required int Id { get; init; }

        public required int CrewId { get; init; }

        public required bool Finished { get; init; }

        public required DateOnly? DueOn { get; init; }

        /// <summary>When it was asked for, or for a finished one when that was.</summary>
        public required DateTimeOffset At { get; init; }
    }

    private sealed record Person(string EmployeeNumber, string Name, bool IsActive, string? Vessel);

    public async Task<RecordRequestPage> ListAsync(RecordRequestQuery query, RecordRequestViewer viewer, CancellationToken cancellationToken)
    {
        var matches = Matching(query, viewer);
        var total = await matches.CountAsync(cancellationToken);
        // Every order ends with the kind and the id, so pages never repeat or skip a row. The earliest date first also puts the overdue ones first.
        var ordered = query.View == RecordRequestView.Closed
            ? matches.OrderByDescending(k => k.At).ThenBy(k => k.IsUpdate).ThenByDescending(k => k.Id)
            : matches.OrderBy(k => k.Finished).ThenBy(k => k.DueOn == null).ThenBy(k => k.DueOn).ThenBy(k => k.At).ThenBy(k => k.IsUpdate).ThenBy(k => k.Id);
        var keys = await ordered.Skip((query.Page - 1) * query.PageSize).Take(query.PageSize).ToListAsync(cancellationToken);
        var crewIds = keys.Select(k => k.CrewId).Distinct().ToList();
        var people = await db.CrewMembers.AsNoTracking()
            .Where(c => crewIds.Contains(c.Id))
            .Select(c => new
            {
                c.Id,
                c.EmployeeNumber,
                Name = c.FamilyName + ", " + c.GivenName,
                c.IsActive,
                Vessel = db.CrewDeployments
                    .Where(d => d.CrewMemberId == c.Id && (d.Status == DeploymentStatus.Onboard || d.Status == DeploymentStatus.Planned))
                    .OrderBy(d => d.Status == DeploymentStatus.Onboard ? 0 : 1).ThenBy(d => d.JoiningDate).ThenBy(d => d.Id)
                    .Select(d => d.Vessel.Name).FirstOrDefault(),
            })
            .ToDictionaryAsync(c => c.Id, c => new Person(c.EmployeeNumber, c.Name, c.IsActive, c.Vessel), cancellationToken);
        var requests = await RequestsAsync([.. keys.Where(k => !k.IsUpdate).Select(k => k.Id)], people, cancellationToken);
        var updates = await UpdatesAsync([.. keys.Where(k => k.IsUpdate).Select(k => k.Id)], people, cancellationToken);
        return new RecordRequestPage([.. keys.Select(k => (k.IsUpdate ? updates : requests).GetValueOrDefault(k.Id)).OfType<RecordRequestFact>()], total);
    }

    public Task<int> CountAsync(RecordRequestQuery query, RecordRequestViewer viewer, CancellationToken cancellationToken) =>
        Matching(query, viewer).CountAsync(cancellationToken);

    public async Task<IReadOnlyList<NamedReference>> AssigneesAsync(CancellationToken cancellationToken)
    {
        var assignable = RecordUpdateAssignees.In(db);
        return await db.Users.AsNoTracking()
            .Where(u => assignable.Any(a => a.Id == u.Id) || db.RecordUpdateRequests.Any(r => r.AssigneeUserId == u.Id))
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new NamedReference(u.Id, u.DisplayName))
            .ToListAsync(cancellationToken);
    }

    // ---- What matches ----

    private IQueryable<Key> Matching(RecordRequestQuery query, RecordRequestViewer viewer)
    {
        // Record updates can be about an examination, so without clinical access they aren't there at all (D2).
        var updates = viewer.Clinical && query.Kind != RecordRequestKind.Request && query.AssigneeId is null ? Updates(query, viewer) : null;
        return query.Kind == RecordRequestKind.Update
            ? updates ?? Requests(query, viewer).Where(_ => false)
            : updates is null ? Requests(query, viewer) : Requests(query, viewer).Concat(updates);
    }

    private IQueryable<Key> Requests(RecordRequestQuery query, RecordRequestViewer viewer)
    {
        var (userId, today) = (viewer.UserId, viewer.Today);
        var rows = db.RecordUpdateRequests.AsNoTracking();
        rows = query.View == RecordRequestView.Closed
            ? rows.Where(r => r.Status != RecordUpdateStatus.Open)
            : rows.Where(r => r.Status == RecordUpdateStatus.Open);
        if (query.View == RecordRequestView.Mine)
        {
            rows = rows.Where(r => r.AssigneeUserId == userId);
        }

        if (query.Overdue)
        {
            rows = rows.Where(r => r.Status == RecordUpdateStatus.Open && r.DueDate < today);
        }

        if (query.Reason is { } reason)
        {
            rows = rows.Where(r => r.ReasonCode == reason);
        }

        if (query.AssigneeId is { } assignee)
        {
            rows = rows.Where(r => r.AssigneeUserId == assignee);
        }

        if (Crew(query) is { } crew)
        {
            rows = rows.Where(r => crew.Contains(r.CrewMemberId));
        }

        return rows.Select(r => new Key
        {
            IsUpdate = false,
            Id = r.Id,
            CrewId = r.CrewMemberId,
            Finished = r.ClosedAt != null,
            DueOn = r.DueDate,
            At = r.ClosedAt ?? r.RequestedAt,
        });
    }

    private IQueryable<Key> Updates(RecordRequestQuery query, RecordRequestViewer viewer)
    {
        var (userId, today, since) = (viewer.UserId, viewer.Today, viewer.RejectedSince);
        var rows = db.RecordUpdates.AsNoTracking();
        rows = query.View switch
        {
            RecordRequestView.Mine => rows.Where(u => u.CreatedBy == userId
                && (u.Status == RecordChangeStatus.Draft || (u.Status == RecordChangeStatus.Rejected && u.ClosedAt >= since))),
            RecordRequestView.Open => rows.Where(u => u.Status == RecordChangeStatus.PendingApproval || (u.Status == RecordChangeStatus.Draft && u.CreatedBy == userId)),
            _ => rows.Where(u => u.Status != RecordChangeStatus.PendingApproval && u.Status != RecordChangeStatus.Draft),
        };
        if (query.Overdue)
        {
            rows = rows.Where(u => (u.Status == RecordChangeStatus.Draft || u.Status == RecordChangeStatus.PendingApproval) && u.NeededBy < today);
        }

        if (query.Reason is { } reason)
        {
            rows = rows.Where(u => u.ReasonCode == reason);
        }

        if (Crew(query) is { } crew)
        {
            rows = rows.Where(u => crew.Contains(u.CrewMemberId));
        }

        return rows.Select(u => new Key
        {
            IsUpdate = true,
            Id = u.Id,
            CrewId = u.CrewMemberId,
            Finished = u.ClosedAt != null,
            DueOn = u.NeededBy,
            At = u.ClosedAt ?? u.SubmittedAt ?? u.CreatedAt,
        });
    }

    /// <summary>The crew the search and the vessel leave, also those who have left the company; null without either.</summary>
    private IQueryable<int>? Crew(RecordRequestQuery query)
    {
        if (query.Text is null && query.VesselId is null && !query.NoVessel)
        {
            return null;
        }

        var crew = db.CrewMembers.AsNoTracking();
        if (query.Text is { } text)
        {
            var pattern = LikePattern.Contains(text);
            crew = crew.Where(c =>
                EF.Functions.ILike(c.EmployeeNumber, pattern, LikePattern.Escape)
                || EF.Functions.ILike(c.FamilyName + ", " + c.GivenName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(c.GivenName + " " + c.FamilyName, pattern, LikePattern.Escape));
        }

        if (query.VesselId is not null || query.NoVessel)
        {
            // The current assignment, as on the records hub: on board first, then the next to join. Null means none.
            var vessel = query.VesselId;
            crew = crew.Where(c => db.CrewDeployments
                .Where(d => d.CrewMemberId == c.Id && (d.Status == DeploymentStatus.Onboard || d.Status == DeploymentStatus.Planned))
                .OrderBy(d => d.Status == DeploymentStatus.Onboard ? 0 : 1).ThenBy(d => d.JoiningDate).ThenBy(d => d.Id)
                .Select(d => (int?)d.VesselId).FirstOrDefault() == vessel);
        }

        return crew.Select(c => c.Id);
    }

    // ---- What a page shows ----

    private async Task<Dictionary<int, RecordRequestFact>> RequestsAsync(int[] ids, Dictionary<int, Person> people, CancellationToken cancellationToken)
    {
        var rows = await db.RecordUpdateRequests.AsNoTracking()
            .Where(r => ids.Contains(r.Id))
            .Select(r => new
            {
                Request = r,
                Reason = db.RecordUpdateReasons.Where(n => n.Code == r.ReasonCode).Select(n => n.Name).FirstOrDefault(),
                By = db.Users.Where(u => u.Id == r.RequestedBy).Select(u => u.DisplayName).FirstOrDefault(),
                Assignee = db.Users.Where(u => u.Id == r.AssigneeUserId).Select(u => u.DisplayName).FirstOrDefault(),
                ClosedBy = db.Users.Where(u => u.Id == r.ClosedBy).Select(u => u.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Request.Id, r =>
        {
            var (request, person) = (r.Request, people[r.Request.CrewMemberId]);
            return new RecordRequestFact(
                request.Id, request.CrewMemberId, person.EmployeeNumber, person.Name, person.IsActive, person.Vessel, r.Reason ?? request.ReasonCode, request.DueDate,
                request.RequestedBy, r.By, request.RequestedAt, r.ClosedBy, request.ClosedAt, request.Version,
                RequestStatus: request.Status, AssigneeName: r.Assignee, AssigneeId: request.AssigneeUserId);
        });
    }

    private async Task<Dictionary<int, RecordRequestFact>> UpdatesAsync(int[] ids, Dictionary<int, Person> people, CancellationToken cancellationToken)
    {
        // Named columns only: the field changes are clinical, and nothing here needs them.
        var rows = await db.RecordUpdates.AsNoTracking()
            .Where(u => ids.Contains(u.Id))
            .Select(u => new
            {
                u.Id,
                u.CrewMemberId,
                u.Number,
                u.Type,
                u.Priority,
                u.Status,
                u.ReasonCode,
                u.NeededBy,
                u.CreatedBy,
                RequestedAt = u.SubmittedAt ?? u.CreatedAt,
                u.ClosedAt,
                u.Version,
                Examination = u.EntryId != null,
                // The certificate it changes, or for a new one the type that was entered.
                Subject = u.EntryId != null
                    ? null
                    : db.CrewCertificates
                        .Where(k => k.Id == u.CertificateId || (u.CertificateId == null && k.Entry.RecordUpdateId == u.Id))
                        .Select(k => db.CrewCertificateTypes.Where(t => t.Id == k.CertificateTypeId).Select(t => t.Name).FirstOrDefault())
                        .FirstOrDefault(),
                Reason = db.RecordUpdateReasons.Where(n => n.Code == u.ReasonCode).Select(n => n.Name).FirstOrDefault(),
                By = db.Users.Where(n => n.Id == u.CreatedBy).Select(n => n.DisplayName).FirstOrDefault(),
                ClosedBy = db.Users.Where(n => n.Id == u.ClosedBy).Select(n => n.DisplayName).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(u => u.Id, u =>
        {
            var person = people[u.CrewMemberId];
            return new RecordRequestFact(
                u.Id, u.CrewMemberId, person.EmployeeNumber, person.Name, person.IsActive, person.Vessel, u.Reason ?? u.ReasonCode, u.NeededBy,
                u.CreatedBy, u.By, u.RequestedAt, u.ClosedBy, u.ClosedAt, u.Version,
                UpdateStatus: u.Status, Number: u.Number, ChangeType: u.Type, Priority: u.Priority, Subject: u.Subject, AboutExamination: u.Examination);
        });
    }
}
