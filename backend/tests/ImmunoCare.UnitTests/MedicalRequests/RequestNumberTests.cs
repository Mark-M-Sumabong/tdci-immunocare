using ImmunoCare.Domain.Medical;

namespace ImmunoCare.UnitTests.MedicalRequests;

public sealed class RequestNumberTests
{
    [Theory]
    [InlineData(2026, 1, "MR-2026-000001")]
    [InlineData(2026, 123, "MR-2026-000123")]
    [InlineData(2027, 999_999, "MR-2027-999999")]
    [InlineData(2027, 1_000_000, "MR-2027-1000000")]
    public void Format_PadsTheSequenceToSixDigits_AndKeepsCountingPastThem(int year, long sequence, string expected)
    {
        Assert.Equal(expected, RequestNumber.Format(year, sequence));
        Assert.True(RequestNumber.IsValid(expected));
    }

    [Theory]
    [InlineData(2026, 0)]
    [InlineData(1999, 1)]
    [InlineData(10_000, 1)]
    public void Format_RefusesImpossibleValues(int year, long sequence) =>
        Assert.ThrowsAny<ArgumentOutOfRangeException>(() => RequestNumber.Format(year, sequence));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("MR-2026-123")]
    [InlineData("mr-2026-000123")]
    [InlineData("MR-26-000123")]
    [InlineData("MR-2026-000123 ")]
    [InlineData("MR-2026-00012A")]
    public void IsValid_RefusesAnythingElse(string? value) => Assert.False(RequestNumber.IsValid(value));
}
