using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.CrewRecords;

/// <summary>The client's certificate types and requirements matrix, read once per command.</summary>
internal sealed record CrewRecordRules(IReadOnlyList<CrewCertificateType> Types, IReadOnlyList<CertificateRequirement> Matrix)
{
    public int? FitToWorkTypeId => Types.FirstOrDefault(t => t.Code == StandardCrewRecords.FitToWorkClearanceCode)?.Id;

    public static async Task<CrewRecordRules> ReadAsync(ImmunoCareDbContext db, int clientId, CancellationToken cancellationToken) => new(
        await db.CrewCertificateTypes.IgnoreQueryFilters().AsNoTracking().Where(t => t.ClientId == clientId).ToListAsync(cancellationToken),
        await db.CertificateRequirements.IgnoreQueryFilters().AsNoTracking().Where(r => r.ClientId == clientId).ToListAsync(cancellationToken));
}

/// <summary>
/// Locks and recalculates crew medical profiles (crew-medical-records.md, decision 3). Every query names the client, so it
/// works inside a request and in the start-up task, which has no current client.
/// </summary>
internal static class CrewProfiles
{
    /// <summary>How many crew members a rebuild reads and locks at once.</summary>
    private const int BatchSize = 500;

    /// <summary>
    /// The crew member's profile, locked until the transaction ends and made when there is none. Whoever changes the crew
    /// member's records takes this lock first, so two changes never work from the same earlier state.
    /// </summary>
    public static async Task<CrewMedicalProfile> LockAsync(ImmunoCareDbContext db, int clientId, int crewMemberId, CancellationToken cancellationToken)
    {
        await LockAsync(db, clientId, [crewMemberId], cancellationToken);
        var profile = await db.CrewMedicalProfiles.IgnoreQueryFilters()
            .SingleAsync(p => p.ClientId == clientId && p.CrewMemberId == crewMemberId, cancellationToken);
        await db.Entry(profile).ReloadAsync(cancellationToken);
        return profile;
    }

    /// <summary>
    /// Works the profile out again from the saved rows; the caller saves. Call it after saving the entry and certificates,
    /// because the profile refers to them.
    /// </summary>
    public static async Task RecalculateAsync(ImmunoCareDbContext db, CrewMedicalProfile profile, CrewRecordRules rules, CancellationToken cancellationToken)
    {
        var facts = await ReadAsync(db, profile.ClientId, [profile.CrewMemberId], cancellationToken);
        Apply(profile, facts, rules);
    }

    /// <summary>Every active crew member's profile again; answers how many changed. Each batch is one transaction.</summary>
    public static async Task<int> RebuildAsync(ImmunoCareDbContext db, int clientId, CancellationToken cancellationToken)
    {
        var rules = await CrewRecordRules.ReadAsync(db, clientId, cancellationToken);
        var crewIds = await db.CrewMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.ClientId == clientId && c.IsActive)
            .OrderBy(c => c.Id).Select(c => c.Id)
            .ToListAsync(cancellationToken);
        var changed = 0;
        foreach (var batch in crewIds.Chunk(BatchSize))
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await LockAsync(db, clientId, batch, cancellationToken);
            var profiles = await db.CrewMedicalProfiles.IgnoreQueryFilters()
                .Where(p => p.ClientId == clientId && batch.Contains(p.CrewMemberId))
                .ToListAsync(cancellationToken);
            var facts = await ReadAsync(db, clientId, batch, cancellationToken);
            foreach (var profile in profiles)
            {
                Apply(profile, facts, rules);
            }

