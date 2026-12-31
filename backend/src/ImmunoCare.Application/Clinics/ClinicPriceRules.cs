using System.Globalization;
using System.Text.RegularExpressions;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.Application.Clinics;

/// <summary>A package as prices need it.</summary>
/// <param name="ServiceTypeIds">What the clinic must offer to deliver it.</param>
public sealed record PricedPackage(int Id, IReadOnlyCollection<int> ServiceTypeIds, IReadOnlyCollection<int> InclusionIds);

/// <summary>What came of a change of a price list.</summary>
public enum PriceChange
{
    Done,

    /// <summary>The input is wrong; the errors say where.</summary>
    Invalid,

    /// <summary>409 <c>price-overlap</c>: another version or item already covers it then.</summary>
    Overlap,

    /// <summary>409 <c>price-started</c>: the version applies already, or has ended, so it can't be changed like this.</summary>
    Started,
}

/// <summary>
/// A clinic's price list (docs/architecture/clinic-management.md, section 3.4): a price is never edited. A change is a new
/// version from a date, one that hasn't started can be withdrawn, and an item can end. All versions of one item are
/// passed in; the caller holds the clinic's lock and saves.
/// </summary>
public static partial class ClinicPriceRules
{
    public const decimal MaxPrice = 9_999_999.99m;

    public const string EnterCode = "Enter a code with capital letters, digits and hyphens.";
    public const string EnterName = "Enter a name.";
    public const string UnknownPackage = "Choose a package from the list.";
    public const string UnknownInclusion = "Choose what it covers from the package's list.";
    public const string OneInclusion = "Choose one. A bundle covers two or more.";
    public const string BundleNeedsTwo = "Choose at least two. A single one is priced on its own.";
    public const string PastDate = "Choose today or a later date.";
    public const string EndsAlready = "It ends before that already. Choose an earlier date, or set a new price from its end.";
    public const string InvalidPrice = "Enter an amount from 0.00 to 9,999,999.99 with at most two decimals.";

    public static string NotAfter(DateOnly from) => $"Choose a date after {from.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}, when the current price began.";

    [GeneratedRegex("^[A-Z0-9]+(-[A-Z0-9]+)*$")]
    private static partial Regex Code();

    /// <summary>A new item, in its first version.</summary>
    /// <param name="existing">Every version of every item of the clinic.</param>
    public static PriceChange CheckNew(
        ClinicPriceListItem item, IReadOnlyCollection<ClinicPriceListItem> existing, PricedPackage? package, DateOnly today, FieldErrors errors)
    {
        if (string.IsNullOrEmpty(item.ItemCode) || item.ItemCode.Length > ClinicPriceListItem.CodeMaxLength || !Code().IsMatch(item.ItemCode))
        {
            errors.Add(ClinicFields.ItemCode, EnterCode);
        }

        if (string.IsNullOrWhiteSpace(item.ItemName) || item.ItemName.Length > ClinicPriceListItem.NameMaxLength)
        {
            errors.Add(ClinicFields.ItemName, EnterName);
        }

        if (package is null)
        {
            errors.Add(ClinicFields.PackageId, UnknownPackage);
        }
        else
        {
            var covered = Covered(item);
            if (item.Kind == PriceListItemKind.Bundle ? covered.Count < 2 : covered.Count != 1)
            {
                errors.Add(ClinicFields.InclusionIds, item.Kind == PriceListItemKind.Bundle ? BundleNeedsTwo : OneInclusion);
            }
            else if (!covered.IsSubsetOf(package.InclusionIds))
            {
                errors.Add(ClinicFields.InclusionIds, UnknownInclusion);
            }
        }

        CheckPrice(item.Price, errors);
        CheckFrom(item.EffectiveFrom, today, errors);
        return !errors.IsEmpty ? PriceChange.Invalid
            : existing.Any(e => e.ItemCode == item.ItemCode) || Clashing(item, existing) is not null ? PriceChange.Overlap
            : PriceChange.Done;
    }

    /// <summary>
    /// The next version, with <paramref name="price"/> from <paramref name="from"/>. The version before ends that day, and
    /// an end that was set for a later day passes to the new one. What an item covers stays the same: something else is another item.
    /// </summary>
    /// <param name="versions">Every version of the item.</param>
    /// <param name="others">Every version of the clinic's other items.</param>
    public static (PriceChange Outcome, ClinicPriceListItem? Added) Change(
        IReadOnlyCollection<ClinicPriceListItem> versions, IReadOnlyCollection<ClinicPriceListItem> others, decimal price, DateOnly from, DateOnly today, FieldErrors errors)
    {
        var last = versions.MaxBy(v => v.EffectiveFrom)!;
        CheckPrice(price, errors);
        CheckFrom(from, today, errors);
        if (!errors.IsEmpty)
        {
            return (PriceChange.Invalid, null);
        }

        if (last.EffectiveFrom > today)
        {
            // One change waits already. Withdrawing it first keeps the history readable.
            return (PriceChange.Overlap, null);
        }

        if (from <= last.EffectiveFrom)
        {
            errors.Add(ClinicFields.From, NotAfter(last.EffectiveFrom));
            return (PriceChange.Invalid, null);
        }

        var added = new ClinicPriceListItem
        {
            ClientId = last.ClientId,
            ClinicId = last.ClinicId,
            ItemCode = last.ItemCode,
            ItemName = last.ItemName,
            Kind = last.Kind,
            PackageId = last.PackageId,
            InclusionId = last.InclusionId,
            Price = price,
            Currency = last.Currency,
            EffectiveFrom = from,
            EffectiveTo = last.EffectiveTo > from ? last.EffectiveTo : null,
            Version = versions.Max(v => v.Version) + 1,
            SortOrder = last.SortOrder,
            CoveredInclusions = last.CoveredInclusions
                .Select(c => new ClinicPriceListItemInclusion { ClientId = c.ClientId, InclusionId = c.InclusionId })
                .ToList(),
        };
        // Offered again after it had ended: something else may cover it by now.
        if (Clashing(added, others) is not null)
        {
            return (PriceChange.Overlap, null);
        }

        if (last.EffectiveTo is null || last.EffectiveTo > from)
        {
            last.EffectiveTo = from;
        }

        return (PriceChange.Done, added);
    }

