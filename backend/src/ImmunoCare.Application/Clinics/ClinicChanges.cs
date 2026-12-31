using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Clinics;

// Changing clinics (docs/architecture/clinic-management.md, sections 3 and 6). Every change sends the version of the clinic
// it was made on, whatever part it changes: hours, contacts, prices and contracts belong to the clinic.

/// <param name="Day"><c>monday</c> … <c>sunday</c>.</param>
/// <param name="OpensAt">HH:mm on the clinic's clock.</param>
public sealed record ClinicPeriodInput(string? Day, string? OpensAt, string? ClosesAt);

/// <summary>A new clinic. It starts active and not accredited, so nobody books it before it is ready.</summary>
/// <param name="SlotLengthMinutes">30 when left out.</param>
/// <param name="CapacityPerSlot">4 when left out.</param>
public sealed record NewClinicInput(
    string? Name = null,
    string? City = null,
    string? Address = null,
    string? Phone = null,
    string? Email = null,
    string? TimeZoneId = null,
    IReadOnlyList<int>? ServiceTypeIds = null,
    IReadOnlyList<ClinicPeriodInput>? Hours = null,
    int? SlotLengthMinutes = null,
    int? CapacityPerSlot = null);

/// <summary>All the details: one that is left out is emptied.</summary>
public sealed record ClinicDetailsInput(
    string? Name = null, string? City = null, string? Address = null, string? Phone = null, string? Email = null, string? TimeZoneId = null, uint? Version = null);

/// <param name="Reason">Always needed.</param>
public sealed record ClinicStatusInput(bool? Active = null, bool? Accredited = null, string? Reason = null, uint? Version = null);

/// <param name="ExpiresOn">The last day it is valid.</param>
public sealed record ClinicAccreditationInput(string? Code = null, string? Name = null, string? Number = null, DateOnly? ExpiresOn = null);

/// <param name="Accreditations">The whole list.</param>
public sealed record ClinicAccreditationsInput(IReadOnlyList<ClinicAccreditationInput>? Accreditations = null, uint? Version = null);

/// <param name="ServiceTypeIds">The whole list.</param>
/// <param name="AffectedAppointments">How many affected appointments the user has agreed to.</param>
public sealed record ClinicServicesInput(IReadOnlyList<int>? ServiceTypeIds = null, int? AffectedAppointments = null, uint? Version = null);

/// <param name="Hours">The whole week; a day without a period is closed.</param>
/// <param name="AffectedAppointments">How many affected appointments the user has agreed to.</param>
public sealed record ClinicWeekInput(
    IReadOnlyList<ClinicPeriodInput>? Hours = null, int? SlotLengthMinutes = null, int? CapacityPerSlot = null, int? AffectedAppointments = null, uint? Version = null);

/// <param name="To">The last day; the first one when left out.</param>
/// <param name="AffectedAppointments">How many affected appointments the user has agreed to.</param>
public sealed record ClinicClosureInput(DateOnly? From = null, DateOnly? To = null, string? Reason = null, int? AffectedAppointments = null, uint? Version = null);

/// <summary>All of the contact's details: one that is left out is emptied.</summary>
/// <param name="IsActive">Needed when changing one; a new contact is active.</param>
public sealed record ClinicPersonInput(
    string? Name = null, string? Title = null, string? Email = null, string? Phone = null, bool? IsActive = null, uint? Version = null);

/// <param name="Kind"><c>bundle</c> or <c>inclusion</c>.</param>
/// <param name="InclusionIds">What it covers: two or more for a bundle, one for a single price.</param>
/// <param name="Price">As text, e.g. <c>1250.50</c>.</param>
public sealed record NewClinicPriceInput(
    string? ItemCode = null,
    string? ItemName = null,
    string? Kind = null,
    int? PackageId = null,
    IReadOnlyList<int>? InclusionIds = null,
    string? Price = null,
    DateOnly? From = null,
    uint? Version = null);

public sealed record ClinicPriceVersionInput(string? Price = null, DateOnly? From = null, uint? Version = null);

/// <param name="From">The first day the item isn't offered.</param>
public sealed record ClinicPriceEndInput(DateOnly? From = null, uint? Version = null);

public sealed record ClinicVersionInput(uint? Version = null);

