using System.Text.Json;
using ImmunoCare.Application.Abstractions;
using ImmunoCare.Application.Authorization;
using ImmunoCare.Application.CrewRecords;
using ImmunoCare.Domain.CrewRecords;
using static ImmunoCare.UnitTests.CrewRecords.CrewRecordWorld;

namespace ImmunoCare.UnitTests.CrewRecords;

/// <summary>What each access level reads (crew-medical-records.md, decision 5): restricted fields are absent from the JSON.</summary>
public sealed class CrewRecordAccessTests
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private sealed class Granted(params string[] codes) : ICurrentPermissions
    {
        public bool Has(string permission) => codes.Contains(permission);
    }

    private static CrewRecordAccess Access(params string[] codes) => CrewRecordAccess.Of(new Granted(codes));

    private static readonly CrewRecordAccess StatusOnly = Access(Permissions.CrewRecordsView);
    private static readonly CrewRecordAccess Clinical = Access(Permissions.CrewRecordsView, Permissions.CrewRecordsViewClinical);

    [Fact]
    public void ClinicalAccess_IsItsOwnPermission_AndNeedsTheView()
    {
        Assert.False(Access(Permissions.CrewRecordsView, Permissions.CrewRecordsEdit, Permissions.MedicalRequestsViewClinicalDocuments).Clinical);
        Assert.False(Access(Permissions.CrewRecordsViewClinical).Clinical);
        Assert.True(Clinical.Clinical);
    }

    [Fact]
    public void ACertificate_HasNoClinicalFields_ForAStatusOnlyUser()
    {
        var certificate = Certificate(Medical, Today.AddDays(-5), Today.AddDays(300), "SECRET-1");
        certificate.Issuer = "Secret Clinic";
        var lines = CrewCompliance.Lines([certificate], [new ResolvedRequirement(Medical, true, true)], Today);

        var status = JsonSerializer.Serialize(CertificateLineView.For(lines, Types, StatusOnly), Web);
        var clinical = JsonSerializer.Serialize(CertificateLineView.For(lines, Types, Clinical), Web);

        Assert.Equal(
            """[{"typeCode":"MEDICAL_CERTIFICATE","typeName":"Medical Certificate","status":"valid","issuedOn":"2026-12-24","expiresOn":"2027-10-25","required":true,"critical":true,"toBeConfirmed":false}]""",
            status);
        Assert.Contains("SECRET-1", clinical, StringComparison.Ordinal);
        Assert.Contains("Secret Clinic", clinical, StringComparison.Ordinal);
    }

    [Fact]
    public void ACertificateWithAProblem_ReadsExactlyLikeHavingNone()
    {
        var positive = Certificate(DrugTest, outcome: CertificateOutcome.NotAcceptable);
        ResolvedRequirement[] needed = [new(DrugTest, true, true)];
        string Json(CrewCertificate[] held, ResolvedRequirement[] requirements, CrewRecordAccess access) =>
            JsonSerializer.Serialize(CertificateLineView.For(CrewCompliance.Lines(held, requirements, Today), Types, access), Web);

        Assert.Equal(Json([], needed, StatusOnly), Json([positive], needed, StatusOnly));
        Assert.Equal("[]", Json([positive], [], StatusOnly));
        Assert.Contains("\"hasProblem\":true", Json([positive], [], Clinical), StringComparison.Ordinal);

        // Nor does a second certificate of a type that allows several give it away.
        var bad = Certificate(Other, outcome: CertificateOutcome.NotAcceptable);
        var good = Certificate(Other);
        Assert.Equal(Json([good], [], StatusOnly), Json([good, bad], [], StatusOnly));
    }

    [Fact]
    public async Task AClinicalTab_IsOnlyRestricted_AndItsRowsAreNeverRead()
    {
        var reads = 0;
        Task<IReadOnlyList<string>> Read()
        {
            reads++;
            return Task.FromResult<IReadOnlyList<string>>(["Hypertension"]);
        }

        Assert.Equal("""{"restricted":true}""", JsonSerializer.Serialize(await ClinicalTabView<string>.OfAsync(StatusOnly, Read), Web));
        Assert.Equal(0, reads);
        Assert.Equal("""{"restricted":false,"items":["Hypertension"]}""", JsonSerializer.Serialize(await ClinicalTabView<string>.OfAsync(Clinical, Read), Web));
    }

    [Fact]
    public void TheNewPermissions_AreGrantedToTheMedicalOfficerOnly()
    {
        // The three grants approved 2026-12-29 (crew-medical-records.md, Q13).
        string[] added = [Permissions.CrewRecordsViewClinical, Permissions.CrewRecordsRequestUpdate, Permissions.CrewRecordsExport];

        Assert.All(added, code => Assert.True(Permissions.IsKnown(code)));
        Assert.All(added, code => Assert.Equal(
            [SystemRoles.Administrator, SystemRoles.MedicalOfficer],
            SystemRoles.All.Where(r => r.Permissions.Contains(code)).Select(r => r.Code).Order()));
    }
}
