using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.Tracking;
using ImmunoCare.Domain.Medical;
using ImmunoCare.Infrastructure.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using ImmunoCare.Infrastructure.Tracking;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.Clinics;

/// <summary>
/// Clinic Management's reads (clinic-management.md, section 6). EF queries, so the client filter scopes every table to the
/// session's company. They only fetch: every rule is in the Application's <c>Clinics</c>.
/// </summary>
internal sealed class ClinicDirectoryStore(ImmunoCareDbContext db) : IClinicDirectoryStore
{
    public async Task<ClinicDirectoryData> LoadAsync(int? clinicId, DateOnly appointmentsFrom, DateOnly? pricesOn, CancellationToken cancellationToken)
    {
        var clinics = await db.Clinics.AsNoTracking()
            .AsSplitQuery()
            .Where(c => clinicId == null || c.Id == clinicId)
            .Include(c => c.ServiceTypes)
            .Include(c => c.OperatingHours)
            .Include(c => c.Closures)
            .Include(c => c.Accreditations)
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var contracts = (await db.ClinicContracts.AsNoTracking()
                .Where(c => clinicId == null || c.ClinicId == clinicId)
                .ToListAsync(cancellationToken))
            .ToLookup(c => c.ClinicId);
        var services = await db.MedicalServiceTypes.AsNoTracking()
            .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
            .Select(t => new NamedReference(t.Id, t.Name))
            .ToListAsync(cancellationToken);
        return new ClinicDirectoryData(
            [.. clinics.Select(c => new ClinicRow(
                ClinicQueries.ToFacts(c), c.Address, c.Phone, c.Email, c.Accreditations, [.. contracts[c.Id].OrderBy(k => k.StartsOn)]))],
            await AppointmentsAsync(db, clinicId, appointmentsFrom, cancellationToken),
            services,
            pricesOn is { } day ? await PricesOnAsync(clinicId, day, cancellationToken) : null);
    }

    public async Task<IReadOnlyList<NamedReference>> ActiveServicesAsync(CancellationToken cancellationToken) => await db.MedicalServiceTypes.AsNoTracking()
        .Where(t => t.IsActive)
        .OrderBy(t => t.SortOrder).ThenBy(t => t.Name)
        .Select(t => new NamedReference(t.Id, t.Name))
        .ToListAsync(cancellationToken);

    /// <summary>Every request of the company that holds a slot (<see cref="MedicalRequest.HoldsSlot"/>), whoever may open it.</summary>
    internal static async Task<ILookup<int, ClinicAppointment>> AppointmentsAsync(ImmunoCareDbContext db, int? clinicId, DateOnly from, CancellationToken cancellationToken)
    {
        if (from == DateOnly.MaxValue)
        {
            return Array.Empty<ClinicAppointment>().ToLookup(_ => 0);
        }

        var holding = Holding(db, clinicId, from);
        var services = (await (
                    from r in holding
                    join s in db.MedicalRequestServices.AsNoTracking() on r.Id equals s.MedicalRequestId
                    select new { s.MedicalRequestId, s.ServiceTypeId })
                .ToListAsync(cancellationToken))
            .ToLookup(s => s.MedicalRequestId, s => s.ServiceTypeId);
        return (await holding
                .Select(r => new { r.Id, ClinicId = r.ClinicId!.Value, r.Stage, Date = r.AppointmentDate!.Value, Time = r.AppointmentStartTime!.Value, Zone = r.AppointmentTimeZoneId! })
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.ClinicId, r => new ClinicAppointment(r.Id, r.Stage, r.Date, r.Time, r.Zone, [.. services[r.Id]]));
    }

    private static IQueryable<MedicalRequest> Holding(ImmunoCareDbContext db, int? clinicId, DateOnly from) => db.MedicalRequests.AsNoTracking()
        .Where(r => r.ClinicId != null && (clinicId == null || r.ClinicId == clinicId)
            && r.Stage != MedicalRequestStage.Draft && r.Stage != MedicalRequestStage.Rejected && r.Stage != MedicalRequestStage.Cancelled
            && r.AppointmentDate != null && r.AppointmentDate >= from && r.AppointmentStartTime != null && r.AppointmentTimeZoneId != null);

