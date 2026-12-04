namespace ImmunoCare.Domain.Medical;

/// <summary>Workflow stages of a medical request, in order.</summary>
public enum MedicalRequestStage
{
    /// <summary>Raised by HR or crewing, not yet booked.</summary>
    Requested,

    /// <summary>Booked with a clinic.</summary>
    Scheduled,

    /// <summary>Exam done; tests or results pending.</summary>
    InProgress,

    /// <summary>Results waiting for HR or medical review.</summary>
    ForReview,

    /// <summary>Reviewed and closed; crew cleared.</summary>
    Completed,
}
