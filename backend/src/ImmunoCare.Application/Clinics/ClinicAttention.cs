using ImmunoCare.Domain.Clinics;

namespace ImmunoCare.Application.Clinics;

// What a clinic is shown as and what needs somebody's attention (docs/architecture/clinic-management.md, sections 3.1
// and 3.2). All pure; the clock is passed in as the client's date.

/// <summary>Two switches decide it, never a date.</summary>
public enum ClinicStatus
{
    /// <summary>Active and accredited: the only clinics new requests are offered.</summary>
    Active,
    NotAccredited,
    Inactive,
}

public static class ClinicStatuses
{
    public static ClinicStatus Of(bool isActive, bool isAccredited) => (isActive, isAccredited) switch
    {
        (false, _) => ClinicStatus.Inactive,
        (true, false) => ClinicStatus.NotAccredited,
        _ => ClinicStatus.Active,
    };

    /// <summary>The API's name.</summary>
    public static string Name(ClinicStatus status) => status switch
    {
        ClinicStatus.Active => "active",
        ClinicStatus.NotAccredited => "not-accredited",
        _ => "inactive",
    };
}

/// <summary>The codes, most urgent first. None of them blocks anything.</summary>
public static class ClinicAttentionCodes
{
    public const string AppointmentsAffected = "appointments-affected";
    public const string NoServices = "no-services";
    public const string NoHours = "no-hours";
    public const string AccreditationExpired = "accreditation-expired";
    public const string ContractExpired = "contract-expired";
    public const string NoContract = "no-contract";
    public const string NoPrices = "no-prices";
    public const string AccreditationExpiring = "accreditation-expiring";
    public const string ContractExpiring = "contract-expiring";

    public static readonly IReadOnlyList<string> All =
    [
        AppointmentsAffected, NoServices, NoHours, AccreditationExpired, ContractExpired, NoContract, NoPrices, AccreditationExpiring, ContractExpiring,
    ];
}

/// <summary>What <see cref="ClinicAttention"/> looks at.</summary>
/// <param name="AccreditationExpiries">The known last days; an accreditation without one says nothing.</param>
/// <param name="HasUnpricedPackage"><see cref="ClinicPriceRules.HasUnpricedPackage"/>; null when the viewer may not see prices.</param>
/// <param name="AffectedAppointments">Upcoming ones that don't fit the calendar (<see cref="ClinicImpact"/>).</param>
public sealed record ClinicAttentionFacts(
    ClinicStatus Status,
    bool HasServices,
    bool HasHours,
    IReadOnlyCollection<DateOnly> AccreditationExpiries,
    IReadOnlyCollection<ClinicContract> Contracts,
    bool? HasUnpricedPackage,
    int AffectedAppointments);

public static class ClinicAttention
{
    /// <summary>How long before a last day it is mentioned, as on the other pages.</summary>
    public const int WarningDays = 60;

    /// <summary>
    /// In the order of <see cref="ClinicAttentionCodes.All"/>. An inactive clinic is only mentioned for appointments it
    /// still has: nobody needs to complete or renew it.
    /// </summary>
    public static IReadOnlyList<string> Of(ClinicAttentionFacts facts, DateOnly today)
    {
        var codes = new HashSet<string>(StringComparer.Ordinal);
        void Add(bool applies, string code)
        {
            if (applies)
            {
                codes.Add(code);
            }
        }

        Add(facts.AffectedAppointments > 0, ClinicAttentionCodes.AppointmentsAffected);
        if (facts.Status != ClinicStatus.Inactive)
        {
            Add(!facts.HasServices, ClinicAttentionCodes.NoServices);
            Add(!facts.HasHours, ClinicAttentionCodes.NoHours);
            Add(facts.HasUnpricedPackage == true, ClinicAttentionCodes.NoPrices);
            Add(facts.AccreditationExpiries.Any(day => day < today), ClinicAttentionCodes.AccreditationExpired);
            Add(facts.AccreditationExpiries.Any(day => day >= today && IsSoon(day, today)), ClinicAttentionCodes.AccreditationExpiring);
            if (ContractCode(facts.Contracts, today) is { } contract)
            {
                codes.Add(contract);
            }
        }

        return ClinicAttentionCodes.All.Where(codes.Contains).ToList();
    }

    /// <summary>Within the warning time; the last day itself still counts as valid.</summary>
    public static bool IsSoon(DateOnly lastDay, DateOnly today) => lastDay <= today.AddDays(WarningDays);

    /// <summary>
    /// A contract that ends soon isn't mentioned when the next one follows without a gap. A contract called off before it
    /// began never counted.
    /// </summary>
    private static string? ContractCode(IReadOnlyCollection<ClinicContract> contracts, DateOnly today)
    {
        var real = contracts.Where(c => !c.NeverBegan).ToList();
        if (real.FirstOrDefault(c => c.IsInForceOn(today)) is not { } current)
        {
            return real.Any(c => c.LastDay < today) ? ClinicAttentionCodes.ContractExpired : ClinicAttentionCodes.NoContract;
        }

        var last = current.LastDay;
        while (real.FirstOrDefault(c => c.StartsOn == last.AddDays(1)) is { } next)
        {
            last = next.LastDay;
        }

        return IsSoon(last, today) ? ClinicAttentionCodes.ContractExpiring : null;
    }
}
