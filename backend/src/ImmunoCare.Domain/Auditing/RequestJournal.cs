namespace ImmunoCare.Domain.Auditing;

// The request activity journal behind the Audit Trail tab (medical-request-audit-communication.md, A1 to A4).

/// <summary>The Audit Trail's action categories (A2), in the filter's order.</summary>
public enum RequestEventCategory
{
    Request,
    Approval,
    Scheduling,
    Examination,
    Results,
    Documents,
    Cost,
    Communication,

    /// <summary>Change requests and escalations (medical-request-actions.md, Part 2).</summary>
    Actions,
    Access,
    System,
}

/// <summary>How an event is shown to each viewer (A2).</summary>
public enum EventSensitivity
{
    /// <summary>Shown to every viewer of the tab.</summary>
    Standard,

    /// <summary>Generic text, without parameters, unless the viewer can see the outcome or clinical data.</summary>
    Clinical,

    /// <summary>Absent unless the viewer holds ViewCost.</summary>
    Financial,
}

/// <summary>The app an action came through (A1.1): from the token's OIDC client, never from a request header.</summary>
public enum EventChannel
{
    WebPortal,
    System,
    ClinicPortal,
    MobileApp,
    Api,
}

/// <summary>Who a recorded message speaks for (Part B, B1); stored on the journal for "Recorded on behalf of".</summary>
public enum ExternalContactKind
{
    ClinicContact,
    CrewMember,
}

/// <summary>How a message came in (Part B, B1).</summary>
public enum MessageSource
{
    Portal,
    Email,
    Phone,
    InPerson,
    System,
}

/// <summary>
/// One thing that happened to a medical request (A1), written by the command in its own transaction, or by the access
/// log writer for reads. Append-only (the database refuses updates and deletes) and chained per client (A4).
/// </summary>
/// <remarks>
/// Not an <c>AuditableEntity</c>: a log has no changes of its own, and it is left out of the change history. Not
/// client-filtered by the query filter either; readers select the current client's rows explicitly, as for
/// <see cref="AccessLog"/>.
/// </remarks>
public sealed class MedicalRequestEvent
{
    public const int ActionCodeMaxLength = 80;
    public const int ActorRolesMaxLength = 400;
    public const int SearchTextMaxLength = 1000;
    public const int SourceKeyMaxLength = 40;

    public long Id { get; set; }

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    /// <summary>1, 2, 3, … per client, without gaps: the chain's order (A4).</summary>
    public long ChainSeq { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>One of <c>RequestEventCodes</c>.</summary>
    public required string ActionCode { get; set; }

    public RequestEventCategory Category { get; set; }

    public EventSensitivity Sensitivity { get; set; }

    /// <summary>
    /// A JSON object of safe values only: ids, codes, dates, counts and field keys. Never free text, a person's name, a
    /// file name, a result or a note (A1).
    /// </summary>
    public required string Parameters { get; set; }

    /// <summary>Lower-case text the search matches (A6): the English label and the Standard parameters' display values.</summary>
    public required string SearchText { get; set; }

    /// <summary>Null for the system.</summary>
    public int? ActorUserId { get; set; }

    /// <summary>The actor's role names when it happened, comma-separated; null for the system.</summary>
    public string? ActorRoles { get; set; }

    public EventChannel Channel { get; set; }

    public ExternalContactKind? OnBehalfOfKind { get; set; }

    public int? OnBehalfOfId { get; set; }

    public MessageSource? Source { get; set; }

    /// <summary>Rebuilt from the older history tables (A1.2); its roles are the actor's roles at the backfill.</summary>
    public bool Backfilled { get; set; }

    /// <summary>
    /// The history row this event was projected from, e.g. <c>status:123</c> or <c>edit:45</c>; unique per client. Live
    /// writes and the backfill use the same key, so neither ever records a change twice. Null for events that have no
    /// history row of their own (reads, Part B's communication).
    /// </summary>
    public string? SourceKey { get; set; }

    /// <summary>SHA-256 of the previous row in the client's chain; 32 zero bytes for the first.</summary>
    public required byte[] PrevHash { get; set; }

    /// <summary>SHA-256 of this row's content and <see cref="PrevHash"/> (<see cref="EventChain.HashOf"/>).</summary>
    public required byte[] Hash { get; set; }
}

/// <summary>One version of a request's data (A3): v1.0 at submission, then +0.1 per data change. Append-only.</summary>
public sealed class MedicalRequestVersion
{
    public const int ChangeKeyMaxLength = 40;
    public const int FieldsMaxLength = 400;

    public long Id { get; set; }

    public int ClientId { get; set; }

    public int MedicalRequestId { get; set; }

    public int Major { get; set; }

    public int Minor { get; set; }

    /// <summary>One of <c>RequestVersionChanges</c>.</summary>
    public required string ChangeKey { get; set; }

    /// <summary>The changed field keys, comma-separated (e.g. <c>priority,remarks</c>); empty when the change names none.</summary>
    public required string Fields { get; set; }

    public int? ActorUserId { get; set; }

    public DateTimeOffset OccurredAt { get; set; }

    /// <summary>The history row the version was taken from, e.g. <c>edit:45</c>; unique per request.</summary>
    public required string SourceKey { get; set; }

    public bool Backfilled { get; set; }
}

/// <summary>Why an integrity check failed (A4).</summary>
public enum IntegrityFailureKind
{
    /// <summary>A row's content no longer matches its hash.</summary>
    Changed,

    /// <summary>A sequence number is missing: a row was deleted.</summary>
    Missing,

    /// <summary>A row's previous hash doesn't match the row before it: rows were moved or replaced.</summary>
    OutOfOrder,
}

public enum IntegrityOutcome
{
    Verified,
    Failed,
}

/// <summary>One run of the integrity check over a client's chain (A4). Append-only.</summary>
public sealed class AuditIntegrityCheck
{
    public long Id { get; set; }

    public int ClientId { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset FinishedAt { get; set; }

    public IntegrityOutcome Outcome { get; set; }

    public long RecordsChecked { get; set; }

    /// <summary>The last sequence number checked; 0 for an empty chain.</summary>
    public long HeadSeq { get; set; }

    /// <summary>The last hash checked; null for an empty chain.</summary>
    public byte[]? HeadHash { get; set; }

    public long? FailedSeq { get; set; }

    public IntegrityFailureKind? FailureKind { get; set; }

    /// <summary>Null when the system ran it.</summary>
    public int? RunBy { get; set; }
}
