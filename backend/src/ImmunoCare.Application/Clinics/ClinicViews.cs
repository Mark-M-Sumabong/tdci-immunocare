using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Clinics;

// What /api/clinics answers (docs/architecture/clinic-management.md, sections 5 and 6). Nothing here is health data. Prices
// have an answer of their own, and without view-cost no other answer tells that a clinic has or lacks any.

/// <param name="Status"><c>valid</c>, <c>expiring</c> or <c>expired</c>; null without a last day.</param>
public sealed record ClinicAccreditationView(string Code, string Name, string? Number, DateOnly? ExpiresOn, string? Status);

/// <param name="Status"><c>active</c>, <c>not-accredited</c> or <c>inactive</c>.</param>
/// <param name="NextOpenDay">The first day with an open slot; null when there is none, or new requests aren't offered the clinic.</param>
/// <param name="Booked">Appointments in the next 30 days.</param>
/// <param name="BookedPercent">Of what those days can take; null when the clinic isn't offered or has no slots.</param>
/// <param name="ContractUntil">The last day of the contract in force.</param>
/// <param name="Attention">Codes, most urgent first.</param>
public sealed record ClinicListItemView(
    int Id,
    string Name,
    string City,
    string Status,
    IReadOnlyList<NamedReference> Services,
    IReadOnlyList<ClinicAccreditationView> Accreditations,
    DateOnly? NextOpenDay,
    int Booked,
    decimal? BookedPercent,
    DateOnly? ContractUntil,
    IReadOnlyList<string> Attention);

public sealed record ClinicListView(IReadOnlyList<ClinicListItemView> Items, int Total, int Page, int PageSize);

/// <param name="Booked">Appointments in the next 30 days, at <paramref name="BookedClinics"/> clinics.</param>
public sealed record ClinicTilesView(
    int Total, int Active, int Booked, int BookedClinics, decimal? BookedPercent, int NeedsAttention, int ContractsExpiring);

/// <param name="Services">Those a clinic offers.</param>
/// <param name="Attention">The codes this viewer can get.</param>
/// <param name="AddableServices">Every service a clinic can be given.</param>
public sealed record ClinicFilterOptionsView(
    IReadOnlyList<string> Cities,
    IReadOnlyList<NamedReference> Services,
    IReadOnlyList<ClinicTag> Accreditations,
    IReadOnlyList<string> Attention,
    IReadOnlyList<NamedReference> AddableServices);

/// <param name="Day"><c>monday</c> … <c>sunday</c>.</param>
/// <param name="OpensAt">HH:mm on the clinic's clock.</param>
public sealed record ClinicHoursView(string Day, string OpensAt, string ClosesAt);

public sealed record ClinicClosureView(int Id, DateOnly Date, string? Reason);

public sealed record ClinicPersonView(int Id, string Name, string? Title, string? Email, string? Phone, bool IsActive);

/// <param name="By">Null when the user no longer exists or the system did it.</param>
public sealed record ClinicStatusChangeView(DateTimeOffset At, string? By, string From, string To, string Reason);

/// <param name="Version">Sent back with a change, so it never overwrites a newer one.</param>
/// <param name="Hours">By weekday from Monday, then by time.</param>
/// <param name="Closures">From today on.</param>
/// <param name="UpcomingAppointments">On requests whose examination hasn't started.</param>
/// <param name="AffectedAppointments">Those that don't fit the calendar.</param>
/// <param name="StatusChanges">Newest first.</param>
public sealed record ClinicDetailView(
    ClinicListItemView Clinic,
    uint Version,
    string? Address,
    string? Phone,
    string? Email,
    string TimeZoneId,
    DateOnly Today,
    int SlotLengthMinutes,
    int CapacityPerSlot,
    IReadOnlyList<ClinicHoursView> Hours,
    IReadOnlyList<ClinicClosureView> Closures,
    IReadOnlyList<ClinicPersonView> Contacts,
    int UpcomingAppointments,
    int AffectedAppointments,
    IReadOnlyList<ClinicStatusChangeView> StatusChanges);

