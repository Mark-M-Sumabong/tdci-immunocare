using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.CrewRecords;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>When a crew member can be cleared, until when, and what a clearance can become (crew-medical-records.md, E6).</summary>
public sealed class DeploymentClearanceRulesTests
{
    private static readonly DateOnly Today = new(2031, 6, 16);
    private static readonly DateTimeOffset Now = new(2031, 6, 16, 1, 0, 0, TimeSpan.Zero);
    private static readonly CrewRecordFacts Fit = new(CrewMedicalStatus.FitToWork, false, false, Today.AddDays(200), Today.AddDays(100), Today.AddDays(100), null);
    private static readonly ClearanceSignatory Signatory = new("Omar Officer", "Company Medical Officer");

    private static DeploymentClearance Draft() => new()
    {
        ClientId = 1, CrewMemberId = 8, CreatedBy = 5, ApproverId = 6, Vessel = "MV Test", JoinDate = Today.AddDays(10), ValidFrom = Today, ValidUntil = Today.AddDays(90),
    };

    private static DeploymentClearance Issued(bool withRestrictions = false)
    {
        var clearance = Draft();
        clearance.Restrictions = withRestrictions ? "No heights" : null;
        clearance.Submit(withRestrictions, Now);
        clearance.Approve(6, Signatory, Now);
        clearance.Issue("DCL-2031-000001", "ABCDEFGH12345678", 5, Now);
        return clearance;
    }

    [Fact]
    public void OnlyAFitCrewMember_WithEveryRequiredCertificate_IsReady()
    {
        Assert.True(DeploymentClearanceRules.IsReady(Fit, Today));
        Assert.True(DeploymentClearanceRules.IsReady(Fit with { MedicalStatus = CrewMedicalStatus.FitWithRestrictions }, Today));
        Assert.True(DeploymentClearanceRules.IsReady(Fit with { CriticalExpiry = Today, NonCriticalExpiry = null }, Today));

        foreach (var status in new[] { CrewMedicalStatus.Unfit, CrewMedicalStatus.PendingUpdate, CrewMedicalStatus.NoRecord })
        {
            Assert.False(DeploymentClearanceRules.IsReady(Fit with { MedicalStatus = status }, Today));
        }

        // Also what isn't critical blocks, and the reason says so.
        (CrewRecordFacts Facts, string Reason)[] blocked =
        [
            (Fit with { CriticalMissing = true }, ReadinessReasons.CertificateMissing),
            (Fit with { NonCriticalMissing = true }, ReadinessReasons.CertificateMissing),
            (Fit with { CriticalExpiry = Today.AddDays(-1) }, ReadinessReasons.CertificateExpired),
            (Fit with { NonCriticalExpiry = Today.AddDays(-1) }, ReadinessReasons.CertificateExpired),
        ];
        Assert.All(blocked, b => Assert.Equal((false, b.Reason), (DeploymentClearanceRules.IsReady(b.Facts, Today), DeploymentClearanceRules.ReasonOf(b.Facts, Today))));
        Assert.Equal(ReadinessReasons.Ready, DeploymentClearanceRules.ReasonOf(Fit, Today));
    }

    [Fact]
    public void ValidUntil_EndsWithTheEarliestCertificate_OrTheCompanysLimit()
    {
        Assert.Equal(Today.AddDays(100), DeploymentClearanceRules.LatestValidUntil(Fit, Today, 12));
        Assert.Equal(Today.AddDays(200), DeploymentClearanceRules.LatestValidUntil(Fit with { NonCriticalExpiry = null }, Today, 12));
        Assert.Equal(Today.AddMonths(3), DeploymentClearanceRules.LatestValidUntil(Fit, Today, 3));
        Assert.Equal(Today.AddMonths(12), DeploymentClearanceRules.LatestValidUntil(Fit with { CriticalExpiry = null, NonCriticalExpiry = null }, Today, 12));

        IEnumerable<string> Wrong(Action<DeploymentClearance> change)
        {
            var clearance = Draft();
            change(clearance);
            var errors = new FieldErrors();
            DeploymentClearanceRules.CheckDates(clearance, Fit, 12, Today, errors);
            return errors.ToDictionary().Keys.Order();
        }

        Assert.Empty(Wrong(c => c.ValidUntil = Today.AddDays(100)));
        Assert.Equal(["validUntil"], Wrong(c => c.ValidUntil = Today.AddDays(101)));
        Assert.Equal(["validUntil"], Wrong(c => c.ValidUntil = Today.AddDays(-1)));
        Assert.Equal(["validFrom"], Wrong(c => c.ValidFrom = Today.AddDays(-1)));
        Assert.Equal(["endDate"], Wrong(c => c.EndDate = Today.AddDays(9)));
        Assert.Empty(Wrong(c => c.ValidFrom = c.ValidUntil = null));
    }

