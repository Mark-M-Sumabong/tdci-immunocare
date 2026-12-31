using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Common;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>The Create Medical Record wizard's database work (crew-medical-records.md, module C1).</summary>
internal sealed class RecordDraftStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IRecordDraftStore
{
    private const int MaxLinkable = 20;

    public async Task<IRecordDraftSession> BeginAsync(CancellationToken cancellationToken) =>
        new RecordDraftSession(db, await db.Database.BeginTransactionAsync(cancellationToken), ClientId());

    public async Task<(IReadOnlyList<CrewCertificateType> Types, IReadOnlyList<NamedReference> Clinics, IReadOnlyList<DocumentTypeFacts> DocumentTypes,
        Func<RecordPurpose?, ValidityRuleFacts> ClearanceRule)> OptionsAsync(CancellationToken cancellationToken) => (
            await db.CrewCertificateTypes.AsNoTracking().Where(t => t.IsActive).OrderBy(t => t.SortOrder).ThenBy(t => t.Name).ToListAsync(cancellationToken),
            await ClinicQueries.Offered(db).AsNoTracking().OrderBy(c => c.Name).ThenBy(c => c.Id).Select(c => new NamedReference(c.Id, c.Name)).ToListAsync(cancellationToken),
            [.. (await RecordDraftReads.DocumentTypesAsync(db, cancellationToken)).Where(t => t.IsActive)],
            await RecordDraftReads.ClearanceRuleAsync(db, cancellationToken));

    public async Task<IReadOnlyList<LinkableRequestView>> LinkableRequestsAsync(
        int crewId, string? text, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var requests = (await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken))
            .Where(r => r.CrewMemberId == crewId);
        if (text is not null)
        {
            var pattern = LikePattern.Contains(text);
            requests = requests.Where(r => EF.Functions.ILike(r.SubmissionNumber!, pattern, LikePattern.Escape));
        }

        var found = await RecordDraftReads.FinalizedAsync(db, ClientId(), requests, MaxLinkable, cancellationToken);
        var ids = found.Select(r => r.Facts.Id).ToList();
        var records = await db.MedicalRecordEntries.AsNoTracking()
            .Where(e => e.Status == RecordEntryStatus.Active && e.MedicalRequestId != null && ids.Contains(e.MedicalRequestId.Value))
            .Select(e => new { e.Id, e.RecordNumber, e.MedicalRequestId })
            .ToListAsync(cancellationToken);
        return
        [
            .. found.Select(r =>
            {
                var record = records.Find(e => e.MedicalRequestId == r.Facts.Id);
                return new LinkableRequestView(
                    r.Facts.Id, r.Facts.Number, r.Purpose, r.Facts.ExamDate, r.Facts.ClinicName, r.Facts.Outcome, record?.Id, record?.RecordNumber);
            }),
        ];
    }

    private int ClientId() => currentClient.ClientId ?? throw new InvalidOperationException("Medical record drafts need a client.");
}

