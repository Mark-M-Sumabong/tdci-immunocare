using System.Text;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.PemeCertificates;

/// <summary>Both lists' filters, orders, tiles and files (peme-certificates.md, section 5).</summary>
public sealed class PemeCertificateBoardTests
{
    private static readonly NamedReference Aurora = new(1, "MV Aurora");
    private static readonly WorkingCalendar Manila = new(TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila"), []);

    private static CertificateEntry Entry(
        int id, string name, int type, CertificateStatus status, int? days, bool required = true, CertificateRenewal? renewal = CertificateRenewal.NotStarted, NamedReference? onboard = null) => new(
            WorkforcePerson.Of(new WorkforceCrewRow(id, $"CRW-{id}", name, "Test", "Oiler", null, onboard, []), 0, Today),
            new CrewCertificateRow(
                Types.Single(t => t.Id == type), status, null, days is { } count ? Today.AddDays(count) : null, required, required, false,
                renewal is { } known ? new CertificateRenewalResult(known, null) : null));

    private static readonly IReadOnlyList<CertificateEntry> Certificates =
    [
        Entry(1, "Alpha", Medical, CertificateStatus.Expired, -3, renewal: CertificateRenewal.WontFinishInTime),
        Entry(2, "Bravo", Medical, CertificateStatus.Expiring, 30, renewal: CertificateRenewal.InProgress, onboard: Aurora),
        Entry(3, "Charlie", Medical, CertificateStatus.Valid, 31),
        Entry(4, "Delta", Medical, CertificateStatus.Valid, 90),
        Entry(5, "Echo", Medical, CertificateStatus.Missing, null),
        Entry(6, "Foxtrot", SpecialExam, CertificateStatus.Expired, -9, required: false),
        Entry(7, "Golf", Medical, CertificateStatus.Valid, 91),
        Entry(8, "Hotel", Medical, CertificateStatus.Valid, null, renewal: null),
    ];

    private static string Found(CertificateFilter filter) => string.Concat(Certificates.Where(e => filter.Matches(e, Today)).Select(e => e.Person.Name[0]));

    [Theory]
    [InlineData(CertificatePreset.ToRenew, "AC")]
    [InlineData(CertificatePreset.Expired, "A")]
    [InlineData(CertificatePreset.Expiring, "B")]
    [InlineData(CertificatePreset.Next, "CD")]
    [InlineData(CertificatePreset.Renewing, "B")]
    [InlineData(CertificatePreset.Missing, "E")]
    public void ATile_CountsRequiredCertificatesOnly(CertificatePreset preset, string expected) =>
        Assert.Equal(expected, Found(CertificateFilter.Everything with { Preset = preset }));

    [Fact]
    public void TheFilters_CanBeCombined()
    {
        var all = CertificateFilter.Everything;

        Assert.Equal("AF", Found(all with { Status = CertificateStatus.Expired }));
        Assert.Equal("F", Found(all with { TypeCode = StandardCrewRecords.SpecialExamCode }));
        Assert.Equal("", Found(all with { TypeCode = StandardCrewRecords.SpecialExamCode, Required = true }));
        Assert.Equal("CD", Found(all with { ExpiresFrom = Today.AddDays(31), ExpiresTo = Today.AddDays(90) }));
        Assert.Equal("B", Found(all with { Crew = new WorkforceFilter(VesselId: 1) }));
        Assert.Equal("G", Found(all with { Crew = new WorkforceFilter("golf") }));
        Assert.Equal("B", Found(all with { Renewal = CertificateRenewal.InProgress }));
    }

    [Theory]
    [InlineData(CertificateSort.Expiry, false, "FABCDGEH")]
    [InlineData(CertificateSort.Expiry, true, "GDCBAFEH")] // Without a date last either way.
    [InlineData(CertificateSort.Name, true, "HGFEDCBA")]
    [InlineData(CertificateSort.Vessel, true, "BACDEFGH")]
    public void MissingValues_GoLast(CertificateSort sort, bool descending, string expected) =>
        Assert.Equal(expected, string.Concat(CertificateBoard.Ordered(Certificates, sort, descending).Select(e => e.Person.Name[0])));

    [Fact]
    public void TheMonths_StartToday_AndMissNoDay()
    {
        var months = CertificateBoard.Summary(Certificates, 8, Types, Today).Months;

        Assert.Equal((12, Today), (months.Count, months[0].From));
        Assert.All(months.Zip(months.Skip(1)), pair => Assert.Equal(pair.First.To.AddDays(1), pair.Second.From));
        Assert.Equal(4, months.Sum(m => m.Certificates)); // Not the expired one.
    }

    [Fact]
    public void AType_CountsCrewWithAValidOne_OutOfThoseWhoNeedIt()
    {
        var types = CertificateBoard.Summary(Certificates, 8, Types, Today).Types;

        Assert.Equal((StandardCrewRecords.MedicalCertificateCode, 5, 7), (Assert.Single(types).Type, types[0].Valid.Count, types[0].Valid.OutOf));
    }

    // ---- PEME ----

    private static readonly DateTimeOffset Now = new(Today.ToDateTime(new TimeOnly(10, 0)), TimeSpan.FromHours(8));

    private static PemeEntry Peme(int id, string name, MedicalRequestStage stage, int daysAgo, int target, bool canSeeOutcome, MedicalClearance? clearance = null) => PemeEntry.Of(
        new PemeRequestRow(
            id, $"IMC-REQ-2026-{id:000000}", id, $"CRW-{id}", name, "Test", "Oiler", null, null,
            new PemeFacts(stage, Now.AddDays(-daysAgo), Today.AddDays(target)) with { ResultsRecordedAt = clearance is null ? null : Now.AddDays(-daysAgo), Clearance = clearance },
            stage == MedicalRequestStage.Completed ? Now.AddDays(-daysAgo) : null, null, []),
        canSeeOutcome, Manila, Now);

    private static IReadOnlyList<PemeEntry> Pemes(bool canSeeOutcome = true) =>
    [
        Peme(1, "Alpha", MedicalRequestStage.PendingApproval, 2, 9, canSeeOutcome),
        Peme(2, "Bravo", MedicalRequestStage.Approved, 5, 9, canSeeOutcome),
        Peme(3, "Charlie", MedicalRequestStage.ForReview, 1, -1, canSeeOutcome, MedicalClearance.Pending),
        Peme(4, "Delta", MedicalRequestStage.ForReview, 9, 9, canSeeOutcome, MedicalClearance.Cleared),
        Peme(5, "Echo", MedicalRequestStage.Completed, 3, 9, canSeeOutcome, MedicalClearance.Cleared),
        Peme(6, "Foxtrot", MedicalRequestStage.Completed, 1, 9, canSeeOutcome, MedicalClearance.Cleared),
    ];

    [Fact]
    public void ThePemes_ThatWontFinishInTime_ComeFirst_ThenThoseThatWaitLongest()
    {
        static string Order(bool completed) => string.Concat(PemeBoard.Ordered(Pemes().Where(new PemeFilter(Completed: completed).Matches), PemeSort.Attention, false).Select(e => e.Name[0]));

        Assert.Equal("CDBA", Order(false));
        Assert.Equal("FE", Order(true)); // The latest first.
    }

    [Fact]
    public void TheTiles_CountOpenPemes_AndAreTheSameForEveryViewer()
    {
        var expected = new PemeCountsView(4, 1, 1, 0, 0, 0, 2, 1);

        Assert.Equal(expected, PemeBoard.Counts(Pemes()));
        Assert.Equal(expected, PemeBoard.Counts(Pemes(canSeeOutcome: false)));
    }

    [Fact]
    public void TheReviewSteps_CantBeAskedFor_WithoutOutcomeAccess()
    {
        static PemeListQuery? Query(string waiting, bool canSeeOutcome, out FieldErrors errors) =>
            PemeListQuery.Create(new PemeListInput { Waiting = waiting }, canSeeOutcome, errors = new FieldErrors());

        Assert.Equal([PemeWait.Results, PemeWait.Release], Query("results, RELEASE,results", true, out _)!.Filter.Waiting!);
        Assert.Null(Query("release", false, out var errors));
        Assert.DoesNotContain("release", errors.ToDictionary()["waiting"][0], StringComparison.Ordinal);
        Assert.Null(Query("under-review", true, out _));
        Assert.Empty(Query("", false, out _)!.Filter.Waiting!);
    }

    // ---- Files ----

    [Fact]
    public void TheOutcomeColumns_AreOnlyInTheFileOfThoseWhoMaySeeThem()
    {
        var view = new PemeView(
            1, "IMC-REQ-2026-000001", 1, "CRW-1", "=Alpha, Test", "Oiler", null, null, null, null, null, MedicalRequestStage.Completed, null, null, null, Today, false, null, Today, "cleared", Today);
        static string Text(byte[] file) => Encoding.UTF8.GetString(file);

        Assert.DoesNotContain("Outcome", Text(PemeCertificateExport.Pemes([view with { Outcome = null, ValidUntil = null }], withOutcome: false)), StringComparison.Ordinal);
        var with = Text(PemeCertificateExport.Pemes([view], withOutcome: true));
        Assert.Contains("\"Outcome\",\"Valid Until\"", with, StringComparison.Ordinal);
        Assert.Contains("\"Cleared\"", with, StringComparison.Ordinal);
        Assert.DoesNotContain("\"=Alpha", with, StringComparison.Ordinal); // Never a formula.
    }

    [Fact]
    public void EveryCode_HasAWordInTheFile()
    {
        var row = new CertificateListItemView(
            new CertificateCrewView(1, "CRW-1", "Alpha, Test", "Oiler", null, null),
            new CertificateView("X", "Medical Certificate", "valid", null, null, null, true, true, false, null, null, false));
        var peme = new PemeView(1, "R", 1, "C", "N", "P", null, null, null, null, null, MedicalRequestStage.Approved, null, null, null, Today, false, null, null, null, null);
        var text = Encoding.UTF8.GetString(PemeCertificateExport.Certificates(
                [
                    .. Enum.GetValues<CertificateStatus>().Select(s => row with { Certificate = row.Certificate with { Status = CrewRecordCodes.Of(s) } }),
                    .. Enum.GetValues<CertificateRenewal>().Select(r => row with { Certificate = row.Certificate with { Renewal = PemeCertificateCodes.Of(r) } }),
                ]))
            + Encoding.UTF8.GetString(PemeCertificateExport.Pemes(Enum.GetValues<PemeWait>().Select(w => peme with { WaitingFor = PemeCertificateCodes.Of(w) }), withOutcome: false));

        foreach (var code in Enum.GetValues<PemeWait>().Select(PemeCertificateCodes.Of).Concat(Enum.GetValues<CertificateRenewal>().Select(PemeCertificateCodes.Of)).Concat(Enum.GetValues<CertificateStatus>().Select(CrewRecordCodes.Of)))
        {
            Assert.DoesNotContain($"\"{code}\"", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void TheLogsDetail_NamesTheFiltersUsed_NeverTheirValues()
    {
        Assert.Equal("export: 2 certificates", PemeCertificateExport.Detail(CertificateFilter.Everything, 2));
        Assert.Equal(
            "export, filters certificate, vessel, tile, search: 0 certificates",
            PemeCertificateExport.Detail(new CertificateFilter(new WorkforceFilter("Aquino", 3), "X", Preset: CertificatePreset.Expired), 0));
        Assert.Equal("export, filters waiting for, late: 1 PEMEs", PemeCertificateExport.Detail(new PemeFilter(Waiting: [PemeWait.Release], Late: true), 1));
        Assert.Equal("export: 1 PEMEs", PemeCertificateExport.Detail(new PemeFilter(Waiting: []), 1));
    }

    [Theory]
    [InlineData(StandardCrewRecords.MedicalCertificateCode, null, "PERIODIC")]
    [InlineData(StandardCrewRecords.VaccinationCode, RecordPurpose.Peme, "VACCINATION")]
    [InlineData(StandardCrewRecords.DrugAlcoholTestCode, RecordPurpose.Peme, null)]
    public void ARenewalsPurpose_ComesFromTheCertificate(string type, RecordPurpose? record, string? expected) =>
        Assert.Equal(expected, RenewalRules.PurposeCodeFor(type, record));
}