    /// <summary>
    /// Ends an item without a new version; <paramref name="from"/> is the first day it isn't offered. An end that is set
    /// can come earlier but not later: offering it for longer is a new version.
    /// </summary>
    public static PriceChange End(IReadOnlyCollection<ClinicPriceListItem> versions, DateOnly from, DateOnly today, FieldErrors errors)
    {
        var last = versions.MaxBy(v => v.EffectiveFrom)!;
        if (last.EffectiveFrom > today)
        {
            return PriceChange.Overlap;
        }

        if (last.EffectiveTo <= today)
        {
            return PriceChange.Started;
        }

        CheckFrom(from, today, errors);
        if (errors.IsEmpty && from <= last.EffectiveFrom)
        {
            errors.Add(ClinicFields.From, NotAfter(last.EffectiveFrom));
        }

        if (errors.IsEmpty && from >= last.EffectiveTo)
        {
            errors.Add(ClinicFields.From, EndsAlready);
        }

        if (!errors.IsEmpty)
        {
            return PriceChange.Invalid;
        }

        last.EffectiveTo = from;
        return PriceChange.Done;
    }

    /// <summary>
    /// The version to remove because it hasn't started. The one before, when it led straight into this one, runs on until
    /// this one would have ended. An item that had ended earlier stays ended.
    /// </summary>
    public static (PriceChange Outcome, ClinicPriceListItem? Removed) Withdraw(IReadOnlyCollection<ClinicPriceListItem> versions, DateOnly today)
    {
        var last = versions.MaxBy(v => v.EffectiveFrom)!;
        if (last.EffectiveFrom <= today)
        {
            return (PriceChange.Started, null);
        }

        if (versions.Where(v => v != last).MaxBy(v => v.EffectiveFrom) is { } before && before.EffectiveTo == last.EffectiveFrom)
        {
            before.EffectiveTo = last.EffectiveTo;
        }

        return (PriceChange.Done, last);
    }

    /// <summary>
    /// Another item of the same package and kind that prices the same thing at the same time. An estimate would use the
    /// first and silently ignore the other. A single price beside a bundle is fine: it counts when the bundle doesn't fit.
    /// </summary>
    public static ClinicPriceListItem? Clashing(ClinicPriceListItem item, IEnumerable<ClinicPriceListItem> others)
    {
        var covered = Covered(item);
        return others.FirstOrDefault(o => o.ItemCode != item.ItemCode && o.PackageId == item.PackageId && o.Kind == item.Kind
            && (o.EffectiveTo is null || item.EffectiveFrom < o.EffectiveTo) && (item.EffectiveTo is null || o.EffectiveFrom < item.EffectiveTo)
            && Covered(o).Overlaps(covered));
    }

    /// <summary>
    /// A package the clinic can deliver, with no price at all on <paramref name="today"/>. One that is priced in part
    /// gives an estimate that says what is missing, so it isn't reported here.
    /// </summary>
    public static bool HasUnpricedPackage(
        IReadOnlyCollection<int> offeredServiceTypeIds, IEnumerable<PricedPackage> activePackages, IEnumerable<ClinicPriceListItem> items, DateOnly today) =>
        UnpricedPackages(offeredServiceTypeIds, activePackages, items, today).Any();

    /// <summary>Those packages.</summary>
    public static IEnumerable<PricedPackage> UnpricedPackages(
        IReadOnlyCollection<int> offeredServiceTypeIds, IEnumerable<PricedPackage> activePackages, IEnumerable<ClinicPriceListItem> items, DateOnly today)
    {
        var priced = items.Where(i => i.IsEffectiveOn(today)).Select(i => i.PackageId).ToHashSet();
        return activePackages.Where(p => Domain.Clinics.Clinic.OffersAll(offeredServiceTypeIds, p.ServiceTypeIds) && !priced.Contains(p.Id));
    }

    private static HashSet<int> Covered(ClinicPriceListItem item) =>
        item.Kind == PriceListItemKind.Bundle ? item.CoveredInclusions.Select(c => c.InclusionId).ToHashSet()
            : item.InclusionId is { } id ? [id]
            : [];

    private static void CheckPrice(decimal price, FieldErrors errors)
    {
        if (price is < 0 or > MaxPrice || !MoneyRules.IsCentavos(price))
        {
            errors.Add(ClinicFields.Price, InvalidPrice);
        }
    }

    private static void CheckFrom(DateOnly from, DateOnly today, FieldErrors errors)
    {
        if (from < today)
        {
            errors.Add(ClinicFields.From, PastDate);
        }
    }
}
