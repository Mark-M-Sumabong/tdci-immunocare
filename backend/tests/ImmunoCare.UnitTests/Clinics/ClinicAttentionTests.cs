using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;

namespace ImmunoCare.UnitTests.Clinics;

/// <summary>What needs attention at a clinic, and its contracts (clinic-management.md, sections 3.1, 3.2 and 3.5).</summary>
public sealed class ClinicAttentionTests
{
    private static readonly DateOnly Today = new(2031, 6, 16);

    private static ClinicContract Contract(int startsIn, int endsIn, string reference = "C-1") =>
        new() { ClientId = 1, ClinicId = 7, Reference = reference, StartsOn = Today.AddDays(startsIn), EndsOn = Today.AddDays(endsIn) };

    private static ClinicAttentionFacts Complete => new(ClinicStatus.Active, true, true, [Today.AddDays(200)], [Contract(-10, 300)], false, 0);

    [Fact]
    public void TwoSwitchesDecideTheStatus()
    {
        Assert.Equal("active", ClinicStatuses.Name(ClinicStatuses.Of(true, true)));
        Assert.Equal("not-accredited", ClinicStatuses.Name(ClinicStatuses.Of(true, false)));
        Assert.Equal("inactive", ClinicStatuses.Name(ClinicStatuses.Of(false, true)));
        Assert.Equal("inactive", ClinicStatuses.Name(ClinicStatuses.Of(false, false)));
    }

    [Fact]
    public void ACompleteClinic_NeedsNothing_AndEachGapHasItsCode()
    {
        Assert.Empty(ClinicAttention.Of(Complete, Today));

        (ClinicAttentionFacts Facts, string Code)[] gaps =
        [
            (Complete with { AffectedAppointments = 1 }, ClinicAttentionCodes.AppointmentsAffected),
            (Complete with { HasServices = false }, ClinicAttentionCodes.NoServices),
            (Complete with { HasHours = false }, ClinicAttentionCodes.NoHours),
            (Complete with { HasUnpricedPackage = true }, ClinicAttentionCodes.NoPrices),
            (Complete with { Contracts = [] }, ClinicAttentionCodes.NoContract),
        ];
        Assert.All(gaps, g => Assert.Equal([g.Code], ClinicAttention.Of(g.Facts, Today)));
        // Without access to prices nothing hints at them.
        Assert.Empty(ClinicAttention.Of(Complete with { HasUnpricedPackage = null }, Today));
    }

    [Theory]
    [InlineData(-1, ClinicAttentionCodes.AccreditationExpired)]
    [InlineData(0, ClinicAttentionCodes.AccreditationExpiring)]
    [InlineData(60, ClinicAttentionCodes.AccreditationExpiring)]
    [InlineData(61, null)]
    public void AnAccreditation_IsValidOnItsLastDay_AndMentionedSixtyDaysBefore(int days, string? code) =>
        Assert.Equal(code is null ? [] : [code], ClinicAttention.Of(Complete with { AccreditationExpiries = [Today.AddDays(days)] }, Today));

    [Theory]
    [InlineData(-1, ClinicAttentionCodes.ContractExpired)]
    [InlineData(0, ClinicAttentionCodes.ContractExpiring)]
    [InlineData(60, ClinicAttentionCodes.ContractExpiring)]
    [InlineData(61, null)]
    public void AContract_IsInForceOnItsLastDay_AndMentionedSixtyDaysBefore(int days, string? code) =>
        Assert.Equal(code is null ? [] : [code], ClinicAttention.Of(Complete with { Contracts = [Contract(-100, days)] }, Today));

    [Fact]
    public void ARenewalWithoutAGap_SilencesTheWarning_AndOneWithAGapDoesNot()
    {
        ClinicAttentionFacts With(params ClinicContract[] contracts) => Complete with { Contracts = contracts };

        Assert.Empty(ClinicAttention.Of(With(Contract(-100, 10), Contract(11, 400, "C-2")), Today));
        Assert.Equal([ClinicAttentionCodes.ContractExpiring], ClinicAttention.Of(With(Contract(-100, 10), Contract(12, 400, "C-2")), Today));
        // The renewal itself ends soon, and one that was called off is no renewal.
        Assert.Equal([ClinicAttentionCodes.ContractExpiring], ClinicAttention.Of(With(Contract(-100, 10), Contract(11, 40, "C-2")), Today));
        var calledOff = Contract(11, 400, "C-2");
        calledOff.EndedOn = calledOff.StartsOn.AddDays(-1);
        Assert.Equal([ClinicAttentionCodes.ContractExpiring], ClinicAttention.Of(With(Contract(-100, 10), calledOff), Today));
        // Only one still to come: none is in force today.
        Assert.Equal([ClinicAttentionCodes.NoContract], ClinicAttention.Of(With(Contract(5, 400)), Today));
    }