            db.ChangeTracker.DetectChanges();
            changed += db.ChangeTracker.Entries<CrewMedicalProfile>().Count(e => e.State == EntityState.Modified);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }

        return changed;
    }

    /// <summary>What this crew member needs, by the matrix and their data now.</summary>
    public static async Task<IReadOnlyList<ResolvedRequirement>> RequirementsAsync(
        ImmunoCareDbContext db, int clientId, int crewMemberId, CrewRecordRules rules, CancellationToken cancellationToken) =>
        (await RequirementsAsync(db, clientId, [crewMemberId], rules, cancellationToken))[crewMemberId];

    /// <summary>The same for several crew members.</summary>
    public static async Task<IReadOnlyDictionary<int, IReadOnlyList<ResolvedRequirement>>> RequirementsAsync(
        ImmunoCareDbContext db, int clientId, IReadOnlyCollection<int> crewMemberIds, CrewRecordRules rules, CancellationToken cancellationToken)
    {
        // Most crew share the same few inputs, so each combination is worked out once.
        var resolved = new Dictionary<CrewRequirementInputs, IReadOnlyList<ResolvedRequirement>>();
        return (await InputsAsync(db, clientId, crewMemberIds, cancellationToken)).ToDictionary(c => c.Key, c =>
        {
            if (!resolved.TryGetValue(c.Value, out var requirements))
            {
                resolved[c.Value] = requirements = CertificateRequirements.Resolve(rules.Matrix, c.Value);
            }

            return requirements;
        });
    }

    private static async Task LockAsync(ImmunoCareDbContext db, int clientId, IReadOnlyCollection<int> crewMemberIds, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("A profile is locked in the transaction that changes the records.");
        }

        // Always in the crew members' order, so two rebuilds can't wait for each other.
        var ids = crewMemberIds.Order().ToArray();
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "CrewMedicalProfiles" ("ClientId", "CrewMemberId", "MedicalStatus", "CriticalMissing", "NonCriticalMissing", "RequiredTypeIds", "CreatedAt")
            SELECT {clientId}, crew, 'NoRecord', TRUE, FALSE, ARRAY[]::integer[], now() FROM unnest({ids}) AS crew ORDER BY crew
            ON CONFLICT ("ClientId", "CrewMemberId") DO NOTHING
            """, cancellationToken);
        await db.Database
            .SqlQuery<int>($"""
                SELECT "Id" AS "Value" FROM "CrewMedicalProfiles"
                WHERE "ClientId" = {clientId} AND "CrewMemberId" = ANY({ids})
                ORDER BY "CrewMemberId" FOR UPDATE
                """)
            .ToListAsync(cancellationToken);
    }

    private static void Apply(CrewMedicalProfile profile, RecordRows rows, CrewRecordRules rules)
    {
        var current = CrewCompliance.CurrentExam(rows.Entries[profile.CrewMemberId]);
        var requirements = CertificateRequirements.Resolve(rules.Matrix, rows.Inputs[profile.CrewMemberId]);
        profile.Apply(
            current?.Id,
            CrewCompliance.Facts(current, [.. rows.Certificates[profile.CrewMemberId]], requirements, rules.FitToWorkTypeId),
            requirements.Where(r => r.Applies).Select(r => r.CertificateTypeId));
    }

    private static async Task<RecordRows> ReadAsync(
        ImmunoCareDbContext db, int clientId, IReadOnlyCollection<int> crewMemberIds, CancellationToken cancellationToken)
    {
        var ids = crewMemberIds.ToList();
        var entries = await db.MedicalRecordEntries.IgnoreQueryFilters().AsNoTracking()
            .Where(e => e.ClientId == clientId && ids.Contains(e.CrewMemberId) && e.Status == RecordEntryStatus.Active && e.Kind == RecordEntryKind.MedicalRecord)
            .ToListAsync(cancellationToken);
        var certificates = await db.CrewCertificates.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.ClientId == clientId && ids.Contains(c.CrewMemberId) && c.State == CertificateState.Current)
            .ToListAsync(cancellationToken);
        return new RecordRows(
            entries.ToLookup(e => e.CrewMemberId),
            certificates.ToLookup(c => c.CrewMemberId),
            await InputsAsync(db, clientId, ids, cancellationToken));
    }

    /// <summary>The rank, the current assignment (on board first, then the next to join) and its vessel's flag.</summary>
    private static async Task<IReadOnlyDictionary<int, CrewRequirementInputs>> InputsAsync(
        ImmunoCareDbContext db, int clientId, IReadOnlyCollection<int> crewMemberIds, CancellationToken cancellationToken)
    {
        var ids = crewMemberIds.ToList();
        var ranks = await db.CrewMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.ClientId == clientId && ids.Contains(c.Id))
            .Select(c => new { c.Id, c.Position })
            .ToListAsync(cancellationToken);
        var assignments = (await db.CrewDeployments.IgnoreQueryFilters().AsNoTracking()
                .Where(d => d.ClientId == clientId && ids.Contains(d.CrewMemberId)
                    && (d.Status == DeploymentStatus.Onboard || d.Status == DeploymentStatus.Planned))
                .Select(d => new { d.CrewMemberId, d.Id, d.Status, d.JoiningDate, d.Vessel.FlagState })
                .ToListAsync(cancellationToken))
            .ToLookup(d => d.CrewMemberId);
        return ranks.ToDictionary(c => c.Id, c =>
        {
            var current = assignments[c.Id].OrderBy(d => d.Status == DeploymentStatus.Onboard ? 0 : 1).ThenBy(d => d.JoiningDate).ThenBy(d => d.Id).FirstOrDefault();
            return new CrewRequirementInputs(c.Position, CrewAssignments.Of(current?.Status), current?.FlagState);
        });
    }

    private sealed record RecordRows(
        ILookup<int, MedicalRecordEntry> Entries, ILookup<int, CrewCertificate> Certificates, IReadOnlyDictionary<int, CrewRequirementInputs> Inputs);
}
