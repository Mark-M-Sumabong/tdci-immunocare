using ImmunoCare.Application.Authentication;

namespace ImmunoCare.UnitTests.Authentication;

public sealed class PasswordPolicyTests
{
    private const string Email = "alice.reyes@demo.example";

    [Theory]
    [InlineData("correct horse battery staple")]
    [InlineData("Tr0ub4dor&3xyz")]
    [InlineData("mga bituin sa langit 2026")]
    public void LongPasswords_AreAccepted(string password) =>
        Assert.Empty(PasswordPolicy.Check(password, Email));

    [Fact]
    public void ShortPassword_IsRejected() =>
        Assert.Contains("Use at least 12 characters.", PasswordPolicy.Check("Short1!", Email));

    [Fact]
    public void VeryLongPassword_IsRejected() =>
        Assert.Contains("Use at most 128 characters.", PasswordPolicy.Check(new string('x', 120) + "abcdefghij", Email));

    [Fact]
    public void RepetitivePassword_IsRejected() =>
        Assert.Contains("Use a less repetitive password.", PasswordPolicy.Check("aaaaaaaaaaaaaaaa", Email));

    [Fact]
    public void PasswordContainingTheEmailName_IsRejected() =>
        Assert.Contains(
            "Do not include your email name in the password.",
            PasswordPolicy.Check("my name is Alice.Reyes!", Email));
}
