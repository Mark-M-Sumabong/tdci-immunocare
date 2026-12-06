using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ImmunoCare.Infrastructure.MedicalRequests;

/// <summary>
/// The clinics Step 3 offers (section 12.9): only active, accredited clinics of the current client (DbContext filters).
/// A clinic that isn't offered is reported as not found.
/// </summary>
internal sealed class ClinicLookups(ImmunoCareDbContext db) : IClinicLookups
{
    private static readonly ClinicFilterOptions NoFilters = new([], []);

    public async Task<ClinicPage> ListAsync(ClinicQuery query, CancellationToken cancellationToken)
    {
        var serviceTypeIds = query.ServiceTypeIds.ToList();
        if (query.PackageId is { } packageId)
        {
            var packageTypes = await db.MedicalPackages.AsNoTracking()
                .Where(p => p.Id == packageId)
                .Select(p => p.ServiceTypes.Select(s => s.ServiceTypeId).ToList())
                .SingleOrDefaultAsync(cancellationToken);
            if (packageTypes is null)
            {
                // Not a package of this client: nothing can deliver it.
                return new ClinicPage([], query.Page, query.PageSize, false, NoFilters);
            }

            serviceTypeIds.AddRange(packageTypes);
        }

        var eligible = ClinicQueries.Offering(db, serviceTypeIds.Distinct().ToList()).AsNoTracking();
        // One tag per code; clinics may name the same accreditation differently, the first name (ordinal) is shown.
        var tags = await db.ClinicAccreditations.AsNoTracking()
            .Where(a => eligible.Any(c => c.Id == a.ClinicId))
            .Select(a => new { a.Code, a.Name })
            .Distinct()
            .ToListAsync(cancellationToken);
        var filters = new ClinicFilterOptions(
            await eligible.Select(c => c.City).Distinct().OrderBy(c => c).ToListAsync(cancellationToken),
            tags.GroupBy(t => t.Code)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .Select(g => new ClinicTag(g.Key, g.Select(t => t.Name).Min(StringComparer.Ordinal)!))
                .ToList());

        var clinics = eligible;
        if (query.City is { } city)
        {
            clinics = clinics.Where(c => c.City == city);
        }

        if (query.Accreditation is { } code)
        {
            clinics = clinics.Where(c => c.Accreditations.Any(a => a.Code == code));
        }

        if (query.Search is { } text)
        {
            var pattern = LikePattern.Contains(text);
            clinics = clinics.Where(c => EF.Functions.ILike(c.Name, pattern, LikePattern.Escape)
                || EF.Functions.ILike(c.City, pattern, LikePattern.Escape)
                || c.Accreditations.Any(a => EF.Functions.ILike(a.Code, pattern, LikePattern.Escape)
                                             || EF.Functions.ILike(a.Name, pattern, LikePattern.Escape)));
        }

        // One row more than the page tells whether another page exists, without counting.
        var ids = await clinics
            .OrderBy(c => c.Name).ThenBy(c => c.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize + 1)
            .Select(c => c.Id)
            .ToListAsync(cancellationToken);
        var hasMore = ids.Count > query.PageSize;
        var pageIds = ids.Take(query.PageSize).ToList();

        var cards = await CardsAsync(pageIds, cancellationToken);
        return new ClinicPage(pageIds.Select(id => cards[id]).ToList(), query.Page, query.PageSize, hasMore, filters);
    }

    public async Task<ClinicDetails?> GetAsync(int clinicId, CancellationToken cancellationToken)
    {
        var clinic = await ClinicQueries.Offered(db).AsNoTracking()
            .AsSplitQuery()
            .Include(c => c.Accreditations)
            .Include(c => c.OperatingHours)
            .SingleOrDefaultAsync(c => c.Id == clinicId, cancellationToken);
        if (clinic is null)
        {
            return null;
        }

        var services = await ServicesAsync([clinic.Id], cancellationToken);
        return new ClinicDetails(
            clinic.Id,
            clinic.Name,
            clinic.City,
            clinic.Address,
            clinic.Phone,
            clinic.Email,
            clinic.IsAccredited,
            clinic.IsActive,
            clinic.TimeZoneId,
            clinic.SlotLengthMinutes,
            Tags(clinic.Accreditations),
            services.GetValueOrDefault(clinic.Id, []),
            clinic.OperatingHours
                .OrderBy(h => h.DayOfWeek).ThenBy(h => h.OpensAt)
                .Select(h => new OpeningHoursView(
                    (int)h.DayOfWeek, ClinicScheduleFormats.FormatTime(h.OpensAt), ClinicScheduleFormats.FormatTime(h.ClosesAt)))
                .ToList());
    }

    /// <summary>The cards of the clinics, by id.</summary>
    private async Task<Dictionary<int, ClinicOption>> CardsAsync(IReadOnlyList<int> clinicIds, CancellationToken cancellationToken)
    {
        if (clinicIds.Count == 0)
        {
            return [];
        }

        var clinics = await db.Clinics.AsNoTracking()
            .Include(c => c.Accreditations)
            .Where(c => clinicIds.Contains(c.Id))
            .ToListAsync(cancellationToken);
        var services = await ServicesAsync(clinicIds, cancellationToken);
        return clinics.ToDictionary(
            c => c.Id,
            c => new ClinicOption(c.Id, c.Name, c.City, c.IsAccredited, Tags(c.Accreditations), services.GetValueOrDefault(c.Id, [])));
    }

    /// <summary>The active service types each clinic offers, by sort order.</summary>
    private async Task<Dictionary<int, IReadOnlyList<ClinicServiceView>>> ServicesAsync(
        IReadOnlyList<int> clinicIds, CancellationToken cancellationToken)
    {
        var rows = await (
                from s in db.ClinicServiceTypes.AsNoTracking()
                where clinicIds.Contains(s.ClinicId)
                join t in db.MedicalServiceTypes on s.ServiceTypeId equals t.Id
                where t.IsActive
                orderby t.SortOrder, t.Name
                select new { s.ClinicId, t.Id, t.Code, t.Name })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.ClinicId)
            .ToDictionary(g => g.Key, g => (IReadOnlyList<ClinicServiceView>)g.Select(r => new ClinicServiceView(r.Id, r.Code, r.Name)).ToList());
    }

    private static List<ClinicTag> Tags(IEnumerable<Domain.Clinics.ClinicAccreditation> accreditations) =>
        accreditations.OrderBy(a => a.Code, StringComparer.Ordinal).Select(a => new ClinicTag(a.Code, a.Name)).ToList();
}