public sealed record NewClinicContractInput(string? Reference = null, DateOnly? StartsOn = null, DateOnly? EndsOn = null, string? Notes = null, uint? Version = null);

/// <param name="EndedOn">Its new last day. Not needed for a contract that hasn't begun: it is called off.</param>
public sealed record ClinicContractEndInput(DateOnly? EndedOn = null, string? Reason = null, uint? Version = null);

/// <summary>A change to look at before making it: any of the parts, at least one.</summary>
public sealed record ClinicImpactInput(
    ClinicWeekInput? Schedule = null, IReadOnlyList<int>? ServiceTypeIds = null, ClinicClosureInput? Closure = null, ClinicStatusInput? Status = null);

/// <param name="Affected">Appointments that fit today and wouldn't any more: the number to send back when saving.</param>
/// <param name="Items">The first of those the viewer may open, with why they wouldn't fit.</param>
/// <param name="Hidden">How many the viewer may not open.</param>
/// <param name="OverbookedSlots">Slots that would hold more people than the new capacity.</param>
/// <param name="OpenRequests">Requests that aren't finished and keep the clinic; only with a change of status.</param>
public sealed record ClinicImpactView(int Affected, IReadOnlyList<ClinicAppointmentView> Items, int Hidden, int OverbookedSlots, int? OpenRequests);

/// <param name="Id">What was added or changed inside the clinic; null for the clinic itself and for closures.</param>
/// <param name="Version">The clinic's version now, for the next change.</param>
public sealed record ClinicChangeView(int ClinicId, int? Id, uint Version);

/// <summary>The <c>code</c> of a 409.</summary>
public static class ClinicChangeCodes
{
    public const string StaleVersion = "stale-version";
    public const string NameTaken = "name-taken";
    public const string AppointmentsAffected = "appointments-affected";
    public const string HasAppointments = "has-appointments";
    public const string PriceOverlap = "price-overlap";
    public const string PriceStarted = "price-started";
    public const string ContractOverlap = "contract-overlap";
    public const string ContractOver = "contract-over";
    public const string KeyReused = "idempotency-key-reused";
}

public enum ClinicChangeOutcome
{
    Done,

    /// <summary>The same key was used for the same change before: that answer again.</summary>
    Replayed,
    Invalid,
    NotFound,
    Conflict,
}

/// <param name="Count">Of appointments, for <c>appointments-affected</c> and <c>has-appointments</c>.</param>
public sealed record ClinicChangeResult(
    ClinicChangeOutcome Outcome, ClinicChangeView? View = null, IReadOnlyDictionary<string, string[]>? Errors = null, string? Code = null, int? Count = null)
{
    public static readonly ClinicChangeResult NotFound = new(ClinicChangeOutcome.NotFound);

    public static ClinicChangeResult Conflict(string code, int? count = null) => new(ClinicChangeOutcome.Conflict, Code: code, Count: count);

    public static ClinicChangeResult Invalid(FieldErrors errors) => new(ClinicChangeOutcome.Invalid, Errors: errors.ToDictionary());
}

/// <summary>A clinic held for one change, with its lists.</summary>
public sealed record LockedClinic(Clinic Clinic, ClinicFacts Facts);

/// <summary>
/// One change in one transaction. What it returns is tracked: changing it and committing saves it. Changes of one clinic
/// wait for each other, so what was checked still holds when it is saved.
/// </summary>
public interface IClinicChangeSession : IAsyncDisposable
{
    int ClientId { get; }

    /// <summary>Waits for another command with this key, then finds what it did.</summary>
    Task<ClinicChangeKey?> ByKeyAsync(Guid key, CancellationToken cancellationToken);

    /// <summary>Case ignored. Holds the company's clinic names until the end, so two people can't take one together.</summary>
    Task<bool> NameTakenAsync(string name, int? exceptClinicId, CancellationToken cancellationToken);

    /// <summary>Null for a clinic the company doesn't have.</summary>
    Task<LockedClinic?> LockAsync(int clinicId, CancellationToken cancellationToken);

    /// <summary>The appointments of requests that hold a slot, on this day and later.</summary>
    Task<IReadOnlyList<ClinicAppointment>> AppointmentsAsync(int clinicId, DateOnly from, CancellationToken cancellationToken);