/// <param name="Status"><c>available</c>, <c>full</c> or <c>past</c>, as in Create Medical Request.</param>
public sealed record ClinicSlotView(string StartTime, string Status, int Booked);

/// <param name="Status"><c>available</c>, <c>full</c>, <c>closed</c> or <c>past</c>, as in Create Medical Request.</param>
/// <param name="ClosureReason">Of a day closed by a closure, when one was given.</param>
/// <param name="Booked">Every appointment of the day, whether it fits a slot or not.</param>
/// <param name="Affected">Those still to come that don't fit.</param>
public sealed record ClinicDayView(
    DateOnly Date, string Status, bool IsClosure, string? ClosureReason, int Booked, int Capacity, int Affected, IReadOnlyList<ClinicSlotView> Slots);

/// <param name="Month"><c>2027-01</c>.</param>
/// <param name="Offered">Whether new requests are offered the clinic at all; its open slots only count then.</param>
public sealed record ClinicCalendarView(string Month, bool Offered, int CapacityPerSlot, IReadOnlyList<ClinicDayView> Days);

/// <param name="Problem">Why it doesn't fit: <c>closed</c>, <c>not-a-slot</c> or <c>service-not-offered</c>; null when it does.</param>
public sealed record ClinicAppointmentView(
    int RequestId,
    string RequestNumber,
    int CrewId,
    string EmployeeNumber,
    string Name,
    MedicalRequestStage Stage,
    DateOnly Date,
    string StartTime,
    string TimeZoneId,
    string? Problem);

/// <param name="Items">Only appointments of requests the viewer may open; those that don't fit come first.</param>
/// <param name="Total">How many the viewer may open, with the filter.</param>
/// <param name="Hidden">How many more there are, with the filter. Nothing else is told about them.</param>
public sealed record ClinicAppointmentsView(IReadOnlyList<ClinicAppointmentView> Items, int Total, int Hidden, int Page, int PageSize);

/// <param name="Price">Two decimals as text, like every amount.</param>
/// <param name="LastDay">The last day it applies; null while it is open.</param>
/// <param name="Status"><c>current</c>, <c>upcoming</c> or <c>past</c>.</param>
public sealed record ClinicPriceVersionView(int Id, int Version, string Price, string Currency, DateOnly From, DateOnly? LastDay, string Status);

/// <param name="Kind"><c>bundle</c> or <c>inclusion</c>.</param>
/// <param name="Status">Of the item: <c>current</c>, <c>upcoming</c> or <c>past</c>.</param>
/// <param name="Versions">Newest first.</param>
public sealed record ClinicPriceItemView(
    string Code, string Name, string Kind, NamedReference Package, IReadOnlyList<NamedReference> Covers, string Status, IReadOnlyList<ClinicPriceVersionView> Versions);

/// <param name="UnpricedPackages">What the clinic can deliver and has no price for today.</param>
/// <param name="Packages">Those a new price can be for, with what each includes.</param>
public sealed record ClinicPricesView(
    IReadOnlyList<ClinicPriceItemView> Items, IReadOnlyList<NamedReference> UnpricedPackages, IReadOnlyList<PriceablePackageView> Packages);

public sealed record PriceablePackageView(int Id, string Name, IReadOnlyList<NamedReference> Inclusions);

/// <param name="Status"><c>current</c>, <c>upcoming</c>, <c>past</c> or <c>called-off</c>.</param>
public sealed record ClinicContractView(
    int Id, string Reference, DateOnly StartsOn, DateOnly EndsOn, string? Notes, DateOnly? EndedOn, string? EndReason, string Status);

/// <param name="Items">Newest first.</param>
public sealed record ClinicContractsView(IReadOnlyList<ClinicContractView> Items);
