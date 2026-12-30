using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Application.PemeCertificates;
using ImmunoCare.Application.Workforce;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.PemeCertificates;

/// <summary>Renewals, To renew and what a viewer sees (peme-certificates.md, section 3.1 and 4).</summary>
public sealed class CertificateRenewalRulesTests
{
    private static readonly IReadOnlyDictionary<int, CrewCertificateType> TypesById = Types.ToDictionary(t => t.Id);

    /// <summary>Medical, Fit-to-Work and Vaccination are required; a drug test might be.</summary>
    private static readonly IReadOnlyList<ResolvedRequirement> Requirements =
    [
        new(Medical, IsCritical: true, Applies: true), new(FitToWork, IsCritical: true, Applies: true),
        new(Vaccination, IsCritical: false, Applies: true), new(DrugTest, IsCritical: false, Applies: false),
    ];

    private static WorkforceRequest Request(string purpose, int target, MedicalRequestStage stage = MedicalRequestStage.Scheduled, int id = 1) =>
        new(id, stage, purpose, Today.AddDays(target));

    /// <summary>Days are from today; null doesn't expire.</summary>
    private static CrewCertificate Held(int type, int? days, CertificateOutcome? outcome = null) =>
        Certificate(type, Today.AddYears(-1), days is { } count ? Today.AddDays(count) : null, outcome: outcome);

    private static IReadOnlyList<CrewCertificateRow> Rows(CrewCertificate[] held, bool canViewRecords = true, params WorkforceRequest[] requests) =>
        CertificateRenewalRules.RowsFor(CrewCompliance.Lines(held, Requirements, Today), requests, TypesById, canViewRecords, Today);

    private static CrewCertificateRow Row(int type, int? days, params WorkforceRequest[] requests) =>
        Rows([Held(type, days)], requests: requests).Single(r => r.Type.Id == type);

    private static CertificateRenewal? Renewal(int type, int? days, params WorkforceRequest[] requests) => Row(type, days, requests).Renewal?.Renewal;

    // ---- Renewal ----

    [Theory]
    [InlineData(20, 19, CertificateRenewal.InProgress)]
    [InlineData(20, 20, CertificateRenewal.InProgress)] // The expiry day is still valid.
    [InlineData(20, 21, CertificateRenewal.WontFinishInTime)]
    [InlineData(20, 0, CertificateRenewal.InProgress)]
    [InlineData(20, -1, CertificateRenewal.WontFinishInTime)] // Its target has passed.
    [InlineData(0, 0, CertificateRenewal.InProgress)]
    [InlineData(0, 1, CertificateRenewal.WontFinishInTime)]
    [InlineData(-1, 200, CertificateRenewal.InProgress)] // Expired: any date still to come will do.
    [InlineData(-1, -1, CertificateRenewal.WontFinishInTime)]
    public void ARenewal_IsInTime_UntilTheExpiryDay(int expiry, int target, CertificateRenewal expected) =>
        Assert.Equal(expected, Renewal(Medical, expiry, Request("PEME", target)));

    [Fact]
    public void AMissingCertificate_TakesAnyDateStillToCome()
    {
        CertificateRenewal? Missing(int target) => Rows([], requests: Request("PEME", target)).Single(r => r.Type.Id == Medical).Renewal?.Renewal;

        Assert.Equal(CertificateRenewal.InProgress, Missing(300));
        Assert.Equal(CertificateRenewal.WontFinishInTime, Missing(-1));
    }

    [Fact]
    public void OnlyARequestThatGivesTheCertificate_RenewsIt()
    {
        Assert.Equal(CertificateRenewal.NotStarted, Renewal(Medical, 20, Request("FIT-TO-WORK", 5), Request("VACCINATION", 5), Request("OTHER", 5)));
        Assert.Equal(CertificateRenewal.InProgress, Renewal(FitToWork, 20, Request("FIT-TO-WORK", 5)));
        Assert.Equal(CertificateRenewal.InProgress, Renewal(Medical, 20, Request("PERIODIC", 5)));
        Assert.Equal(CertificateRenewal.InProgress, Renewal(Vaccination, 20, Request("VACCINATION", 5)));
        Assert.Equal(CertificateRenewal.NotStarted, Renewal(Vaccination, 20, Request("PEME", 5)));
    }

