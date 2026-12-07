namespace ImmunoCare.Domain.Medical;

/// <summary>
/// Lifecycle of a medical request, in order. The API calls this the request's "status".
/// Stored by name: new values can be added anywhere, but never rename one.
/// </summary>
public enum MedicalRequestStage
{
    /// <summary>Being prepared in the Create Medical Request wizard; not submitted, and not counted on the dashboard.</summary>
    Draft,

    /// <summary>Raised by HR or crewing (submitted), not yet booked.</summary>
    Requested,

    /// <summary>Booked with a clinic.</summary>
    Scheduled,

    /// <summary>Exam done; tests or results pending.</summary>
    InProgress,

    /// <summary>Results waiting for HR or medical review.</summary>
    ForReview,

    /// <summary>Reviewed and closed; crew cleared.</summary>
    Completed,

    /// <summary>Withdrawn or discarded (section 14.3). Nothing sets it yet; cancelling comes with its own workflow.</summary>
    Cancelled,
}
