using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Clinics;

/// <summary>
/// A clinic or medical center in the client's list. The row is the client's own record of the clinic, so whether
/// the client has accredited it is a flag here (docs/architecture/medical-request-draft.md, section 12.2).
/// </summary>
public sealed class Clinic : AuditableEntity, IClientOwned
{
    public const int NameMaxLength = 150;
    public const int CityMaxLength = 100;
    public const int AddressMaxLength = 300;
    public const int PhoneMaxLength = 50;
    public const int EmailMaxLength = 254;
    public const int TimeZoneIdMaxLength = 64;
    public const int DefaultSlotLengthMinutes = 30;
    public const int MinSlotLengthMinutes = 10;
    public const int MaxSlotLengthMinutes = 240;
    public const int DefaultCapacityPerSlot = 4;
    public const int MinCapacityPerSlot = 1;
    public const int MaxCapacityPerSlot = 100;

    public int ClientId { get; set; }

    /// <summary>Unique within the client.</summary>
    public required string Name { get; set; }

    public required string City { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    public string? Email { get; set; }

    /// <summary>IANA time zone of the clinic's clock, e.g. "Asia/Manila"; the client's zone unless set otherwise.</summary>
    public string TimeZoneId { get; set; } = string.Empty;

    /// <summary>Length of one appointment slot, in minutes.</summary>
    public int SlotLengthMinutes { get; set; } = DefaultSlotLengthMinutes;

    /// <summary>How many crew members one slot can take.</summary>
    public int CapacityPerSlot { get; set; } = DefaultCapacityPerSlot;

    /// <summary>The client has accredited the clinic. Only accredited, active clinics are offered in Step 3.</summary>
    public bool IsAccredited { get; set; } = true;

    /// <summary>An inactive clinic is no longer offered; requests that already have it keep it.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// Changes with every save of this row, so an older version never overwrites a newer one (clinic-management.md,
    /// section 2). A change of its lists alone must touch the row too.
    /// </summary>
    public uint Version { get; set; }

    public List<ClinicAccreditation> Accreditations { get; set; } = [];

    public List<ClinicServiceType> ServiceTypes { get; set; } = [];

    public List<ClinicOperatingHours> OperatingHours { get; set; } = [];

    public List<ClinicClosure> Closures { get; set; } = [];

    /// <summary>
    /// Whether the clinic can deliver a selection of service types: it offers every one of them (a valid package's
    /// service types are always among the selected ones, so the package is covered too).
    /// </summary>
    public static bool OffersAll(IReadOnlyCollection<int> offeredServiceTypeIds, IReadOnlyCollection<int> selectedServiceTypeIds) =>
        selectedServiceTypeIds.Count > 0 && selectedServiceTypeIds.All(offeredServiceTypeIds.Contains);
}

/// <summary>An accreditation the clinic holds, e.g. DOH or MARINA: a tag on the card and a filter.</summary>
public sealed class ClinicAccreditation : AuditableEntity, IClientOwned
{
    public const int CodeMaxLength = 40;
    public const int NameMaxLength = 100;
    public const int NumberMaxLength = 60;

    public int ClientId { get; set; }

    public int ClinicId { get; set; }

    /// <summary>Unique within the clinic, e.g. "MARINA".</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    /// <summary>The accreditation's own number, when known.</summary>
    public string? Number { get; set; }

    /// <summary>The last day it is valid; null when it doesn't expire or isn't known. It warns and never blocks.</summary>
    public DateOnly? ExpiresOn { get; set; }
}

/// <summary>A medical service type (Step 2) the clinic can deliver.</summary>
public sealed class ClinicServiceType : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int ClinicId { get; set; }

    public int ServiceTypeId { get; set; }
}

/// <summary>
/// One opening interval on a weekday, in the clinic's local time. A day may have several (a lunch break is two
/// intervals); a weekday without any is closed.
/// </summary>
public sealed class ClinicOperatingHours : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    public int ClinicId { get; set; }

    public DayOfWeek DayOfWeek { get; set; }

    public TimeOnly OpensAt { get; set; }

    public TimeOnly ClosesAt { get; set; }
}

/// <summary>A day the clinic is closed although its hours say otherwise, e.g. a public holiday.</summary>
public sealed class ClinicClosure : AuditableEntity, IClientOwned
{
    public const int ReasonMaxLength = 100;

    public int ClientId { get; set; }

    public int ClinicId { get; set; }

    public DateOnly Date { get; set; }

    public string? Reason { get; set; }
}