    [Fact]
    public void ASubmission_NeedsEveryField_AndTheRestrictionsWhenThereAreSome()
    {
        var errors = new FieldErrors();
        DeploymentClearanceRules.CheckComplete(new DeploymentClearance(), withRestrictions: true, errors);
        Assert.Equal(["approverId", "joinDate", "restrictions", "validFrom", "validUntil", "vessel"], errors.ToDictionary().Keys.Order());
        Assert.Throws<InvalidOperationException>(() => new DeploymentClearance().Submit(false, Now));
        Assert.Throws<InvalidOperationException>(() => Draft().Submit(withRestrictions: true, Now));
    }

    [Fact]
    public void AnIssuedClearance_StopsBeingValid_WhenItEnds_IsRevoked_OrTheCrewMemberIsNoLongerReady()
    {
        DeploymentClearanceValidity? Of(DeploymentClearance clearance, CrewRecordFacts? facts, DateOnly on) => DeploymentClearanceRules.ValidityOf(clearance, facts, on);
        var restricted = Fit with { MedicalStatus = CrewMedicalStatus.FitWithRestrictions };

        Assert.Null(Of(Draft(), Fit, Today));
        Assert.Equal(DeploymentClearanceValidity.Valid, Of(Issued(), Fit, Today.AddDays(90)));
        Assert.Equal(DeploymentClearanceValidity.Expired, Of(Issued(), Fit, Today.AddDays(91)));
        Assert.Equal(DeploymentClearanceValidity.NotYetValid, Of(Issued(), Fit, Today.AddDays(-1)));
        Assert.Equal(DeploymentClearanceValidity.NotValid, Of(Issued(), Fit with { MedicalStatus = CrewMedicalStatus.Unfit }, Today));
        Assert.Equal(DeploymentClearanceValidity.NotValid, Of(Issued(), null, Today));

        // One without restrictions doesn't cover somebody who has some now; the other way round it does.
        Assert.Equal(DeploymentClearanceValidity.NotValid, Of(Issued(), restricted, Today));
        Assert.Equal(DeploymentClearanceValidity.Valid, Of(Issued(withRestrictions: true), Fit, Today));

        var revoked = Issued();
        revoked.Revoke("other", "note", 6, Now);
        Assert.Equal(DeploymentClearanceValidity.Revoked, Of(revoked, Fit, Today.AddDays(500)));
    }

    [Fact]
    public void ItsSteps_CantBeSkipped()
    {
        var clearance = Draft();
        void Issue() => clearance.Issue("DCL-2031-000001", "ABCDEFGH12345678", 5, Now);

        Assert.Throws<InvalidOperationException>(Issue);
        clearance.Submit(false, Now);
        Assert.Throws<InvalidOperationException>(Issue);
        Assert.Throws<InvalidOperationException>(() => clearance.Approve(7, Signatory, Now));
        clearance.ApproverId = 5;
        Assert.Throws<InvalidOperationException>(() => clearance.Approve(5, Signatory, Now));
        clearance.ApproverId = 6;
        clearance.Approve(6, Signatory, Now);
        Assert.Throws<ArgumentException>(() => clearance.Issue("DCL-1", "ABCDEFGH12345678", 5, Now));
        Issue();
        Assert.Throws<InvalidOperationException>(Issue);
        Assert.Throws<InvalidOperationException>(() => clearance.Withdraw(5, Now));
        clearance.Notify(Now);
        Assert.Throws<InvalidOperationException>(() => clearance.Notify(Now));
    }

    [Theory]
    [InlineData("abcd-efgh 1234-5678", "ABCDEFGH12345678")]
    [InlineData("OILB", "011B")]
    [InlineData(null, null)]
    public void ATypedCode_IsReadGenerously(string? typed, string? code) => Assert.Equal(code, DeploymentClearanceRules.NormalizeCode(typed));

    [Fact]
    public void NoVerificationCode_HasALetterThatNormalizingChanges()
    {
        for (var i = 0; i < 500; i++)
        {
            var code = VerificationCode.New();
            Assert.Equal(code, DeploymentClearanceRules.NormalizeCode(VerificationCode.Display(code)));
        }
    }
}
