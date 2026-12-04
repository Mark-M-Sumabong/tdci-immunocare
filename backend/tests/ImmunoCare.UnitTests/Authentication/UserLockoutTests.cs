using ImmunoCare.Domain.Users;

namespace ImmunoCare.UnitTests.Authentication;

public sealed class UserLockoutTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 8, 0, 0, TimeSpan.Zero);

    private static User NewUser() => new()
    {
        Email = "alice@demo.example",
        NormalizedEmail = User.NormalizeEmail("alice@demo.example"),
        DisplayName = "Alice Reyes",
    };

    [Fact]
    public void FourWrongPasswords_DoNotLock()
    {
        var user = NewUser();
        for (var i = 0; i < User.MaxFailedLogins - 1; i++)
        {
            user.RecordFailedLogin(Now);
        }

        Assert.False(user.IsLockedOut(Now));
        Assert.Equal(4, user.FailedLoginCount);
    }

    [Fact]
    public void FifthWrongPassword_LocksForFifteenMinutes()
    {
        var user = NewUser();
        for (var i = 0; i < User.MaxFailedLogins; i++)
        {
            user.RecordFailedLogin(Now);
        }

        Assert.True(user.IsLockedOut(Now));
        Assert.True(user.IsLockedOut(Now.AddMinutes(14)));
        Assert.False(user.IsLockedOut(Now.AddMinutes(15)));
    }

    [Fact]
    public void AfterLockoutEnds_CountingStartsAgain()
    {
        var user = NewUser();
        for (var i = 0; i < User.MaxFailedLogins; i++)
        {
            user.RecordFailedLogin(Now);
        }

        user.RecordFailedLogin(Now.AddMinutes(20));

        Assert.False(user.IsLockedOut(Now.AddMinutes(20)));
        Assert.Equal(1, user.FailedLoginCount);
    }

    [Fact]
    public void SuccessfulLogin_ClearsFailuresAndRecordsTime()
    {
        var user = NewUser();
        user.RecordFailedLogin(Now);
        user.RecordFailedLogin(Now);

        user.RecordSuccessfulLogin(Now);

        Assert.Equal(0, user.FailedLoginCount);
        Assert.Null(user.LockoutEndsAt);
        Assert.Equal(Now, user.LastLoginAt);
    }

    [Theory]
    [InlineData(" Alice@Demo.Example ", "ALICE@DEMO.EXAMPLE")]
    [InlineData("alice@demo.example", "ALICE@DEMO.EXAMPLE")]
    public void Email_IsNormalizedForLookups(string email, string expected) =>
        Assert.Equal(expected, User.NormalizeEmail(email));

    [Fact]
    public void Unlock_EndsTheLockoutAndStartsANewCount()
    {
        var user = NewUser();
        for (var i = 0; i < User.MaxFailedLogins; i++)
        {
            user.RecordFailedLogin(Now);
        }

        user.Unlock();

        Assert.False(user.IsLockedOut(Now));
        Assert.Equal(0, user.FailedLoginCount);
        user.RecordFailedLogin(Now);
        Assert.False(user.IsLockedOut(Now));
    }
}
