using ImmunoCare.Application.Clinics;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Clinics;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.MedicalRequests.ClinicScheduleTestData;

namespace ImmunoCare.UnitTests.Clinics;

/// <summary>The directory's rows, tiles, filters and order (clinic-management.md, section 5.1).</summary>
public sealed class ClinicDirectoryTests
{
    private static readonly TimeOnly Nine = new(9, 0);

    private static readonly ClinicContract Running = Contract(Friday.AddDays(-100), Friday.AddDays(300));

    private static ClinicContract Contract(DateOnly from, DateOnly to) => new() { ClientId = 1, ClinicId = ClinicId, Reference = "C", StartsOn = from, EndsOn = to };

    private static ClinicRow Row(ClinicFacts facts, ClinicContract? contract = null, params ClinicAccreditation[] accreditations) =>
        new(facts, null, null, null, accreditations, [contract ?? Running]);

    private static ClinicAppointment At(int id, DateOnly date, TimeOnly time, MedicalRequestStage stage = MedicalRequestStage.Scheduled) =>
        new(id, stage, date, time, Manila, [Peme]);

    private static ClinicOverview Overview(ClinicRow row, params ClinicAppointment[] appointments) => ClinicOverview.Of(
        row, new ClinicDirectoryData([row], appointments.ToLookup(_ => row.Facts.Id), [], null), Friday, Now);

    [Fact]
    public void TheBookedShare_CountsWhatIsStillToCome_InThirtyDays()
    {
        var clinic = Overview(
            Row(Clinic()),
            At(1, Friday, Nine), // Began at 09:00; it is 09:10.
            At(2, Friday, new(9, 30)),
            At(3, Monday, Nine, MedicalRequestStage.PendingApproval),
            At(4, Friday.AddDays(29), Nine),
            At(5, Friday.AddDays(30), Nine));

        // 13 slots left today, 19 whole weekdays of 16 (one is a closure) and 5 Saturdays of 8, for 2 people each.
        Assert.Equal((3, (13 + (19 * 16) + (5 * 8)) * 2, 4), (clinic.Booked, clinic.Capacity, clinic.Upcoming));
        Assert.Equal(0.4m, clinic.BookedPercent);
    }

    [Fact]
    public void TheNextOpenDay_SkipsWhatIsFullOrClosed_LikeTheWizard()
    {
        var oneSlot = Calendar(capacity: 1) with
        {
            Hours = new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>>
            {
                [DayOfWeek.Friday] = [new(new(9, 0), new(9, 30))],
                [DayOfWeek.Monday] = [new(new(9, 0), new(9, 30))],
                [DayOfWeek.Wednesday] = [new(new(9, 0), new(9, 30))],
            },
        };

        // Today's only slot has begun, Monday is taken and Wednesday is the closure.
        Assert.Equal(Friday.AddDays(7), Overview(Row(Clinic(calendar: oneSlot)), At(1, Monday, Nine)).NextOpenDay);
        Assert.Equal(Friday, Overview(Row(Clinic())).NextOpenDay);
    }

    [Theory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void AClinicThatCantBeBooked_HasNoOpenDayAndNoShare(bool active, bool accredited, bool hasServices)
    {
        var clinic = Overview(Row(Clinic(active: active, accredited: accredited, services: hasServices ? null : [])), At(1, Monday, Nine));

        Assert.Null(clinic.NextOpenDay);
        Assert.Null(clinic.BookedPercent);
        Assert.Equal(1, clinic.Booked);
    }

    [Fact]
    public void EachTile_CountsTheRowsItOpens()
    {
        ClinicOverview[] clinics =
        [
            Overview(Row(Clinic(1, "Alpha")), At(1, Monday, Nine), At(2, Tuesday, Nine)),
            Overview(Row(Clinic(2, "Bravo"), Contract(Friday.AddDays(-10), Friday.AddDays(20)))),
            Overview(Row(Clinic(3, "Charlie", active: false)), At(3, ClosureDay, Nine)),
            Overview(Row(Clinic(4, "Delta", accredited: false))),
        ];

        var summary = ClinicBoard.Summary(clinics);
        int Rows(ClinicPreset preset) => clinics.Count(new ClinicFilter(Preset: preset).Matches);

        Assert.Equal((4, 2, 3, 2, 2, 1), (summary.Total, summary.Active, summary.Booked, summary.BookedClinics, summary.NeedsAttention, summary.ContractsExpiring));
        Assert.Equal(
            (summary.Active, summary.BookedClinics, summary.NeedsAttention, summary.ContractsExpiring),
            (Rows(ClinicPreset.Active), Rows(ClinicPreset.Booked), Rows(ClinicPreset.NeedsAttention), Rows(ClinicPreset.ContractExpiring)));
        // Only the two clinics on offer count for the share: 2 of 1,428.
        Assert.Equal(0.1m, summary.BookedPercent);
    }

    [Fact]
    public void Filters_LookAtWhatTheRowShows()
    {
        var clinic = Overview(Row(Clinic(), null, new ClinicAccreditation { Code = "DOH", Name = "Department of Health" }));

        Assert.All(
            new ClinicFilter[] { new("healthfirst"), new("pasay"), new("department"), new(City: "PASAY CITY"), new(ServiceTypeId: Peme), new(AccreditationCode: "doh"), new(Status: ClinicStatus.Active) },
            f => Assert.True(f.Matches(clinic)));
        Assert.All(
            new ClinicFilter[] { new("cebu"), new(City: "Pasay"), new(ServiceTypeId: 99), new(AccreditationCode: "MARINA"), new(Status: ClinicStatus.Inactive), new(Attention: ClinicAttentionCodes.NoHours) },
            f => Assert.False(f.Matches(clinic)));
    }

    [Fact]
    public void Sorting_KeepsClinicsWithoutTheValueLast_BothWays()
    {
        var early = Overview(Row(Clinic(1, "Zulu")));
        var none = Overview(Row(Clinic(2, "Alpha", accredited: false)));
        var warned = Overview(Row(Clinic(3, "Mike", calendar: Calendar() with { Hours = new Dictionary<DayOfWeek, IReadOnlyList<OpeningInterval>>() })));

        Assert.Equal([1, 2, 3], Ids(ClinicSort.NextOpen));
        Assert.Equal([1, 2, 3], Ids(ClinicSort.NextOpen, descending: true));
        Assert.Equal([3, 2, 1], Ids(ClinicSort.Attention));
        Assert.Equal([2, 3, 1], Ids(ClinicSort.Name));
        Assert.Equal([1, 3, 2], Ids(ClinicSort.Name, descending: true));

        IEnumerable<int> Ids(ClinicSort sort, bool descending = false) => ClinicBoard.Ordered([early, none, warned], sort, descending).Select(c => c.Row.Facts.Id);
    }

    [Fact]
    public void WithoutCosts_NoPrices_IsNoAttentionCodeAtAll()
    {
        var errors = new FieldErrors();

        Assert.Null(ClinicListQuery.Create(new ClinicListInput { Attention = "no-prices" }, canSeeCosts: false, errors));
        Assert.DoesNotContain("no-prices", errors.ToDictionary()["attention"].Single());
        Assert.Equal("no-prices", ClinicListQuery.Create(new ClinicListInput { Attention = "No-Prices" }, canSeeCosts: true, new FieldErrors())!.Filter.Attention);
    }

    [Fact]
    public void TheExportsLogEntry_NamesTheFilters_NeverTheirValues() => Assert.Equal(
        "export, filters city, search: 3 clinics", ClinicExport.Detail(new ClinicFilter("Secret", "Cebu"), 3));
}
