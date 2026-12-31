using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace ImmunoCare.Infrastructure.Clinics;

/// <summary>Clinic Management's changes (clinic-management.md, section 3), each in one transaction.</summary>
internal sealed class ClinicChangeStore(ImmunoCareDbContext db, ICurrentClient currentClient) : IClinicChangeStore
{
    public async Task<IClinicChangeSession> BeginAsync(CancellationToken cancellationToken)
    {
        var clientId = currentClient.ClientId ?? throw new InvalidOperationException("Changing a clinic needs a client.");
        return new ClinicChangeSession(db, await db.Database.BeginTransactionAsync(cancellationToken), clientId);
    }
}

internal sealed class ClinicChangeSession(ImmunoCareDbContext db, IDbContextTransaction transaction, int clientId) : IClinicChangeSession
{
    public int ClientId => clientId;

    public async Task<ClinicChangeKey?> ByKeyAsync(Guid key, CancellationToken cancellationToken)
    {
        await LockNameAsync($"clinic-change-key:{clientId}:{key:N}", cancellationToken);
        return await db.ClinicChangeKeys.AsNoTracking().SingleOrDefaultAsync(k => k.Key == key, cancellationToken);
    }

    public async Task<bool> NameTakenAsync(string name, int? exceptClinicId, CancellationToken cancellationToken)
    {
        await LockNameAsync($"clinic-names:{clientId}", cancellationToken);
        var lower = name.ToLowerInvariant();
        return await db.Clinics.AnyAsync(c => c.Id != exceptClinicId && c.Name.ToLower() == lower, cancellationToken);
    }

    private Task LockNameAsync(string name, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({name}, 0))", cancellationToken);

    /// <summary>
    /// FOR NO KEY UPDATE: two changes of one clinic wait for each other, while a request that is being booked there, which
    /// only refers to the row, doesn't.
    /// </summary>
    public async Task<LockedClinic?> LockAsync(int clinicId, CancellationToken cancellationToken)
    {
        await db.Database
            .SqlQuery<int>($"""SELECT "Id" AS "Value" FROM "Clinics" WHERE "Id" = {clinicId} AND "ClientId" = {clientId} FOR NO KEY UPDATE""")
            .ToListAsync(cancellationToken);
        var clinic = await db.Clinics
            .AsSplitQuery()
            .Include(c => c.Accreditations)
            .Include(c => c.ServiceTypes)
            .Include(c => c.OperatingHours)
            .Include(c => c.Closures)
            .SingleOrDefaultAsync(c => c.Id == clinicId, cancellationToken);
        return clinic is null ? null : new LockedClinic(clinic, ClinicQueries.ToFacts(clinic));
    }

    public async Task<IReadOnlyList<ClinicAppointment>> AppointmentsAsync(int clinicId, DateOnly from, CancellationToken cancellationToken) =>
        [.. (await ClinicDirectoryStore.AppointmentsAsync(db, clinicId, from, cancellationToken))[clinicId]];

    public async Task<IReadOnlySet<int>> ActiveServiceTypesAsync(CancellationToken cancellationToken) =>
        await db.MedicalServiceTypes.AsNoTracking().Where(s => s.IsActive).Select(s => s.Id).ToHashSetAsync(cancellationToken);

    public async Task<IReadOnlyList<ClinicContact>> ContactsAsync(int clinicId, CancellationToken cancellationToken) =>
        await db.ClinicContacts.Where(c => c.ClinicId == clinicId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ClinicContract>> ContractsAsync(int clinicId, CancellationToken cancellationToken) =>
        await db.ClinicContracts.Where(c => c.ClinicId == clinicId).ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ClinicPriceListItem>> PricesAsync(int clinicId, CancellationToken cancellationToken) =>
        await db.ClinicPriceListItems.Include(i => i.CoveredInclusions).Where(i => i.ClinicId == clinicId).ToListAsync(cancellationToken);

    public async Task<PricedPackage?> PackageAsync(int packageId, CancellationToken cancellationToken) =>
        await db.MedicalPackages.AsNoTracking()
            .AsSplitQuery()
            .Include(p => p.ServiceTypes)
            .Include(p => p.Inclusions)
            .SingleOrDefaultAsync(p => p.Id == packageId && p.IsActive, cancellationToken) is { } package
            ? new PricedPackage(package.Id, [.. package.ServiceTypes.Select(s => s.ServiceTypeId)], [.. package.Inclusions.Select(i => i.Id)])
            : null;

    public void Add(Clinic clinic) => db.Clinics.Add(clinic);

    public void Add(ClinicContact contact) => db.ClinicContacts.Add(contact);

    public void Add(ClinicContract contract) => db.ClinicContracts.Add(contract);

    public void Add(ClinicPriceListItem item) => db.ClinicPriceListItems.Add(item);

    public void Add(ClinicStatusChange change) => db.ClinicStatusChanges.Add(change);

    /// <summary>
    /// Deleted at once, in this transaction, with what it covers. An item has one open version at a time (a partial index,
    /// which EF doesn't order its commands by), so the version before may only run on after this one is gone.
    /// </summary>
    public async Task RemoveAsync(ClinicPriceListItem item, CancellationToken cancellationToken)
    {
        var waiting = db.ChangeTracker.Entries<ClinicPriceListItem>()
            .Where(e => e.State == EntityState.Modified)
            .Select(e => (End: e.Property(i => i.EffectiveTo), Value: e.Entity.EffectiveTo))
            .ToList();
        waiting.ForEach(w => w.End.CurrentValue = w.End.OriginalValue);
        db.RemoveRange(item.CoveredInclusions);
        db.ClinicPriceListItems.Remove(item);
        await db.SaveChangesAsync(cancellationToken);
        waiting.ForEach(w => w.End.CurrentValue = w.Value);
    }

    public async Task NotifyAsync(IReadOnlyCollection<int> requestIds, int byUserId, CancellationToken cancellationToken)
    {
        // The requester as the other notices know them (OutboxDispatchStore).
        var told = await (
                from r in db.MedicalRequests.AsNoTracking()
                where requestIds.Contains(r.Id)
                join u in db.Users.AsNoTracking() on r.SubmittedBy ?? r.CreatedBy equals u.Id
                where u.IsActive && u.Id != byUserId
                select new { RequestId = r.Id, UserId = u.Id })
            .ToListAsync(cancellationToken);
        db.InAppNotifications.AddRange(told.Select(t => new InAppNotification
        {
            ClientId = clientId, UserId = t.UserId, Kind = NotificationKind.AppointmentAffected, MedicalRequestId = t.RequestId,
        }));
    }

    public async Task<ClinicChangeView> CommitAsync(Clinic clinic, Func<int?> subjectId, (Guid Key, string Fingerprint)? key, CancellationToken cancellationToken)
    {
        if (db.Entry(clinic).State != EntityState.Added)
        {
            // Saves the row even when only something inside the clinic changed: that is what gives it a new version.
            db.Entry(clinic).Property(c => c.ModifiedAt).IsModified = true;
        }

        await db.SaveChangesAsync(cancellationToken);
        var view = new ClinicChangeView(clinic.Id, subjectId(), clinic.Version);
        if (key is var (id, fingerprint))
        {
            db.ClinicChangeKeys.Add(new ClinicChangeKey { ClientId = clientId, Key = id, Fingerprint = fingerprint, ClinicId = view.ClinicId, SubjectId = view.Id });
            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return view;
    }

    /// <summary>What a refused change left tracked must not be saved by anything else.</summary>
    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        db.ChangeTracker.Clear();
    }
}