    [Theory]
    [InlineData(MedicalRequestStage.Draft, CertificateRenewal.NotStarted)]
    [InlineData(MedicalRequestStage.PendingApproval, CertificateRenewal.InProgress)]
    [InlineData(MedicalRequestStage.ForReview, CertificateRenewal.InProgress)]
    [InlineData(MedicalRequestStage.Completed, CertificateRenewal.NotStarted)]
    [InlineData(MedicalRequestStage.Rejected, CertificateRenewal.NotStarted)]
    [InlineData(MedicalRequestStage.Cancelled, CertificateRenewal.NotStarted)]
    public void OnlyAnOpenRequest_Counts(MedicalRequestStage stage, CertificateRenewal expected) =>
        Assert.Equal(expected, Renewal(Medical, 20, Request("PEME", 5, stage)));

    [Fact]
    public void TheBestRequest_Counts()
    {
        WorkforceRequest passed = Request("PEME", -5, id: 1), late = Request("PEME", 30, id: 2), soon = Request("PEME", 10, id: 3), sooner = Request("PERIODIC", 5, id: 4);

        Assert.Equal(new CertificateRenewalResult(CertificateRenewal.InProgress, sooner), Row(Medical, 20, passed, late, soon, sooner).Renewal);
        Assert.Equal(new CertificateRenewalResult(CertificateRenewal.WontFinishInTime, late), Row(Medical, 20, passed, late).Renewal);
        Assert.Equal(new CertificateRenewalResult(CertificateRenewal.WontFinishInTime, passed), Row(Medical, 20, passed).Renewal);
        Assert.Same(CertificateRenewalResult.NotStarted, Row(Medical, 20).Renewal);
    }

    [Fact]
    public void WhatCantBeRenewed_ShowsNone()
    {
        Assert.Null(Row(Vaccination, null, Request("VACCINATION", 5)).Renewal); // Doesn't expire.
        Assert.Null(Row(Other, 20, Request("OTHER", 5)).Renewal);
        Assert.Equal(CertificateRenewal.NotStarted, Renewal(DrugTest, 20, [.. StandardLookups.Purposes.Select(p => Request(p.Code, 5))]));
    }

    // ---- To renew and the other periods ----

    [Theory]
    [InlineData(-400, true, false)]
    [InlineData(-1, true, false)]
    [InlineData(0, true, false)]
    [InlineData(30, true, false)]
    [InlineData(31, true, true)]
    [InlineData(60, true, true)]
    [InlineData(61, false, true)]
    [InlineData(90, false, true)]
    [InlineData(91, false, false)]
    [InlineData(null, false, false)]
    public void ThePeriods_IncludeTheirLastDay(int? expiry, bool toRenew, bool next)
    {
        var row = Row(Vaccination, expiry);

        Assert.Equal(toRenew, CertificateRenewalRules.IsToRenew(row, Today));
        Assert.Equal(next, CertificateRenewalRules.IsNext(row, Today));
        Assert.False(CertificateRenewalRules.IsBeingRenewed(row, Today));
    }

    [Fact]
    public void ARenewalInTime_TakesItOffToRenew_AndALateOneDoesNot()
    {
        CrewCertificateRow renewed = Row(Medical, 20, Request("PEME", 20)), late = Row(Medical, 20, Request("PEME", 21));

        Assert.False(CertificateRenewalRules.IsToRenew(renewed, Today));
        Assert.True(CertificateRenewalRules.IsBeingRenewed(renewed, Today));
        Assert.True(CertificateRenewalRules.IsToRenew(late, Today));
        Assert.False(CertificateRenewalRules.IsBeingRenewed(late, Today));
        Assert.False(CertificateRenewalRules.IsBeingRenewed(Row(Medical, 91, Request("PEME", 5)), Today));
    }

