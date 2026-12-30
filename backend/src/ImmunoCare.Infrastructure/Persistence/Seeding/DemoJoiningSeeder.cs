using ImmunoCare.Application.Abstractions;
using ImmunoCare.Domain.Deployments;
using ImmunoCare.Infrastructure.Auditing;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Persistence.Seeding;

/// <summary>
/// DEVELOPMENT SEED DATA ONLY. Fictional joinings for the demo client's crew, on its own vessels. What someone gets depends
/// only on their id (<see cref="SampleOf"/>), and the ids' last digit decides the demo medical records, so every kind of
/// record meets every joining date.
/// </summary>
internal sealed class DemoJoiningSeeder(ImmunoCareDbContext db, TimeProvider clock, ChangeHistoryScope changeHistory) : IDemoJoiningSeeder
{
    /// <summary>By the id's tens, modulo 40; everyone else gets none. The id's last digit adds up to 9 days.</summary>
    private static readonly IReadOnlyList<DemoJoining> Samples =
    [
        new(DeploymentStatus.Planned, 1),
        new(DeploymentStatus.Planned, 11),
        new(DeploymentStatus.Planned, 21),
        new(DeploymentStatus.Planned, 32),
        new(DeploymentStatus.Planned, 42),
        new(DeploymentStatus.Planned, 52),
        new(DeploymentStatus.Planned, 62),
        new(DeploymentStatus.Planned, 72),
        new(DeploymentStatus.Planned, -12),
        new(DeploymentStatus.Onboard, -90),
        new(DeploymentStatus.Onboard, -60),
    ];

    /// <summary>Null for no assignment.</summary>
    private static DemoJoining? SampleOf(int crewId) =>
        crewId / 10 % 40 is var index && index < Samples.Count ? Samples[index] with { Days = Samples[index].Days + (crewId % 10) } : null;

    public async Task<DemoJoiningSeedResult> SeedAsync(CancellationToken cancellationToken)
    {
        // Fictional development data: no change history entries for it, as with the rest of the demo data.
        changeHistory.Suppressed = true;

        var client = await db.Clients.AsNoTracking()
            .Where(c => c.Code == DemoDataSeeder.DemoClientCode)
            .Select(c => new { c.Id, c.TimeZoneId })
            .SingleOrDefaultAsync(cancellationToken);
        if (client is null)
        {
            return new DemoJoiningSeedResult(false, 0, 0, 0, 0);
        }

        // Saved with the joinings, all or nothing.
        await using var transaction = db.Database.CurrentTransaction is null ? await db.Database.BeginTransactionAsync(cancellationToken) : null;

        // A database seeded before the demo data had vessels gets the same ones now.
        var vesselsAdded = 0;
        if (!await db.Vessels.IgnoreQueryFilters().AnyAsync(v => v.ClientId == client.Id, cancellationToken))
        {
            db.Vessels.AddRange(DemoDataSeeder.CreateVessels(client.Id));
            vesselsAdded = await db.SaveChangesAsync(cancellationToken);
        }

        var vessels = await db.Vessels.IgnoreQueryFilters()
            .Where(v => v.ClientId == client.Id && v.IsActive).OrderBy(v => v.Id).Select(v => v.Id).ToListAsync(cancellationToken);
        if (vessels.Count == 0)
        {
            return new DemoJoiningSeedResult(false, 0, 0, 0, 0);
        }

        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById(client.TimeZoneId)).DateTime);
        var crew = await db.CrewMembers.IgnoreQueryFilters().AsNoTracking()
            .Where(c => c.ClientId == client.Id && c.IsActive
                && !db.CrewDeployments.IgnoreQueryFilters().Any(d => d.ClientId == client.Id && d.CrewMemberId == c.Id
                    && (d.Status == DeploymentStatus.Planned || d.Status == DeploymentStatus.Onboard)))
            .Select(c => new { c.Id, c.Position })
            .ToListAsync(cancellationToken);

        var added = crew
            .Select(c => (Crew: c, Sample: SampleOf(c.Id)))
            .Where(c => c.Sample is not null)
            .Select(c => new CrewDeployment
            {
                ClientId = client.Id,
                CrewMemberId = c.Crew.Id,
                VesselId = vessels[c.Crew.Id % vessels.Count],
                Position = c.Crew.Position,
                JoiningDate = today.AddDays(c.Sample!.Days),
                Status = c.Sample.Status,
            })
            .ToList();
        db.CrewDeployments.AddRange(added);
        await db.SaveChangesAsync(cancellationToken);
        if (transaction is not null)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        return new DemoJoiningSeedResult(
            true,
            vesselsAdded,
            added.Count(d => d.Status == DeploymentStatus.Planned && d.JoiningDate >= today),
            added.Count(d => d.Status == DeploymentStatus.Planned && d.JoiningDate < today),
            added.Count(d => d.Status == DeploymentStatus.Onboard));
    }
}

/// <param name="Days">The joining date, counted from today.</param>
internal sealed record DemoJoining(DeploymentStatus Status, int Days);
