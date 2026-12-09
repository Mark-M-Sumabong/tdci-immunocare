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
/// Where a request's procedure stands (S4, M4). Stored by name: never rename a value. Never a result: findings stay
/// in the clinic's reports.
/// </summary>
public enum ProcedureStatus
{
    /// <summary>Waits for other results first (the Fit-to-Work evaluation).</summary>
    Pending,

    /// <summary>Booked with the clinic's confirmed appointment.</summary>
    Scheduled,

    /// <summary>Started at the clinic (Medical Examination, M4).</summary>
    InProgress,

    /// <summary>Done at the clinic, with when.</summary>
    Completed,

    /// <summary>A required procedure the clinic didn't do, with a reason code.</summary>
    Waived,

    /// <summary>A conditional ("if required") procedure that wasn't needed.</summary>
    NotRequired,
}

public static class ProcedureStatuses
{
    /// <summary>Nothing more is expected of the procedure at the clinic: Completed, Waived or Not Required (M8).</summary>
    public static bool IsFinished(ProcedureStatus status) =>
        status is ProcedureStatus.Completed or ProcedureStatus.Waived or ProcedureStatus.NotRequired;

    /// <summary>The statuses Update Progress may set (M4). The Fit-to-Work evaluation is recorded with the results.</summary>
    public static readonly IReadOnlyList<ProcedureStatus> Settable =
        [ProcedureStatus.Scheduled, ProcedureStatus.InProgress, ProcedureStatus.Completed, ProcedureStatus.Waived, ProcedureStatus.NotRequired];
}
