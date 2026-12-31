using System.Linq.Expressions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clients;
using ImmunoCare.Domain.Crew;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Users;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>
/// The hub's reads (crew-medical-records.md, section 4). EF queries, so the client filter scopes every table to the
/// session's company. What depends on today is compared here, in the query, by the same rules as
/// <see cref="CrewCompliance"/>.
/// </summary>
internal sealed class CrewRecordStore(ImmunoCareDbContext db) : ICrewRecordStore
{
    /// <summary>A crew member, their profile and their current assignment: on board first, then the next to join.</summary>
    private sealed class Row
    {
        public required CrewMember Crew { get; init; }

        public required CrewMedicalProfile? Profile { get; init; }

        public required CrewDeployment? Deployment { get; init; }
    }

    public async Task<CrewRecordPage> ListAsync(CrewRecordListQuery query, DateOnly today, CancellationToken cancellationToken)
    {
        var matches = Matching(query.Filter, today);
        var total = await matches.CountAsync(cancellationToken);
        var rows = await Project(Ordered(matches, query.Sort, query.Descending, today).Skip((query.Page - 1) * query.PageSize).Take(query.PageSize))
            .ToListAsync(cancellationToken);
        return new CrewRecordPage([.. rows.Select(ToRow)], total);
    }

    public async Task<CrewRecordFilterOptionsView> FilterOptionsAsync(CancellationToken cancellationToken) => new(
        await db.Vessels.AsNoTracking()
            .Where(v => v.IsActive)
            .OrderBy(v => v.Name).ThenBy(v => v.Id)
            .Select(v => new NamedReference(v.Id, v.Name))
            .ToListAsync(cancellationToken),
        await db.CrewCertificateTypes.AsNoTracking()
            .Where(t => t.IsActive)
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new CertificateTypeOption(t.Code, t.Name))
            .ToListAsync(cancellationToken));

    public async Task<CrewRecordCounts> CountsAsync(DateOnly today, CancellationToken cancellationToken)
    {
        // Each tile counts with the filter it opens, so the two always agree.
        Task<int> Count(CrewRecordFilter filter) => Matching(filter, today).CountAsync(cancellationToken);
        var crew = await Count(new CrewRecordFilter());
        return new CrewRecordCounts(
            crew,
            crew - await Count(new CrewRecordFilter(Status: CrewMedicalStatus.NoRecord)),
            await Count(new CrewRecordFilter(Preset: CrewRecordPreset.ValidClearances)),
            await Count(new CrewRecordFilter(Preset: CrewRecordPreset.ExpiringSoon)),
            await Count(new CrewRecordFilter(Preset: CrewRecordPreset.PendingUpdates)),
            await Count(new CrewRecordFilter(Preset: CrewRecordPreset.FitToWork)),
            await Count(new CrewRecordFilter(Compliance: RecordCompliance.Compliant)),
            await Count(new CrewRecordFilter(Compliance: RecordCompliance.ActionRequired)),
            await Count(new CrewRecordFilter(Compliance: RecordCompliance.NonCompliant)),
            // Clients has no filter of its own: the crew's client is the session's.
            await db.CrewMembers.Select(c => db.Clients.Where(k => k.Id == c.ClientId).Select(k => (int?)k.RecordComplianceTargetPercent).FirstOrDefault())
                .FirstOrDefaultAsync(cancellationToken) ?? Client.DefaultRecordComplianceTargetPercent);
    }

    public async Task<CrewTimelineData> TimelineAsync(CancellationToken cancellationToken)
    {
        var active = db.CrewMembers.AsNoTracking().Where(c => c.IsActive);
        var crew = await active.Select(c => new { c.Id, c.ClientId }).ToListAsync(cancellationToken);
        if (crew.Count == 0)
        {
            return new CrewTimelineData([], [], [], [], await db.CrewCertificateTypes.AsNoTracking().ToListAsync(cancellationToken));
        }

        var rules = await CrewRecordRules.ReadAsync(db, crew[0].ClientId, cancellationToken);
        var requirements = await CrewProfiles.RequirementsAsync(db, crew[0].ClientId, [.. crew.Select(c => c.Id)], rules, cancellationToken);
        return new CrewTimelineData(
            [.. crew.Select(c => new TimelineCrew(c.Id, requirements[c.Id]))],
            await db.CrewCertificates.AsNoTracking()
                .Where(c => c.State != CertificateState.Draft && active.Any(m => m.Id == c.CrewMemberId))
                .Select(c => new TimelineCertificate(
                    c.Id, c.CrewMemberId, c.CertificateTypeId, c.IssuedOn, c.ExpiresOn, c.Outcome, c.Entry.ExamDate ?? c.IssuedOn, c.State, c.ReplacedById,
                    c.ReplacedBy == null ? null : c.ReplacedBy.IssuedOn, c.WithdrawnReason, c.WithdrawnAt))
                .ToListAsync(cancellationToken),
            await db.MedicalRecordEntries.AsNoTracking()
                .Where(e => e.Kind == RecordEntryKind.MedicalRecord && e.Status == RecordEntryStatus.Active && e.DecidesStatus && active.Any(m => m.Id == e.CrewMemberId))
                .Select(e => new TimelineExam(e.Id, e.CrewMemberId, e.ExamDate!.Value, e.ConfirmedAt!.Value, e.Outcome!.Value))
                .ToListAsync(cancellationToken),
            [
                .. await db.RecordUpdateRequests.AsNoTracking()
                    .Where(u => active.Any(m => m.Id == u.CrewMemberId))
                    .Select(u => new TimelineUpdate(u.CrewMemberId, u.RequestedAt, u.ClosedAt))
                    .ToListAsync(cancellationToken),
                // One applied straight away closed when it was submitted, so it never counts.
                .. await db.RecordUpdates.AsNoTracking()
                    .Where(u => u.SubmittedAt != null && active.Any(m => m.Id == u.CrewMemberId))
                    .Select(u => new TimelineUpdate(u.CrewMemberId, u.SubmittedAt!.Value, u.ClosedAt))
                    .ToListAsync(cancellationToken),
            ],
            rules.Types);
    }

    public async Task<CrewRecordExportData> ExportAsync(CrewRecordListQuery query, int limit, DateOnly today, CancellationToken cancellationToken)
    {
        var rows = (await Project(Ordered(Matching(query.Filter, today), query.Sort, query.Descending, today).Take(limit)).ToListAsync(cancellationToken))
            .Select(ToRow).ToList();
        if (rows.Count == 0)
        {
            return new CrewRecordExportData(
                [], new Dictionary<int, IReadOnlyList<CrewCertificate>>(), new Dictionary<int, IReadOnlyList<ResolvedRequirement>>(),
                await db.CrewCertificateTypes.AsNoTracking().ToListAsync(cancellationToken));
        }

        var ids = rows.Select(r => r.CrewId).ToList();
        var clientId = await db.CrewMembers.Where(c => c.Id == ids[0]).Select(c => c.ClientId).SingleAsync(cancellationToken);
        var rules = await CrewRecordRules.ReadAsync(db, clientId, cancellationToken);
        return new CrewRecordExportData(
            rows,
            (await db.CrewCertificates.AsNoTracking()
                .Where(c => c.State == CertificateState.Current && ids.Contains(c.CrewMemberId))
                .ToListAsync(cancellationToken))
                .GroupBy(c => c.CrewMemberId)
                .ToDictionary(g => g.Key, g => (IReadOnlyList<CrewCertificate>)[.. g]),
            await CrewProfiles.RequirementsAsync(db, clientId, ids, rules, cancellationToken),
            rules.Types);
    }

    public async Task<CrewRecordRow?> FindAsync(int crewId, CancellationToken cancellationToken) =>
        await Project(Rows().Where(r => r.Crew.Id == crewId)).SingleOrDefaultAsync(cancellationToken) is { } row ? ToRow(row) : null;

    public async Task<CrewCertificateFacts> CertificatesAsync(int crewId, CancellationToken cancellationToken)
    {
        var clientId = await db.CrewMembers.Where(c => c.Id == crewId).Select(c => c.ClientId).SingleAsync(cancellationToken);
        var rules = await CrewRecordRules.ReadAsync(db, clientId, cancellationToken);
        return new CrewCertificateFacts(
            await db.CrewCertificates.AsNoTracking()
                .Where(c => c.CrewMemberId == crewId && c.State == CertificateState.Current)
                .ToListAsync(cancellationToken),
            await CrewProfiles.RequirementsAsync(db, clientId, crewId, rules, cancellationToken),
            rules.Types);
    }

    public async Task<IReadOnlyList<RecordHistoryItemView>> HistoryAsync(int crewId, CancellationToken cancellationToken) =>
        await db.MedicalRecordEntries.AsNoTracking()
            .Where(e => e.CrewMemberId == crewId && e.Status != RecordEntryStatus.Draft)
            .OrderByDescending(e => e.ExamDate != null).ThenByDescending(e => e.ExamDate).ThenByDescending(e => e.ConfirmedAt).ThenByDescending(e => e.Id)
            .Select(e => new RecordHistoryItemView(
                e.Id,
                e.RecordNumber!,
                e.Kind,
                e.Source,
                e.Status,
                e.Purpose,
                e.PurposeOtherText,
                e.ExamDate,
                e.ClinicId == null ? e.ExternalProvider : db.Clinics.Where(c => c.Id == e.ClinicId).Select(c => c.Name).FirstOrDefault(),
                e.PhysicianName,
                e.PhysicianLicense,
                e.Outcome,
                e.RestrictionSummary,
                e.Notes,
                e.ReviewNotes,
                e.MedicalRequestId,
                db.MedicalRecordEntries.Where(l => l.SupersedesEntryId == e.Id && l.Status != RecordEntryStatus.Draft).Select(l => l.RecordNumber).FirstOrDefault(),
                e.ConfirmedAt!.Value,
                db.Users.Where(u => u.Id == e.ConfirmedBy).Select(u => u.DisplayName).FirstOrDefault()))
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<RecordExaminationView>> ExaminationsAsync(int crewId, CancellationToken cancellationToken)
    {
        var exams = await db.MedicalRecordEntries.AsNoTracking()
            .Where(e => e.CrewMemberId == crewId && e.Kind == RecordEntryKind.MedicalRecord && e.Status == RecordEntryStatus.Active)
            .OrderByDescending(e => e.ExamDate).ThenByDescending(e => e.ConfirmedAt).ThenByDescending(e => e.Id)
            .Select(e => new RecordExaminationView(
                e.Id,
                e.RecordNumber!,
                e.Purpose!.Value,
                e.PurposeOtherText,
                e.ExamDate!.Value,
                e.ClinicId == null ? e.ExternalProvider : db.Clinics.Where(c => c.Id == e.ClinicId).Select(c => c.Name).FirstOrDefault(),
                e.Outcome!.Value,
                e.MedicalRequestId,
                Array.Empty<RecordTestView>()))
            .ToListAsync(cancellationToken);
        var requestIds = exams.Where(e => e.MedicalRequestId is not null).Select(e => e.MedicalRequestId!.Value).Distinct().ToList();
        if (requestIds.Count == 0)
        {
            return exams;
        }

        var tests = (await db.MedicalRequestProcedures.AsNoTracking()
                .Where(p => requestIds.Contains(p.MedicalRequestId))
                .OrderBy(p => p.SortOrder).ThenBy(p => p.Id)
                .Select(p => new
                {
                    p.MedicalRequestId,
                    View = new RecordTestView(
                        p.Name,
                        p.Kind,
                        p.Status,
                        p.ResultCode == null
                            ? null
                            : db.ResultCodes.Where(r => r.Kind == p.Kind && r.Code == p.ResultCode).Select(r => r.Name).FirstOrDefault() ?? p.ResultCode,
                        p.ResultStatus),
                })
                .ToListAsync(cancellationToken))
            .ToLookup(p => p.MedicalRequestId, p => p.View);
        return [.. exams.Select(e => e.MedicalRequestId is { } request ? e with { Tests = [.. tests[request]] } : e)];
    }

    public async Task<IReadOnlyList<RecordFileView>> FilesAsync(int crewId, CancellationToken cancellationToken)
    {
        var uploaded = await (
                from f in db.CrewRecordAttachments.AsNoTracking()
                where f.CrewMemberId == crewId && f.DeletedAt == null && f.Entry.Status != RecordEntryStatus.Draft
                join t in db.DocumentTypes on f.DocumentTypeId equals t.Id
                select new RecordFileView(
                    RecordFileSource.Record, f.Id, f.Entry.RecordNumber!, t.Name, f.Coverage, f.OriginalFileName, f.ContentType, f.SizeBytes, null, f.CreatedAt))
            .ToListAsync(cancellationToken);

        // A certificate made by a finalized request points at the request's document. Two can share one: it is listed once.
        var linked = await (
                from c in db.CrewCertificates.AsNoTracking()
                where c.CrewMemberId == crewId && c.State != CertificateState.Draft && c.MedicalRequestAttachmentId != null
                join a in db.MedicalRequestAttachments on c.MedicalRequestAttachmentId equals a.Id
                where a.DeletedAt == null
                orderby c.Id
                select new
                {
                    FileId = a.Id,
                    View = new RecordFileView(
                        RecordFileSource.Certificate, c.Id, c.Entry.RecordNumber!, a.DocumentType.Name, null, a.OriginalFileName, a.ContentType, a.SizeBytes, a.MedicalRequestId, a.CreatedAt),
                })
            .ToListAsync(cancellationToken);
        return [.. uploaded.Concat(linked.DistinctBy(l => l.FileId).Select(l => l.View)).OrderByDescending(f => f.UploadedAt).ThenByDescending(f => f.Id)];
    }

    public async Task<StoredRecordFile?> StoredFileAsync(int crewId, RecordFileSource source, int id, CancellationToken cancellationToken)
    {
        var files = db.CrewRecordAttachments.AsNoTracking()
            .Where(f => f.CrewMemberId == crewId && f.DeletedAt == null && f.Entry.Status != RecordEntryStatus.Draft);
        if (source == RecordFileSource.Record)
        {
            return await files.Where(f => f.Id == id)
                .Select(f => new StoredRecordFile(f.StorageKey, f.OriginalFileName, f.ContentType))
                .SingleOrDefaultAsync(cancellationToken);
        }

        var certificate = await db.CrewCertificates.AsNoTracking()
            .Where(c => c.Id == id && c.CrewMemberId == crewId && c.State != CertificateState.Draft)
            .Select(c => new { c.CrewRecordAttachmentId, c.MedicalRequestAttachmentId })
            .SingleOrDefaultAsync(cancellationToken);
        return certificate switch
        {
            { CrewRecordAttachmentId: { } own } => await files.Where(f => f.Id == own)
                .Select(f => new StoredRecordFile(f.StorageKey, f.OriginalFileName, f.ContentType))
                .SingleOrDefaultAsync(cancellationToken),
            { MedicalRequestAttachmentId: { } linked } => await db.MedicalRequestAttachments.AsNoTracking()
                .Where(a => a.Id == linked && a.DeletedAt == null)
                .Select(a => new StoredRecordFile(a.StorageKey, a.OriginalFileName, a.ContentType))
                .SingleOrDefaultAsync(cancellationToken),
            _ => null,
        };
    }

    public Task<OpenRecordUpdateView?> OpenUpdateAsync(int crewId, int viewerUserId, bool canEdit, CancellationToken cancellationToken) =>
        db.RecordUpdateRequests.AsNoTracking()
            .Where(r => r.CrewMemberId == crewId && r.Status == RecordUpdateStatus.Open)
            .Select(r => new OpenRecordUpdateView(
                r.Id,
                r.Version,
                r.ReasonCode,
                db.RecordUpdateReasons.Where(n => n.Code == r.ReasonCode).Select(n => n.Name).FirstOrDefault() ?? r.ReasonCode,
                r.DueDate,
                db.Users.Where(u => u.Id == r.AssigneeUserId).Select(u => u.DisplayName).First(),
                db.Users.Where(u => u.Id == r.RequestedBy).Select(u => u.DisplayName).First(),
                r.RequestedAt,
                canEdit || r.RequestedBy == viewerUserId))
            .SingleOrDefaultAsync(cancellationToken);

    public Task<CrewMedicalReview?> ReviewAsync(int crewId, CancellationToken cancellationToken) =>
        db.CrewMedicalReviews.AsNoTracking().SingleOrDefaultAsync(r => r.CrewMemberId == crewId, cancellationToken);

    public async Task<RecordUpdateOptionsView> UpdateOptionsAsync(CancellationToken cancellationToken) => new(
        await db.RecordUpdateReasons.AsNoTracking()
            .Where(r => r.IsActive)
            .OrderBy(r => r.SortOrder).ThenBy(r => r.Name)
            .Select(r => new RecordUpdateReasonView(r.Code, r.Name))
            .ToListAsync(cancellationToken),
        await RecordUpdateAssignees.In(db)
            .OrderBy(u => u.DisplayName).ThenBy(u => u.Id)
            .Select(u => new NamedReference(u.Id, u.DisplayName))
            .ToListAsync(cancellationToken));

    // ---- The query ----

    private IQueryable<Row> Rows() =>
        from c in db.CrewMembers.AsNoTracking()
        where c.IsActive
        from p in db.CrewMedicalProfiles.AsNoTracking().Where(p => p.CrewMemberId == c.Id).DefaultIfEmpty()
        from d in db.CrewDeployments.AsNoTracking()
            .Where(d => d.CrewMemberId == c.Id && (d.Status == DeploymentStatus.Onboard || d.Status == DeploymentStatus.Planned))
            .OrderBy(d => d.Status == DeploymentStatus.Onboard ? 0 : 1).ThenBy(d => d.JoiningDate).ThenBy(d => d.Id)
            .Take(1).DefaultIfEmpty()
        select new Row { Crew = c, Profile = p, Deployment = d };

    private IQueryable<Row> Matching(CrewRecordFilter filter, DateOnly today)
    {
        var rows = Rows();
        if (filter.Text is { } text)
        {
            var pattern = LikePattern.Contains(text);
            rows = rows.Where(r =>
                EF.Functions.ILike(r.Crew.EmployeeNumber, pattern, LikePattern.Escape)
                || EF.Functions.ILike(r.Crew.FamilyName + ", " + r.Crew.GivenName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(r.Crew.GivenName + " " + r.Crew.FamilyName, pattern, LikePattern.Escape)
                || EF.Functions.ILike(r.Crew.Position, pattern, LikePattern.Escape)
                || (r.Deployment != null && EF.Functions.ILike(r.Deployment.Vessel.Name, pattern, LikePattern.Escape)));
        }

        if (filter.CrewIds is { } ids)
        {
            rows = rows.Where(r => ids.Contains(r.Crew.Id));
        }

        if (filter.VesselId is { } vesselId)
        {
            rows = rows.Where(r => r.Deployment != null && r.Deployment.VesselId == vesselId);
        }

        if (filter.Status is { } status)
        {
            rows = status == CrewMedicalStatus.NoRecord
                ? rows.Where(r => r.Profile == null || r.Profile.MedicalStatus == CrewMedicalStatus.NoRecord)
                : rows.Where(r => r.Profile != null && r.Profile.MedicalStatus == status);
        }

        if (filter.CertificateType is not null || filter.Expiry is not null)
        {
            var certificates = Usable();
            if (filter.CertificateType is { } code)
            {
                certificates = certificates.Where(c => db.CrewCertificateTypes.Any(t => t.Id == c.CertificateTypeId && t.Code == code));
            }

            if (filter.Expiry is { } range)
            {
                var (from, to) = (range.ExpiresFrom, range.ExpiresTo);
                certificates = certificates.Where(c => c.ExpiresOn <= to && (from == null || c.ExpiresOn >= from));
            }

            rows = rows.Where(r => certificates.Any(c => c.CrewMemberId == r.Crew.Id));
        }

        var soon = today.AddDays(CrewCompliance.ExpiringDays);
        if (filter.Compliance is { } compliance)
        {
            var rank = ComplianceRank(compliance);
            rows = rows.Where(Compose(Rank(today), r => r == rank));
        }

        switch (filter.Preset)
        {
            case CrewRecordPreset.ValidClearances:
                return rows.Where(r => r.Profile != null && r.Profile.ClearanceValidUntil >= today);
            case CrewRecordPreset.ExpiringSoon:
                return rows.Where(r => r.Profile != null
                    && Usable().Any(c => c.CrewMemberId == r.Crew.Id && c.ExpiresOn >= today && c.ExpiresOn <= soon && r.Profile.RequiredTypeIds.Contains(c.CertificateTypeId)));
            case CrewRecordPreset.PendingUpdates:
                return rows.Where(r => db.RecordUpdateRequests.Any(u => u.CrewMemberId == r.Crew.Id && u.Status == RecordUpdateStatus.Open)
                    || db.RecordUpdates.Any(u => u.CrewMemberId == r.Crew.Id && u.Status == RecordChangeStatus.PendingApproval));
            case CrewRecordPreset.ReviewDue:
                return rows.Where(r => db.CrewMedicalReviews.Any(v => v.CrewMemberId == r.Crew.Id && v.NextReviewOn <= today));
            case CrewRecordPreset.FitToWork:
                return rows.Where(r => r.Profile != null && r.Profile.ClearanceValidUntil >= today
                    && (r.Profile.MedicalStatus == CrewMedicalStatus.FitToWork || r.Profile.MedicalStatus == CrewMedicalStatus.FitWithRestrictions));
            default:
                return rows;
        }
    }

    /// <summary><see cref="CrewCertificate.IsUsable"/> as SQL: a certificate with a problem never matches, whoever asks, so a filter can't reveal one.</summary>
    private IQueryable<CrewCertificate> Usable() => db.CrewCertificates.AsNoTracking()
        .Where(c => c.State == CertificateState.Current && (c.Outcome == null || c.Outcome != CertificateOutcome.NotAcceptable));

    /// <summary><see cref="CrewCompliance.ComplianceOf"/> as SQL, for the filter and the sort: worst first.</summary>
    private static Expression<Func<Row, int>> Rank(DateOnly today)
    {
        var soon = today.AddDays(CrewCompliance.ExpiringDays);
        return r =>
            r.Profile == null || r.Profile.CriticalMissing || (r.Profile.CriticalExpiry != null && r.Profile.CriticalExpiry < today) ? 0
            : r.Profile.NonCriticalMissing || (r.Profile.CriticalExpiry != null && r.Profile.CriticalExpiry <= soon)
                || (r.Profile.NonCriticalExpiry != null && r.Profile.NonCriticalExpiry <= soon) ? 1
            : 2;
    }

    private static int ComplianceRank(RecordCompliance compliance) => compliance switch
    {
        RecordCompliance.NonCompliant => 0,
        RecordCompliance.ActionRequired => 1,
        _ => 2,
    };

    private static readonly Expression<Func<Row, int>> StatusRank = r =>
        r.Profile == null || r.Profile.MedicalStatus == CrewMedicalStatus.NoRecord ? 2
        : r.Profile.MedicalStatus == CrewMedicalStatus.Unfit ? 0
        : r.Profile.MedicalStatus == CrewMedicalStatus.PendingUpdate ? 1
        : r.Profile.MedicalStatus == CrewMedicalStatus.FitWithRestrictions ? 3
        : 4;

    private static Expression<Func<Row, bool>> Compose(Expression<Func<Row, int>> value, Expression<Func<int, bool>> test) =>
        Expression.Lambda<Func<Row, bool>>(new Swap(test.Parameters[0], value.Body).Visit(test.Body), value.Parameters);

    private sealed class Swap(ParameterExpression from, Expression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }

    /// <summary>Every order ends with the name and the id, so pages never repeat or skip a row. Missing values go last either way.</summary>
    private static IQueryable<Row> Ordered(IQueryable<Row> rows, CrewRecordSort sort, bool descending, DateOnly today)
    {
        IOrderedQueryable<Row> By<T>(Expression<Func<Row, T>> key) => descending ? rows.OrderByDescending(key) : rows.OrderBy(key);
        IOrderedQueryable<Row> Then<T>(IOrderedQueryable<Row> first, Expression<Func<Row, T>> key) => descending ? first.ThenByDescending(key) : first.ThenBy(key);
        var ordered = sort switch
        {
            CrewRecordSort.CrewId => By(r => r.Crew.EmployeeNumber),
            CrewRecordSort.Rank => By(r => r.Crew.Position),
            CrewRecordSort.Vessel => Then(rows.OrderBy(r => r.Deployment == null), r => r.Deployment!.Vessel.Name),
            CrewRecordSort.Status => By(StatusRank),
            CrewRecordSort.NextExpiry => Then(rows.OrderBy(r => r.Profile == null || r.Profile.NextExpiry == null), r => r.Profile!.NextExpiry),
            CrewRecordSort.Compliance => By(Rank(today)),
            _ => Then(By(r => r.Crew.FamilyName), r => r.Crew.GivenName),
        };
        return sort == CrewRecordSort.Name
            ? ordered.ThenBy(r => r.Crew.Id)
            : ordered.ThenBy(r => r.Crew.FamilyName).ThenBy(r => r.Crew.GivenName).ThenBy(r => r.Crew.Id);
    }

    private IQueryable<Projected> Project(IQueryable<Row> rows) => rows.Select(r => new Projected
    {
        Id = r.Crew.Id,
        EmployeeNumber = r.Crew.EmployeeNumber,
        FamilyName = r.Crew.FamilyName,
        GivenName = r.Crew.GivenName,
        Rank = r.Crew.Position,
        Profile = r.Profile,
        VesselId = r.Deployment == null ? null : r.Deployment.VesselId,
        VesselName = r.Deployment == null ? null : r.Deployment.Vessel.Name,
        Assignment = r.Deployment == null ? null : r.Deployment.Status,
        UpdateRequested = db.RecordUpdateRequests.Any(u => u.CrewMemberId == r.Crew.Id && u.Status == RecordUpdateStatus.Open),
        UpdatePending = db.RecordUpdates.Any(u => u.CrewMemberId == r.Crew.Id && u.Status == RecordChangeStatus.PendingApproval),
        NextReviewOn = db.CrewMedicalReviews.Where(v => v.CrewMemberId == r.Crew.Id).Select(v => v.NextReviewOn).FirstOrDefault(),
    });

    private sealed class Projected
    {
        public int Id { get; init; }

        public required string EmployeeNumber { get; init; }

        public required string FamilyName { get; init; }

        public required string GivenName { get; init; }

        public required string Rank { get; init; }

        public CrewMedicalProfile? Profile { get; init; }

        public int? VesselId { get; init; }

        public string? VesselName { get; init; }

        public DeploymentStatus? Assignment { get; init; }

        public bool UpdateRequested { get; init; }

        public bool UpdatePending { get; init; }

        public DateOnly? NextReviewOn { get; init; }
    }

    private static CrewRecordRow ToRow(Projected r) => new(
        r.Id, r.EmployeeNumber, r.FamilyName, r.GivenName, r.Rank, r.VesselId, r.VesselName, r.Assignment, r.Profile?.Facts, r.UpdateRequested, r.UpdatePending,
        r.NextReviewOn);
}

/// <summary>Who can be asked to update a record: active users of the company who can use the wizard (decision 5).</summary>
internal static class RecordUpdateAssignees
{
    public static IQueryable<User> In(ImmunoCareDbContext db) => db.Users.AsNoTracking()
        .Where(u => u.IsActive
            && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsView))
            && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsEdit))
            && u.Roles.Any(ur => ur.Role!.Permissions.Any(p => p.Permission == Permissions.CrewRecordsViewClinical)));
}