    [Fact]
    public void AnInactiveClinic_IsOnlyMentionedForItsAppointments()
    {
        var bare = new ClinicAttentionFacts(ClinicStatus.Inactive, false, false, [Today.AddDays(-5)], [], true, 0);

        Assert.Empty(ClinicAttention.Of(bare, Today));
        Assert.Equal([ClinicAttentionCodes.AppointmentsAffected], ClinicAttention.Of(bare with { AffectedAppointments = 2 }, Today));
    }

    [Fact]
    public void SeveralCodes_ComeMostUrgentFirst()
    {
        var facts = new ClinicAttentionFacts(ClinicStatus.NotAccredited, false, false, [Today.AddDays(-5), Today.AddDays(5)], [Contract(-100, -1)], true, 1);

        Assert.Equal(
            [
                ClinicAttentionCodes.AppointmentsAffected, ClinicAttentionCodes.NoServices, ClinicAttentionCodes.NoHours, ClinicAttentionCodes.AccreditationExpired,
                ClinicAttentionCodes.ContractExpired, ClinicAttentionCodes.NoPrices, ClinicAttentionCodes.AccreditationExpiring,
            ],
            ClinicAttention.Of(facts, Today));
    }

    [Fact]
    public void Contracts_NeverOverlap_NotEvenForOneDay()
    {
        var current = Contract(-100, 100);

        Assert.Same(current, ClinicContractRules.Overlapping(Contract(100, 200, "C-2"), [current]));
        Assert.Same(current, ClinicContractRules.Overlapping(Contract(-200, -100, "C-2"), [current]));
        Assert.Null(ClinicContractRules.Overlapping(Contract(101, 200, "C-2"), [current]));

        // Ended early, its remaining days are free again.
        current.EndedOn = Today.AddDays(20);
        Assert.Null(ClinicContractRules.Overlapping(Contract(21, 200, "C-2"), [current]));
        // Called off before it began, it never counts.
        var calledOff = Contract(10, 50);
        calledOff.EndedOn = calledOff.StartsOn.AddDays(-1);
        Assert.Null(ClinicContractRules.Overlapping(Contract(1, 200, "C-2"), [calledOff]));
    }

    [Fact]
    public void ANewContract_NeedsAReferenceOfItsOwn_AndDatesInOrder()
    {
        FieldErrors Check(ClinicContract contract)
        {
            var errors = new FieldErrors();
            ClinicContractRules.CheckNew(contract, [Contract(-100, -50, "MSA-1")], errors);
            return errors;
        }

        Assert.True(Check(Contract(0, 365)).IsEmpty);
        Assert.True(Check(Contract(0, 0)).IsEmpty);
        Assert.True(Check(Contract(0, 10, " ")).Has(ClinicFields.Reference));
        Assert.True(Check(Contract(0, 10, "msa-1")).Has(ClinicFields.Reference));
        Assert.True(Check(Contract(0, 10, new string('x', 61))).Has(ClinicFields.Reference));
        Assert.True(Check(Contract(0, -1)).Has(ClinicFields.EndsOn));
        Assert.True(Check(Contract(0, 365 * 21)).Has(ClinicFields.EndsOn));
    }

    [Fact]
    public void EndingAContract_KeepsWhatWasSigned_AndNeedsAReason()
    {
        var contract = Contract(-10, 100);
        var errors = new FieldErrors();
        ClinicContractRules.End(contract, Today.AddDays(-1), " ", Today, errors);
        Assert.True(errors.Has(ClinicFields.Reason) && errors.Has(ClinicFields.EndedOn));
        Assert.Null(contract.EndedOn);

        errors = new FieldErrors();
        ClinicContractRules.End(contract, contract.EndsOn, "Moved", Today, errors);
        Assert.True(errors.Has(ClinicFields.EndedOn));

        errors = new FieldErrors();
        ClinicContractRules.End(contract, Today, " Moved ", Today, errors);
        Assert.True(errors.IsEmpty);
        Assert.Equal((Today, "Moved", Today, Today.AddDays(100)), (contract.EndedOn, contract.EndReason, contract.LastDay, contract.EndsOn));
        Assert.False(ClinicContractRules.CanEnd(contract, Today));
        Assert.False(ClinicContractRules.CanEnd(Contract(-10, 0), Today));

        // Not begun yet: it never counts, whatever day was given.
        var coming = Contract(5, 100);
        ClinicContractRules.End(coming, Today.AddDays(50), "Not needed", Today, errors);
        Assert.True(errors.IsEmpty && coming.NeverBegan);
        Assert.False(coming.IsInForceOn(coming.StartsOn));
    }
}