    [Fact]
    public void NeitherAMissing_NorAnUnneededOne_IsToRenew()
    {
        Assert.DoesNotContain(Rows([]), r => CertificateRenewalRules.IsToRenew(r, Today));
        Assert.False(CertificateRenewalRules.IsToRenew(Row(SpecialExam, 5), Today));
        Assert.False(CertificateRenewalRules.IsToRenew(Row(DrugTest, 5), Today)); // Only to be confirmed.
    }

    // ---- What a viewer sees ----

    [Fact]
    public void WithoutRecordAccess_OneThatIsntRequired_IsLeftOut()
    {
        CrewCertificate[] held = [Held(Medical, 20), Held(DrugTest, 20), Held(SpecialExam, 20), Held(Other, 20), Held(Other, 40)];

        Assert.Equal([Medical, FitToWork, Vaccination, DrugTest], Rows(held, canViewRecords: false).Select(r => r.Type.Id));
        Assert.Equal([Medical, FitToWork, Vaccination, DrugTest, SpecialExam, Other, Other], Rows(held).Select(r => r.Type.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AProblem_ReadsLikeHavingNone_ForEveryone(bool canViewRecords)
    {
        IReadOnlyList<ResolvedRequirement> required = [new(DrugTest, IsCritical: true, Applies: true)];
        IReadOnlyList<CrewCertificateRow> Read(IReadOnlyList<ResolvedRequirement> needs, params CrewCertificate[] held) =>
            CertificateRenewalRules.RowsFor(CrewCompliance.Lines(held, needs, Today), [], TypesById, canViewRecords, Today);

        var problem = Held(DrugTest, 20, CertificateOutcome.NotAcceptable);
        Assert.Equal(Read(required), Read(required, problem));
        Assert.Equal(CertificateStatus.Missing, Assert.Single(Read(required, problem)).Status);
        Assert.Equal(Read(Requirements), Read(Requirements, problem)); // To be confirmed.
        Assert.Empty(Read([], problem));
    }

    [Fact]
    public void OneToBeConfirmed_IsListedOnlyWhenTheyHaveIt()
    {
        Assert.False(Rows([]).Single(r => r.Type.Id == DrugTest).IsListed);
        Assert.False(Rows([Held(DrugTest, 20, CertificateOutcome.NotAcceptable)]).Single(r => r.Type.Id == DrugTest).IsListed);
        Assert.True(Row(DrugTest, 20).IsListed);
        Assert.True(Rows([]).Single(r => r.Type.Id == Medical).IsListed);
    }

    // ---- The purpose a renewal starts with ----

    [Theory]
    [InlineData("MEDICAL_CERTIFICATE", RecordPurpose.Peme, "PEME")]
    [InlineData("MEDICAL_CERTIFICATE", null, "PERIODIC")]
    [InlineData("FIT_TO_WORK_CLEARANCE", RecordPurpose.Periodic, "PERIODIC")]
    [InlineData("VACCINATION", RecordPurpose.Peme, "VACCINATION")]
    [InlineData("SPECIAL_EXAM", RecordPurpose.Peme, "DIAGNOSTIC")]
    [InlineData("OTHER", null, "OTHER")]
    [InlineData("DRUG_ALCOHOL_TEST", RecordPurpose.Peme, null)]
    public void TheCertificate_DecidesThePurpose(string type, RecordPurpose? record, string? expected) =>
        Assert.Equal(expected, RenewalRules.PurposeCodeFor(type, record));

    [Fact]
    public void ThePurpose_AlwaysGivesTheCertificate_AndIsMissingOnlyWhenNoneDoes()
    {
        foreach (var type in Types)
        {
            var given = StandardLookups.Purposes.Any(p => FinalizedRecords.CertificateTypesFor(p.Code).Contains(type.Code));
            var purpose = RenewalRules.PurposeCodeFor(type.Code, null);

            Assert.Equal(given, purpose is not null);
            Assert.True(purpose is null || FinalizedRecords.CertificateTypesFor(purpose).Contains(type.Code), type.Code);
        }
    }
}