/// <summary>Reads shared by the store and its session, within the session's client.</summary>
internal static class RecordDraftReads
{
    public static async Task<IReadOnlyList<DocumentTypeFacts>> DocumentTypesAsync(ImmunoCareDbContext db, CancellationToken cancellationToken) =>
        await db.DocumentTypes.AsNoTracking()
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new DocumentTypeFacts(t.Id, t.Code, t.Name, t.IsActive, t.Sensitivity))
            .ToListAsync(cancellationToken);

    /// <summary>The clearance validity rule of the medical request purpose that a record's purpose stands for, else the default one.</summary>
    public static async Task<Func<RecordPurpose?, ValidityRuleFacts>> ClearanceRuleAsync(ImmunoCareDbContext db, CancellationToken cancellationToken)
    {
        var rules = await ResultCodes.ValidityRulesAsync(db, cancellationToken);
        var purposes = await db.MedicalRequestPurposes.AsNoTracking().ToDictionaryAsync(p => p.Code, p => p.Id, cancellationToken);
        return purpose => ClearanceValidity.Resolve(
            rules, CertificateValidity.RequestPurposeCode(purpose) is { } code ? purposes.GetValueOrDefault(code) : 0);
    }

    /// <summary>The finalized ones of these requests as a record takes them over, newest first: the same facts as when finalizing.</summary>
    public static async Task<IReadOnlyList<(LinkedRequestFacts Facts, string Purpose)>> FinalizedAsync(
        ImmunoCareDbContext db, int clientId, IQueryable<MedicalRequest> requests, int limit, CancellationToken cancellationToken)
    {
        var rows = await requests
            .Where(r => r.FinalizedBy != null && r.Clearance != null && r.ResultsReleasedAt != null)
            .OrderByDescending(r => r.CompletedAt).ThenByDescending(r => r.Id)
            .Take(limit)
            .Select(r => new
            {
                r.Id,
                Number = r.SubmissionNumber ?? r.RequestNumber,
                ExaminedAt = r.CheckedInAt ?? r.ResultsReleasedAt!.Value,
                r.ClinicId,
                Clinic = db.Clinics.Where(c => c.Id == r.ClinicId).Select(c => c.Name).FirstOrDefault(),
                Clearance = r.Clearance!.Value,
                r.RestrictionSummary,
                Purpose = db.MedicalRequestPurposes.Where(p => p.Id == r.PurposeId).Select(p => new { p.Code, p.Name }).First(),
            })
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return [];
        }

        var zone = TimeZoneInfo.FindSystemTimeZoneById(
            await db.Clients.Where(c => c.Id == clientId).Select(c => c.TimeZoneId).SingleAsync(cancellationToken));
        return
        [
            .. rows.Select(r =>
            {
                var outcome = FinalizedRecords.OutcomeOf(r.Clearance);
                return (new LinkedRequestFacts(
                    r.Id, r.Number, DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(r.ExaminedAt, zone).DateTime), r.ClinicId, r.Clinic, outcome,
                    r.RestrictionSummary, FinalizedRecords.DecidesStatus(r.Purpose.Code, outcome)), r.Purpose.Name);
            }),
        ];
    }
}

/// <summary>The crew member of a draft, with the current assignment.</summary>
internal static class DraftCrews
{
    public static async Task<DraftCrew?> FindAsync(ImmunoCareDbContext db, int crewId, CancellationToken cancellationToken)
    {
        var crew = await db.CrewMembers.AsNoTracking()
            .Where(c => c.Id == crewId)
            .Select(c => new { c.Id, c.EmployeeNumber, c.FamilyName, c.GivenName, c.Position, c.IsActive })
            .SingleOrDefaultAsync(cancellationToken);
        if (crew is null)
        {
            return null;
        }

        // The current assignment as in the list: on board first, then the next to join.
        var assignment = await db.CrewDeployments.AsNoTracking()
            .Where(d => d.CrewMemberId == crewId && (d.Status == DeploymentStatus.Onboard || d.Status == DeploymentStatus.Planned))
            .OrderBy(d => d.Status == DeploymentStatus.Onboard ? 0 : 1).ThenBy(d => d.JoiningDate).ThenBy(d => d.Id)
            .Select(d => new { d.VesselId, d.Vessel.Name, d.Status })
            .FirstOrDefaultAsync(cancellationToken);
        return new DraftCrew(
            crew.Id, crew.EmployeeNumber, crew.FamilyName, crew.GivenName, crew.Position, crew.IsActive,
            assignment is null ? null : new CrewVesselView(assignment.VesselId, assignment.Name, CrewAssignments.Of(assignment.Status)));
    }
}

internal class RecordDraftSession(ImmunoCareDbContext db, IDbContextTransaction transaction, int clientId) : IRecordDraftSession
{
    private bool committed;
    private CrewMedicalProfile? profile;

    protected ImmunoCareDbContext Db => db;

    /// <summary>Whoever changes the crew member's records takes this lock first.</summary>
    protected async Task LockProfileAsync(int crewId, CancellationToken cancellationToken) =>
        profile = await CrewProfiles.LockAsync(db, clientId, crewId, cancellationToken);

    public int ClientId => clientId;

    public Task<DraftCrew?> CrewAsync(int crewId, CancellationToken cancellationToken) => DraftCrews.FindAsync(db, crewId, cancellationToken);

