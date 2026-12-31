using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Clinics;

/// <summary>A price is never edited: versions from a date, withdrawn or ended (clinic-management.md, section 3.4).</summary>
public sealed class ClinicPriceRulesTests
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly PricedPackage Peme = new(3, [1], [11, 12, 13, 14]);

    private static ClinicPriceListItem Bundle(string code, int from, params int[] covers) => new()
    {
        ClientId = 1, ClinicId = 7, ItemCode = code, ItemName = "PEME Examination", Kind = PriceListItemKind.Bundle, PackageId = 3, Price = 8200m,
        EffectiveFrom = Today.AddDays(from), CoveredInclusions = [.. covers.Select(c => new ClinicPriceListItemInclusion { ClientId = 1, InclusionId = c })],
    };

    private static ClinicPriceListItem Single(string code, int from, int inclusion, decimal price = 500m) => new()
    {
        ClientId = 1, ClinicId = 7, ItemCode = code, ItemName = "Drug test", Kind = PriceListItemKind.Inclusion, PackageId = 3, InclusionId = inclusion, Price = price,
        EffectiveFrom = Today.AddDays(from),
    };

    private static (PriceChange Outcome, FieldErrors Errors) CheckNew(ClinicPriceListItem item, params ClinicPriceListItem[] existing)
    {
        var errors = new FieldErrors();
        return (ClinicPriceRules.CheckNew(item, existing, Peme, Today, errors), errors);
    }

    private static (PriceChange Outcome, ClinicPriceListItem? Added) Change(List<ClinicPriceListItem> versions, decimal price, int from, params ClinicPriceListItem[] others)
    {
        var result = ClinicPriceRules.Change(versions, others, price, Today.AddDays(from), Today, new FieldErrors());
        if (result.Added is { } added)
        {
            versions.Add(added);
        }

        // Whatever happened, the versions never overlap.
        Assert.Empty(ClinicPriceLists.Conflicts(versions));
        return result;
    }

    [Fact]
    public void ANewPrice_IsANewVersion_AndTheOldOneKeepsItsAmount()
    {
        List<ClinicPriceListItem> versions = [Bundle("PEME", -100, 11, 12)];

        var (outcome, added) = Change(versions, 8500.50m, 10);

        Assert.Equal(PriceChange.Done, outcome);
        Assert.Equal((8200m, Today.AddDays(10)), (versions[0].Price, versions[0].EffectiveTo));
        Assert.Equal((8500.50m, 2, "PEME", null), (added!.Price, added.Version, added.ItemCode, added.EffectiveTo));
        Assert.Equal([11, 12], added.CoveredInclusions.Select(c => c.InclusionId));
        // The old price applies up to the day before.
        Assert.True(versions[0].IsEffectiveOn(Today.AddDays(9)) && !versions[0].IsEffectiveOn(Today.AddDays(10)) && added.IsEffectiveOn(Today.AddDays(10)));
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("10.005")]
    [InlineData("10000000.00")]
    public void AnAmount_IsWholeCentavos_AndNeverNegative(string amount)
    {
        var price = decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(PriceChange.Invalid, Change([Single("DRUG", -5, 13)], price, 1).Outcome);
        Assert.True(CheckNew(Single("DRUG", 0, 13, price)).Errors.Has(ClinicFields.Price));
    }

    [Fact]
    public void AChange_StartsTodayOrLater_AfterTheCurrentPriceBegan_AndOneAtATime()
    {
        Assert.Equal(PriceChange.Invalid, Change([Single("DRUG", -5, 13)], 1m, -1).Outcome);
        Assert.Equal(PriceChange.Done, Change([Single("DRUG", -5, 13)], 1m, 0).Outcome);
        Assert.Equal(PriceChange.Invalid, Change([Single("DRUG", 0, 13)], 1m, 0).Outcome);

        List<ClinicPriceListItem> waiting = [Single("DRUG", -5, 13)];
        Change(waiting, 1m, 10);
        Assert.Equal(PriceChange.Overlap, Change(waiting, 2m, 20).Outcome);
        Assert.Equal(2, waiting.Count);
    }

    [Fact]
    public void AVersionThatHasntStarted_CanBeWithdrawn_AndTheOneBeforeRunsOn()
    {
        List<ClinicPriceListItem> versions = [Single("DRUG", -5, 13)];
        Assert.Equal(PriceChange.Started, ClinicPriceRules.Withdraw(versions, Today).Outcome);

        var (_, added) = Change(versions, 600m, 10);
        var (outcome, removed) = ClinicPriceRules.Withdraw(versions, Today);

        Assert.Equal((PriceChange.Done, added), (outcome, removed));
        Assert.Null(versions[0].EffectiveTo);
        // An item that never started has nothing before it.
        Assert.Equal(PriceChange.Done, ClinicPriceRules.Withdraw([Single("NEW", 5, 13)], Today).Outcome);
    }

    [Fact]
    public void AnEnd_StaysWhenThePriceChangesBeforeIt_AndWhenThatChangeIsWithdrawn()
    {
        List<ClinicPriceListItem> versions = [Single("DRUG", -5, 13)];
        Assert.Equal(PriceChange.Done, ClinicPriceRules.End(versions, Today.AddDays(30), Today, new FieldErrors()));

        var (_, added) = Change(versions, 600m, 10);
        Assert.Equal(Today.AddDays(30), added!.EffectiveTo);

        ClinicPriceRules.Withdraw(versions, Today);
        Assert.Equal(Today.AddDays(30), versions[0].EffectiveTo);
    }

    [Fact]
    public void AnItem_CanEnd_ButNotTwiceNorBeforeItStarted()
    {
        List<ClinicPriceListItem> versions = [Single("DRUG", -5, 13)];
        PriceChange End(int from) => ClinicPriceRules.End(versions, Today.AddDays(from), Today, new FieldErrors());

        Assert.Equal(PriceChange.Invalid, End(-1));
        Assert.Equal(PriceChange.Done, End(20));
        // Earlier is fine, longer isn't.
        Assert.Equal(PriceChange.Invalid, End(25));
        Assert.Equal(PriceChange.Done, End(0));
        Assert.False(versions[0].IsEffectiveOn(Today));
        Assert.Equal(PriceChange.Started, End(5));

        versions = [Single("DRUG", 3, 13)];
        Assert.Equal(PriceChange.Overlap, End(5));
    }

    [Fact]
    public void AnItemThatEnded_CanBeOfferedAgain_AndWithdrawingThatLeavesItEnded()
    {
        List<ClinicPriceListItem> versions = [Single("DRUG", -50, 13)];
        versions[0].EffectiveTo = Today.AddDays(-10);

        Assert.Equal(PriceChange.Done, Change(versions, 700m, 5).Outcome);
        ClinicPriceRules.Withdraw(versions, Today);
        Assert.Equal(Today.AddDays(-10), versions[0].EffectiveTo);

        // Another item prices it by now.
        versions.RemoveAt(1);
        Assert.Equal(PriceChange.Overlap, Change(versions, 700m, 5, Single("DRUG-2", -9, 13)).Outcome);
    }

    [Fact]
    public void TwoItems_NeverPriceTheSameThingAtTheSameTime()
    {
        var current = Bundle("PEME", -100, 11, 12);

        Assert.Equal(PriceChange.Overlap, CheckNew(Bundle("PEME-2", 0, 12, 13), current).Outcome);
        Assert.Equal(PriceChange.Overlap, CheckNew(Bundle("PEME", 0, 13, 14), current).Outcome);
        Assert.Equal(PriceChange.Done, CheckNew(Bundle("PEME-2", 0, 13, 14), current).Outcome);
        // A single price beside a bundle counts only when the bundle doesn't fit.
        Assert.Equal(PriceChange.Done, CheckNew(Single("ECG", 0, 12), current).Outcome);
        Assert.Equal(PriceChange.Overlap, CheckNew(Single("ECG-2", 0, 12), Single("ECG", -10, 12)).Outcome);

        // From the day the other ends it is free.
        current.EffectiveTo = Today.AddDays(10);
        Assert.Equal(PriceChange.Overlap, CheckNew(Bundle("PEME-2", 9, 11, 12), current).Outcome);
        Assert.Equal(PriceChange.Done, CheckNew(Bundle("PEME-2", 10, 11, 12), current).Outcome);
    }

    [Fact]
    public void ANewItem_CoversThingsOfItsPackage_AndHasACodeAndAName()
    {
        Assert.True(CheckNew(Bundle("PEME", 0, 11)).Errors.Has(ClinicFields.InclusionIds));
        Assert.True(CheckNew(Bundle("PEME", 0, 11, 99)).Errors.Has(ClinicFields.InclusionIds));
        Assert.True(CheckNew(Bundle("peme basic", 0, 11, 12)).Errors.Has(ClinicFields.ItemCode));
        Assert.True(CheckNew(Bundle("PEME-", 0, 11, 12)).Errors.Has(ClinicFields.ItemCode));
        Assert.True(CheckNew(Bundle("PEME", -1, 11, 12)).Errors.Has(ClinicFields.From));
        var nameless = Bundle("PEME", 0, 11, 12);
        nameless.ItemName = " ";
        Assert.True(CheckNew(nameless).Errors.Has(ClinicFields.ItemName));

        var errors = new FieldErrors();
        Assert.Equal(PriceChange.Invalid, ClinicPriceRules.CheckNew(Bundle("PEME", 0, 11, 12), [], null, Today, errors));
        Assert.True(errors.Has(ClinicFields.PackageId));
    }

    [Fact]
    public void AnUnpricedPackage_IsOneTheClinicDelivers_WithoutAPriceToday()
    {
        bool Unpriced(int[] services, params ClinicPriceListItem[] items) => ClinicPriceRules.HasUnpricedPackage(services, [Peme], items, Today);

        Assert.True(Unpriced([1, 2]));
        Assert.True(Unpriced([1], Single("DRUG", 1, 13)));
        Assert.False(Unpriced([1], Single("DRUG", 0, 13)));
        // It doesn't offer the package's service, so nothing is missing.
        Assert.False(Unpriced([2]));
    }
}
