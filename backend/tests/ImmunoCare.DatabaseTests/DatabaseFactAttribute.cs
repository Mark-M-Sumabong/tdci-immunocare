namespace ImmunoCare.DatabaseTests;

/// <summary>
/// A test against a real PostgreSQL server. Skipped when <see cref="TestDatabase.ServerVariable"/> is not set
/// (a developer machine without a test server), unless <see cref="TestDatabase.RequireVariable"/> is "true":
/// CI sets both, so there a missing server fails the build instead of silently skipping.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DatabaseFactAttribute : FactAttribute
{
    public DatabaseFactAttribute()
    {
        if (TestDatabase.ServerConnectionString is null && !TestDatabase.Required)
        {
            Skip = $"Set {TestDatabase.ServerVariable} to run tests against a real PostgreSQL (see docs/modules/module-13a-database-foundation.md).";
        }
    }
}

/// <summary><see cref="DatabaseFactAttribute"/> for a test with several sets of data.</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class DatabaseTheoryAttribute : TheoryAttribute
{
    public DatabaseTheoryAttribute()
    {
        Skip = new DatabaseFactAttribute().Skip;
    }
}
