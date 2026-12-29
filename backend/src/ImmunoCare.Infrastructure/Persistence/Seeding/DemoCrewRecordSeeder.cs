using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Infrastructure.Auditing;
using ImmunoCare.Infrastructure.CrewRecords;
using ImmunoCare.Infrastructure.MedicalRequests;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence.Seeding;

/// <summary>
/// DEVELOPMENT SEED DATA ONLY. Fictional medical records for the demo client's crew, source Manual, by an external
/// provider that doesn't exist. What someone gets depends only on their id, so the figures can be worked out by hand:
/// see <see cref="Samples"/>.
/// </summary>
internal sealed class DemoCrewRecordSeeder(ImmunoCareDbContext db, TimeProvider clock, ChangeHistoryScope changeHistory) : IDemoCrewRecordSeeder
{
    /// <summary>By crew id modulo 10; null for no record. Days are counted from today; the exam was a year before the expiry.</summary>
    internal static readonly IReadOnlyList<DemoCrewRecord?> Samples =
    [
        new(FitnessOutcome.FitToWork, ExpiresInDays: 300),
        new(FitnessOutcome.FitToWork, ExpiresInDays: 200),
        new(FitnessOutcome.FitToWork, ExpiresInDays: 120),
        new(FitnessOutcome.FitToWork, ExpiresInDays: 75),
        new(FitnessOutcome.FitToWork, ExpiresInDays: 20),
        new(FitnessOutcome.FitWithRestrictions, ExpiresInDays: 150),
        new(FitnessOutcome.FitToWork, ExpiresInDays: -15),
        new(FitnessOutcome.Unfit, ExpiresInDays: 330),
        null,
        null,
    ];

    public async Task<DemoCrewRecordSeedResult> SeedAsync(CancellationToken cancellationToken)
    {
        // Fictional development data: no change history entries for it, as with the rest of the demo data.
        changeHistory.Suppressed = true;

        var client = await db.Clients.AsNoTracking()
            .Where(c => c.Code == DemoDataSeeder.DemoClientCode)
            .Select(c => new { c.Id, c.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (client is null)
        {
            return new DemoCrewRecordSeedResult(false, 0, 0);
        }

        // Who confirmed them must be a user of the company.
        if (await db.Users.IgnoreQueryFilters()
            .Where(u => u.ClientId == client.Id && u.IsActive).OrderBy(u => u.Id).Select(u => (int?)u.Id)
            .FirstOrDefaultAsync(cancellationToken) is not { } confirmedBy)
        {
            return new DemoCrewRecordSeedResult(false, 0, 0);
        }

        var now = clock.GetUtcNow();
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(client.TimeZoneId)).DateTime);
        var rules = await CrewRecordRules.ReadAsync(db, client.Id, cancellationToken);
        var typeIds = rules.Types.ToDictionary(t => t.Code, t => t.Id);
        var crew = await db.CrewMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.ClientId == client.Id && c.IsActive
                && !db.MedicalRecordEntries.IgnoreQueryFilters().Any(e => e.ClientId == client.Id && e.CrewMemberId == c.Id))
            .OrderBy(c => c.Id).Select(c => c.Id)
            .ToListAsync(cancellationToken);

        var added = 0;
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        foreach (var crewId in crew)
        {
            if (Samples[crewId % Samples.Count] is not { } sample)
            {
                continue;
            }

            var profile = await CrewProfiles.LockAsync(db, client.Id, crewId, cancellationToken);
            var examDate = today.AddDays(sample.ExpiresInDays).AddYears(-1);
            var entry = new MedicalRecordEntry
            {
                ClientId = client.Id,
                CrewMemberId = crewId,
                Kind = RecordEntryKind.MedicalRecord,
                Source = RecordEntrySource.Manual,
                Purpose = RecordPurpose.Periodic,
                ExamDate = examDate,
                ExternalProvider = "Harborlight Clinic (fictional)",
                Outcome = sample.Outcome,
                RestrictionSummary = RecordOutcomes.NeedsRestrictions(sample.Outcome) ? "Fictional restriction for testing" : null,
            };
            entry.Activate(await RequestNumbers.NextRecordAsync(db, client.Id, today.Year, cancellationToken), confirmedBy, now, Guid.NewGuid());
            string[] codes = sample.Outcome == FitnessOutcome.Unfit
                ? []
                : [StandardCrewRecords.MedicalCertificateCode, StandardCrewRecords.FitToWorkClearanceCode];
            var certificates = codes.Select(code => new CrewCertificate
            {
                ClientId = client.Id,
                CrewMemberId = crewId,
                Entry = entry,
                CertificateTypeId = typeIds[code],
                Issuer = "Harborlight Clinic (fictional)",
                IssuedOn = examDate,
                ExpiresOn = today.AddDays(sample.ExpiresInDays),
            }).ToList();
            RecordFiling.File(entry, certificates, [], [], rules.Types);
            db.MedicalRecordEntries.Add(entry);
            db.CrewCertificates.AddRange(certificates);
            await db.SaveChangesAsync(cancellationToken);
            await CrewProfiles.RecalculateAsync(db, profile, rules, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
            added++;
        }

        await transaction.CommitAsync(cancellationToken);
        return new DemoCrewRecordSeedResult(true, added, crew.Count - added);
    }
}

internal sealed record DemoCrewRecord(FitnessOutcome Outcome, int ExpiresInDays);
