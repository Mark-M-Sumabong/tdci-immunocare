namespace ImmunoCare.Domain.Medical;

/// <summary>
/// What a package inclusion is (medical-request-detail.md, S4). Stored by name: never rename a value. Everything but
/// <see cref="Deliverable"/> is a procedure the clinic performs and is copied onto the request at confirmation.
/// </summary>
public enum ProcedureKind
{
    Examination,
    Laboratory,
    Imaging,

    /// <summary>For example an ECG.</summary>
    Diagnostic,

    DrugTest,

    /// <summary>The clinician's Fit-to-Work evaluation, done once the other results are in.</summary>
    Evaluation,

    /// <summary>Something the clinic hands over, such as a certificate or the digital results: not a procedure.</summary>
    Deliverable,
}

/// <summary>
/// Where a request's procedure stands. Stored by name: never rename a value. The Medical Examination task adds
/// InProgress, Completed, Waived and NotRequired.
/// </summary>
public enum ProcedureStatus
{
    /// <summary>Waits for other results first (the Fit-to-Work evaluation).</summary>
    Pending,

    /// <summary>Booked with the clinic's confirmed appointment.</summary>
    Scheduled,
}
