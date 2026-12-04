using ImmunoCare.Application.Dashboard;
using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.Dashboard;

/// <summary>Every stored value must have a label, and keys must stay the ones the frontend expects.</summary>
public sealed class DashboardLabelsTests
{
    [Fact]
    public void EveryAppointmentType_HasALabel() =>
        Assert.All(Enum.GetValues<AppointmentType>(), type => Assert.NotEmpty(DashboardLabels.AppointmentType(type)));

    [Fact]
    public void CaseStatuses_UseFrontendKeys() =>
        Assert.Equal(
            ["pending-results", "for-renewal", "in-process", "for-review"],
            Enum.GetValues<MedicalCaseStatus>().Select(DashboardLabels.CaseStatus));

    [Fact]
    public void ComplianceKeys_UseFrontendKeys() =>
        Assert.Equal(
            ["peme", "certificate", "vaccination", "training"],
            Enum.GetValues<CertificateType>().Select(type => DashboardLabels.Compliance(type).Key));

    [Fact]
    public void RequestTypeKeys_UseFrontendKeys() =>
        Assert.Equal(
            ["peme", "fit-to-work", "periodic", "special", "others"],
            Enum.GetValues<MedicalRequestType>().Select(type => DashboardLabels.RequestType(type).Key));
}
