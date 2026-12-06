namespace ImmunoCare.Application.MedicalRequests;

/// <summary>An accreditation tag, e.g. DOH or MARINA.</summary>
public sealed record ClinicTag(string Code, string Name);

/// <summary>A service type a clinic offers, as its card shows it.</summary>
public sealed record ClinicServiceView(int Id, string Code, string Name);

/// <summary>
/// A card in "Select Accredited Clinic". No rating, review count or photo: there is no data for them
/// (TODO(clinic-metrics), TODO(clinic-media), section 12.6).
/// </summary>
public sealed record ClinicOption(
    int Id,
    string Name,
    string City,
    bool Accredited,
    IReadOnlyList<ClinicTag> Accreditations,
    IReadOnlyList<ClinicServiceView> ServiceTypes);

/// <summary>What the filter popover offers: the cities and accreditations of the eligible clinics.</summary>
public sealed record ClinicFilterOptions(IReadOnlyList<string> Cities, IReadOnlyList<ClinicTag> Accreditations);

/// <summary>One page of clinics (GET .../lookups/clinics). <see cref="HasMore"/> replaces a count query.</summary>
public sealed record ClinicPage(IReadOnlyList<ClinicOption> Items, int Page, int PageSize, bool HasMore, ClinicFilterOptions Filters);

/// <summary>One opening interval of a weekday (0 = Sunday … 6 = Saturday), <c>HH:mm</c> on the clinic's clock.</summary>
public sealed record OpeningHoursView(int DayOfWeek, string OpensAt, string ClosesAt);

/// <summary>The Clinic Details panel (GET .../lookups/clinics/{id}).</summary>
public sealed record ClinicDetails(
    int Id,
    string Name,
    string City,
    string? Address,
    string? Phone,
    string? Email,
    bool Accredited,
    bool Active,
    string TimeZoneId,
    int SlotLengthMinutes,
    IReadOnlyList<ClinicTag> Accreditations,
    IReadOnlyList<ClinicServiceView> ServiceTypes,
    IReadOnlyList<OpeningHoursView> Hours);

/// <summary>
/// A validated clinic list query (GET .../lookups/clinics?search=&amp;city=&amp;accreditation=&amp;serviceTypeIds=&amp;packageId=&amp;page=&amp;pageSize=).
/// </summary>
public sealed record ClinicQuery(
    string? Search,
    string? City,
    string? Accreditation,
    IReadOnlyList<int> ServiceTypeIds,
    int? PackageId,
    int Page,
    int PageSize)
{
    public const int DefaultPageSize = 10;
    public const int MaxPageSize = 50;
    public const int SearchMaxLength = 100;
    public const int FilterMaxLength = 100;

    /// <summary>Checks the query parameters; returns the query when they are valid, else null.</summary>
    public static ClinicQuery? Create(
        string? search,
        string? city,
        string? accreditation,
        IReadOnlyList<int>? serviceTypeIds,
        int? packageId,
        int? page,
        int? pageSize,
        FieldErrors errors)
    {
        var text = Domain.Medical.MedicalRequestText.Normalize(search);
        if (text?.Length > SearchMaxLength)
        {
            errors.Add(ClinicScheduleFields.Search, MedicalRequestDraftValidator.TooLong(SearchMaxLength));
        }

        var cityFilter = Domain.Medical.MedicalRequestText.Normalize(city);
        if (cityFilter?.Length > FilterMaxLength)
        {
            errors.Add(ClinicScheduleFields.City, MedicalRequestDraftValidator.TooLong(FilterMaxLength));
        }

        var accreditationFilter = Domain.Medical.MedicalRequestText.Normalize(accreditation);
        if (accreditationFilter?.Length > FilterMaxLength)
        {
            errors.Add(ClinicScheduleFields.Accreditation, MedicalRequestDraftValidator.TooLong(FilterMaxLength));
        }

        var ids = (serviceTypeIds ?? []).Distinct().ToList();
        if (ids.Any(id => id <= 0) || ids.Count > PackageQuery.MaxServiceTypes)
        {
            errors.Add(ClinicScheduleFields.ServiceTypeIds, ServiceCoverageValidator.ServiceUnavailable);
        }

        if (packageId is <= 0)
        {
            errors.Add(ClinicScheduleFields.PackageId, ServiceCoverageValidator.PackageUnavailable);
        }

        if (page is < 1)
        {
            errors.Add(ClinicScheduleFields.Page, "The page must be 1 or more.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors.Add(ClinicScheduleFields.PageSize, $"The page size must be between 1 and {MaxPageSize}.");
        }

        return errors.IsEmpty
            ? new ClinicQuery(text, cityFilter, accreditationFilter, ids, packageId, page ?? 1, pageSize ?? DefaultPageSize)
            : null;
    }
}

/// <summary>
/// The clinics Step 3 offers: only active, accredited clinics of the current client. Implemented in Infrastructure
/// (Module 2).
/// </summary>
public interface IClinicLookups
{
    /// <summary>
    /// Offered clinics that match the query and offer every selected service type (plus the package's), by name.
    /// <see cref="ClinicPage.Filters"/> lists the cities and accreditations of all clinics that offer the services.
    /// </summary>
    Task<ClinicPage> ListAsync(ClinicQuery query, CancellationToken cancellationToken);

    /// <summary>The clinic's details; null when it isn't offered in the client (404).</summary>
    Task<ClinicDetails?> GetAsync(int clinicId, CancellationToken cancellationToken);
}