    /// <summary>The company's service types that can be offered.</summary>
    Task<IReadOnlySet<int>> ActiveServiceTypesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<ClinicContact>> ContactsAsync(int clinicId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ClinicContract>> ContractsAsync(int clinicId, CancellationToken cancellationToken);

    /// <summary>Every version of every item.</summary>
    Task<IReadOnlyList<ClinicPriceListItem>> PricesAsync(int clinicId, CancellationToken cancellationToken);

    /// <summary>An active package; null otherwise.</summary>
    Task<PricedPackage?> PackageAsync(int packageId, CancellationToken cancellationToken);

    void Add(Clinic clinic);

    void Add(ClinicContact contact);

    void Add(ClinicContract contract);

    void Add(ClinicPriceListItem item);

    void Add(ClinicStatusChange change);

    Task RemoveAsync(ClinicPriceListItem item, CancellationToken cancellationToken);

    /// <summary>Tells each request's requester, unless it is <paramref name="byUserId"/>, that its appointment no longer fits.</summary>
    Task NotifyAsync(IReadOnlyCollection<int> requestIds, int byUserId, CancellationToken cancellationToken);

    /// <summary>Saves everything; the clinic gets a new version even when only something inside it changed.</summary>
    /// <param name="subjectId">Read after saving, when a new row has its id.</param>
    /// <param name="key">Remembered with what was done; null for a change without a key.</param>
    Task<ClinicChangeView> CommitAsync(Clinic clinic, Func<int?> subjectId, (Guid Key, string Fingerprint)? key, CancellationToken cancellationToken);
}

public interface IClinicChangeStore
{
    Task<IClinicChangeSession> BeginAsync(CancellationToken cancellationToken);
}

/// <summary>The caller checks <c>clinics.manage</c>, and <c>medical-requests.view-cost</c> for prices.</summary>
public interface IClinicChanges
{
    Task<ClinicChangeResult> CreateAsync(NewClinicInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ClinicChangeResult> SetDetailsAsync(int clinicId, ClinicDetailsInput input, CancellationToken cancellationToken);

    Task<ClinicChangeResult> SetStatusAsync(int clinicId, ClinicStatusInput input, CancellationToken cancellationToken);

    Task<ClinicChangeResult> SetAccreditationsAsync(int clinicId, ClinicAccreditationsInput input, CancellationToken cancellationToken);

    Task<ClinicChangeResult> SetServicesAsync(int clinicId, ClinicServicesInput input, CancellationToken cancellationToken);

    Task<ClinicChangeResult> SetScheduleAsync(int clinicId, ClinicWeekInput input, CancellationToken cancellationToken);

    Task<ClinicChangeResult> AddClosureAsync(int clinicId, ClinicClosureInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ClinicChangeResult> RemoveClosureAsync(int clinicId, int closureId, uint? version, CancellationToken cancellationToken);

    Task<ClinicChangeResult> AddContactAsync(int clinicId, ClinicPersonInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ClinicChangeResult> SetContactAsync(int clinicId, int contactId, ClinicPersonInput input, CancellationToken cancellationToken);

    Task<ClinicChangeResult> AddPriceAsync(int clinicId, NewClinicPriceInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <param name="itemId">Any version of the item.</param>
    Task<ClinicChangeResult> ChangePriceAsync(int clinicId, int itemId, ClinicPriceVersionInput input, string? idempotencyKey, CancellationToken cancellationToken);

    /// <param name="itemId">Any version of the item.</param>
    Task<ClinicChangeResult> EndPriceAsync(int clinicId, int itemId, ClinicPriceEndInput input, CancellationToken cancellationToken);

    /// <summary>Takes back the version that hasn't started.</summary>
    /// <param name="itemId">Any version of the item.</param>
    Task<ClinicChangeResult> WithdrawPriceAsync(int clinicId, int itemId, uint? version, CancellationToken cancellationToken);

    Task<ClinicChangeResult> AddContractAsync(int clinicId, NewClinicContractInput input, string? idempotencyKey, CancellationToken cancellationToken);

    Task<ClinicChangeResult> EndContractAsync(int clinicId, int contractId, ClinicContractEndInput input, CancellationToken cancellationToken);
}