    public async Task<int?> OpenDraftAsync(int crewId, int userId, string mode, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"record-draft:{clientId}:{userId}:{crewId}:{mode}"}, 0))", cancellationToken);
        var kind = mode == RecordDraftModes.Certificates ? RecordEntryKind.CertificateFiling : RecordEntryKind.MedicalRecord;
        var isUpdate = mode == RecordDraftModes.Update;
        return await db.MedicalRecordEntries.AsNoTracking()
            .Where(e => e.CrewMemberId == crewId && e.CreatedBy == userId && e.Status == RecordEntryStatus.Draft && e.Kind == kind && e.RecordUpdateId == null
                && (e.SupersedesEntryId != null) == isUpdate)
            .Select(e => (int?)e.Id)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<MedicalRecordEntry?> CurrentRecordAsync(int crewId, int? entryId, CancellationToken cancellationToken)
    {
        var exams = await db.MedicalRecordEntries.AsNoTracking()
            .Where(e => e.CrewMemberId == crewId && e.Status == RecordEntryStatus.Active && e.Kind == RecordEntryKind.MedicalRecord
                && (entryId == null || e.Id == entryId))
            .ToListAsync(cancellationToken);
        return entryId is null ? CrewCompliance.CurrentExam(exams) : exams.SingleOrDefault();
    }

    public async Task<RecordDraftOwner?> LockAsync(int draftId, bool withCrew, CancellationToken cancellationToken)
    {
        if (withCrew)
        {
            if (await db.MedicalRecordEntries.AsNoTracking().Where(e => e.Id == draftId).Select(e => (int?)e.CrewMemberId)
                    .SingleOrDefaultAsync(cancellationToken) is not { } crewId)
            {
                return null;
            }

            await LockProfileAsync(crewId, cancellationToken);
        }

        await db.Database
            .SqlQuery<int>($"""SELECT "Id" AS "Value" FROM "MedicalRecordEntries" WHERE "Id" = {draftId} AND "ClientId" = {clientId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return await db.MedicalRecordEntries.AsNoTracking()
            .Where(e => e.Id == draftId)
            .Select(e => new RecordDraftOwner(e.Id, e.CreatedBy, e.CrewMemberId, e.Status == RecordEntryStatus.Draft, e.RecordNumber, e.RecordUpdateId != null))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<RecordDraftState> ReadAsync(int draftId, CancellationToken cancellationToken)
    {
        var draft = await db.MedicalRecordEntries.SingleAsync(e => e.Id == draftId, cancellationToken);
        var crewId = draft.CrewMemberId;
        var rules = await CrewRecordRules.ReadAsync(db, clientId, cancellationToken);
        var earlier = await EarlierVersionsAsync(draft.SupersedesEntryId, cancellationToken);
        return new RecordDraftState
        {
            Draft = draft,
            Crew = (await CrewAsync(crewId, cancellationToken))!,
            Entries = await db.MedicalRecordEntries
                .Where(e => e.CrewMemberId == crewId && e.Status == RecordEntryStatus.Active)
                .ToListAsync(cancellationToken),
            Base = draft.SupersedesEntryId is { } baseId ? await db.MedicalRecordEntries.SingleAsync(e => e.Id == baseId, cancellationToken) : null,
            Certificates = await db.CrewCertificates.Where(c => c.EntryId == draftId).OrderBy(c => c.Id).ToListAsync(cancellationToken),
            Files = await db.CrewRecordAttachments.Where(f => f.EntryId == draftId && f.DeletedAt == null).OrderBy(f => f.Id).ToListAsync(cancellationToken),
            Withdrawals = await db.CrewCertificateWithdrawals.Where(w => w.EntryId == draftId).ToListAsync(cancellationToken),
            Current = await db.CrewCertificates.Include(c => c.Entry)
                .Where(c => c.CrewMemberId == crewId && c.State == CertificateState.Current)
                .ToListAsync(cancellationToken),
            EarlierVersions = earlier,
            EarlierFiles = earlier.Count == 0
                ? []
                : await db.CrewRecordAttachments.AsNoTracking().Where(f => earlier.Contains(f.EntryId) && f.DeletedAt == null).ToListAsync(cancellationToken),
            Types = rules.Types,
            DocumentTypes = await RecordDraftReads.DocumentTypesAsync(db, cancellationToken),
            Requirements = await CrewProfiles.RequirementsAsync(db, clientId, crewId, rules, cancellationToken),
            ClearanceRule = await RecordDraftReads.ClearanceRuleAsync(db, cancellationToken),
            ClinicName = await db.Clinics.Where(c => c.Id == draft.ClinicId).Select(c => c.Name).SingleOrDefaultAsync(cancellationToken),
            RequestNumber = await db.MedicalRequests.Where(r => r.Id == draft.MedicalRequestId)
                .Select(r => r.SubmissionNumber ?? r.RequestNumber).SingleOrDefaultAsync(cancellationToken),
            OpenUpdate = await db.RecordUpdateRequests.AsNoTracking()
                .SingleOrDefaultAsync(r => r.CrewMemberId == crewId && r.Status == RecordUpdateStatus.Open, cancellationToken),
        };
    }

    public async Task<LinkedRequestFacts?> RequestAsync(int requestId, int crewId, RequestScopeViewer viewer, CancellationToken cancellationToken)
    {
        var requests = (await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken))
            .Where(r => r.Id == requestId && r.CrewMemberId == crewId);
        var found = await RecordDraftReads.FinalizedAsync(db, clientId, requests, 1, cancellationToken);
        return found.Count == 0 ? null : found[0].Facts;
    }

    public Task<string?> OfferedClinicAsync(int clinicId, CancellationToken cancellationToken) =>
        ClinicQueries.Offered(db).Where(c => c.Id == clinicId).Select(c => c.Name).SingleOrDefaultAsync(cancellationToken);

    public async Task<MedicalRecordEntry?> ByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await db.Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({$"record-create-key:{clientId}:{key:N}"}, 0))", cancellationToken);
        return await db.MedicalRecordEntries.AsNoTracking()
            .SingleOrDefaultAsync(e => e.IdempotencyKey == key && e.Source != RecordEntrySource.MedicalRequest, cancellationToken);
    }

    public async Task<RecordUpdateRequest?> UpdateRequestAsync(int id, CancellationToken cancellationToken)
    {
        await db.Database
            .SqlQuery<int>($"""SELECT "Id" AS "Value" FROM "RecordUpdateRequests" WHERE "Id" = {id} AND "ClientId" = {clientId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return await db.RecordUpdateRequests.SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
    }

    public void Add(AuditableEntity row) => db.Add(row);

    public void Remove(AuditableEntity row) => db.Remove(row);

    public Task SaveAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);

    public Task<string> NextNumberAsync(int year, CancellationToken cancellationToken) => RequestNumbers.NextRecordAsync(db, clientId, year, cancellationToken);

    public Task<bool> CommitAsync(MedicalRecordEntry? draft, bool recalculate, CancellationToken cancellationToken) =>
        SaveAndCommitAsync(draft, recalculate, cancellationToken);

    /// <param name="versioned">Its version covers the certificates and files too: only what its author last saw is created.</param>
    protected async Task<bool> SaveAndCommitAsync(AuditableEntity? versioned, bool recalculate, CancellationToken cancellationToken)
    {
        if (versioned is not null)
        {
            db.Entry(versioned).Property(e => e.ModifiedAt).IsModified = true;
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            if (recalculate)
            {
                await CrewProfiles.RecalculateAsync(
                    db, profile ?? throw new InvalidOperationException("Lock the crew member first."), await CrewRecordRules.ReadAsync(db, clientId, cancellationToken), cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }
        }
        catch (DbUpdateConcurrencyException)
        {
            return false;
        }

        await transaction.CommitAsync(cancellationToken);
        committed = true;
        return true;
    }

    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        if (!committed)
        {
            db.ChangeTracker.Clear();
        }
    }

    /// <summary>The base and what it took the place of, back to the first version. A finalized request can have replaced several.</summary>
    private async Task<HashSet<int>> EarlierVersionsAsync(int? baseId, CancellationToken cancellationToken)
    {
        var versions = new HashSet<int>();
        for (var next = baseId; next is { } id && versions.Add(id);)
        {
            next = await db.MedicalRecordEntries.Where(e => e.Id == id).Select(e => e.SupersedesEntryId).SingleAsync(cancellationToken);
        }

        return versions;
    }
}
