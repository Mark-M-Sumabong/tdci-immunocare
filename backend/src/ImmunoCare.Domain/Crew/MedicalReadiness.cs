namespace ImmunoCare.Domain.Crew;

/// <summary>Overall medical status of a crew member.</summary>
public enum MedicalReadiness
{
    /// <summary>Cleared and fit for duty.</summary>
    Ready,

    /// <summary>A medical process (exam, tests, review) is running.</summary>
    InProcess,

    /// <summary>Something is missing or expired and needs action.</summary>
    ForAction,
}