    private async Task<ClinicPriceFacts> PricesOnAsync(int? clinicId, DateOnly day, CancellationToken cancellationToken)
    {
        var packages = await db.MedicalPackages.AsNoTracking()
            .AsSplitQuery()
            .Where(p => p.IsActive)
            .Include(p => p.ServiceTypes)
            .Include(p => p.Inclusions)
            .OrderBy(p => p.SortOrder).ThenBy(p => p.Name)
            .ToListAsync(cancellationToken);
        var items = await db.ClinicPriceListItems.AsNoTracking()
            .Where(i => (clinicId == null || i.ClinicId == clinicId) && i.EffectiveFrom <= day && (i.EffectiveTo == null || i.EffectiveTo > day))
            .ToListAsync(cancellationToken);
        return new ClinicPriceFacts(
            [.. packages.Select(p => new PricedPackage(p.Id, [.. p.ServiceTypes.Select(s => s.ServiceTypeId)], [.. p.Inclusions.Select(i => i.Id)]))],
            items.ToLookup(i => i.ClinicId));
    }

    public async Task<ClinicExtras?> ExtrasAsync(int clinicId, DateOnly closuresFrom, DateOnly? closuresTo, CancellationToken cancellationToken)
    {
        if (await db.Clinics.AsNoTracking().Where(c => c.Id == clinicId).Select(c => (uint?)c.Version).SingleOrDefaultAsync(cancellationToken) is not { } version)
        {
            return null;
        }

        var contacts = await db.ClinicContacts.AsNoTracking()
            .Where(c => c.ClinicId == clinicId)
            .OrderByDescending(c => c.IsActive).ThenBy(c => c.Name).ThenBy(c => c.Id)
            .ToListAsync(cancellationToken);
        var closures = await db.ClinicClosures.AsNoTracking()
            .Where(c => c.ClinicId == clinicId && c.Date >= closuresFrom && (closuresTo == null || c.Date <= closuresTo))
            .OrderBy(c => c.Date)
            .ToListAsync(cancellationToken);
        var changes = await db.ClinicStatusChanges.AsNoTracking()
            .Where(c => c.ClinicId == clinicId)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Select(c => new { Change = c, By = db.Users.Where(u => u.Id == c.CreatedBy).Select(u => u.DisplayName).FirstOrDefault() })
            .ToListAsync(cancellationToken);
        return new ClinicExtras(version, contacts, closures, [.. changes.Select(c => new ClinicStatusChangeView(
            c.Change.CreatedAt,
            c.By,
            ClinicStatuses.Name(ClinicStatuses.Of(c.Change.WasActive, c.Change.WasAccredited)),
            ClinicStatuses.Name(ClinicStatuses.Of(c.Change.IsActive, c.Change.IsAccredited)),
            c.Change.Reason))]);
    }

    public async Task<IReadOnlyDictionary<int, ClinicAppointmentRequest>> OpenableAsync(
        int clinicId, DateOnly firstDay, RequestScopeViewer viewer, CancellationToken cancellationToken) =>
        await (
                from r in await RequestScopeReads.InAsync(db, RequestScope.Accessible, viewer, cancellationToken)
                where r.ClinicId == clinicId && r.AppointmentDate >= firstDay
                join c in db.CrewMembers on r.CrewMemberId equals c.Id
                select new { r.Id, Number = r.SubmissionNumber ?? r.RequestNumber, CrewId = c.Id, c.EmployeeNumber, c.FamilyName, c.GivenName })
            .ToDictionaryAsync(r => r.Id, r => new ClinicAppointmentRequest(r.Number, r.CrewId, r.EmployeeNumber, r.FamilyName, r.GivenName), cancellationToken);

    public Task<int> OpenRequestsAsync(int clinicId, CancellationToken cancellationToken) => db.MedicalRequests.AsNoTracking()
        .CountAsync(
            r => r.ClinicId == clinicId && r.Stage != MedicalRequestStage.Draft && r.Stage != MedicalRequestStage.Rejected
                && r.Stage != MedicalRequestStage.Cancelled && r.Stage != MedicalRequestStage.Completed,
            cancellationToken);

    public async Task<ClinicPriceList> PricesAsync(int clinicId, CancellationToken cancellationToken) => new(
        await db.ClinicPriceListItems.AsNoTracking().Include(i => i.CoveredInclusions).Where(i => i.ClinicId == clinicId).ToListAsync(cancellationToken),
        await db.MedicalPackages.AsNoTracking().Include(p => p.Inclusions).ToListAsync(cancellationToken));
}
