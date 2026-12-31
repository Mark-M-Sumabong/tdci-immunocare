using System.Text.Json;
using System.Text.Json.Serialization;
using ImmunoCare.Application.MedicalRequests;
using ImmunoCare.Domain.Approvals;
using ImmunoCare.Domain.Communication;
using ImmunoCare.Domain.CrewRecords;

namespace ImmunoCare.Application.CrewRecords;

// Deployment clearances (crew-medical-records.md, E6, E7 and section 12): what is asked, what the browser gets, and what the
// service needs.

// ---- What is asked ----

/// <summary>
/// The whole form, for POST {crewId}/deployment-clearances and PATCH deployment-clearances/{id}. A draft may be incomplete:
/// what is missing is only refused when it is submitted.
/// </summary>
/// <param name="Version">Needed for PATCH.</param>
/// <param name="DeploymentId">The crew member's assignment; then <paramref name="Vessel"/> and <paramref name="JoinDate"/> are taken from it.</param>
/// <param name="DeploymentType"><c>crew-change-onboarding</c>, <c>vessel-transfer</c>, <c>contract-extension</c> or <c>other</c>.</param>
/// <param name="ReplacesId">Only when starting: the issued clearance the new one replaces.</param>
public sealed record ClearanceInput(
    uint? Version = null,
    int? DeploymentId = null,
    string? DeploymentType = null,
    string? Vessel = null,
    DateOnly? JoinDate = null,
    DateOnly? EndDate = null,
    DateOnly? ValidFrom = null,
    DateOnly? ValidUntil = null,
    string? Restrictions = null,
    int? ApproverId = null,
    int? ReplacesId = null);

public sealed record ClearanceVersionInput(uint? Version);

public sealed record ClearanceDecisionInput(uint? Version, string? ReasonCode = null, string? Note = null);

/// <param name="Code">With or without its hyphens.</param>
public sealed record ClearanceVerifyInput(string? Number, string? Code);

public static class ClearanceFields
{
    public const string Version = "version";
    public const string DeploymentId = "deploymentId";
    public const string DeploymentType = "deploymentType";
    public const string Vessel = "vessel";
    public const string JoinDate = "joinDate";
    public const string EndDate = "endDate";
    public const string ValidFrom = "validFrom";
    public const string ValidUntil = "validUntil";
    public const string Restrictions = "restrictions";
    public const string ApproverId = "approverId";
    public const string ReplacesId = "replacesId";
    public const string ReasonCode = "reasonCode";
    public const string Note = "note";
    public const string Number = "number";
    public const string Code = "code";
}

/// <summary>The <c>code</c> of a 409, and of three 403s.</summary>
public static class ClearanceCodes
{
    public const string StaleVersion = "stale-version";

    /// <summary>The crew member already has a clearance that isn't issued yet.</summary>
    public const string Open = "clearance-open";

    /// <summary>A required certificate is missing or expired, or the medical status doesn't allow it.</summary>
    public const string NotReady = "not-ready";

    public const string ValidUntilTooLate = "valid-until-too-late";
    public const string ApproverNotAvailable = "approver-not-available";

    /// <summary>It isn't in the state the command needs any more.</summary>
    public const string Closed = "clearance-closed";

    public const string NotApproved = "not-approved";
    public const string AlreadyIssued = "already-issued";
    public const string AlreadyNotified = "already-notified";

    /// <summary>It is expired, revoked or not valid any more, so nobody is told to rely on it.</summary>
    public const string NotValid = "not-valid";

    public const string FileUnavailable = "file-unavailable";

    /// <summary>403.</summary>
    public const string NotApprover = "not-approver";

    /// <summary>403: only whoever asked for the clearance, or its officer.</summary>
    public const string NotYours = "not-yours";

    /// <summary>403.</summary>
    public const string OwnRequest = "own-request";
}

/// <summary>The browser's codes.</summary>
public static class ClearanceNames
{
    public const string Clearance = "clearance";
    public const string Summary = "summary";

    public static string Of(DeploymentClearanceStatus status) => status switch
    {
        DeploymentClearanceStatus.Draft => "draft",
        DeploymentClearanceStatus.PendingApproval => "pending-approval",
        DeploymentClearanceStatus.Approved => "approved",
        DeploymentClearanceStatus.Issued => "issued",
        DeploymentClearanceStatus.Rejected => "rejected",
        DeploymentClearanceStatus.Withdrawn => "withdrawn",
        _ => "revoked",
    };

    public static string Of(DeploymentType type) => type switch
    {
        DeploymentType.CrewChangeOnboarding => "crew-change-onboarding",
        DeploymentType.VesselTransfer => "vessel-transfer",
        DeploymentType.ContractExtension => "contract-extension",
        _ => "other",
    };

    public static readonly IReadOnlyDictionary<string, DeploymentType> Types =
        Enum.GetValues<DeploymentType>().ToDictionary(Of, t => t, StringComparer.OrdinalIgnoreCase);

    /// <summary>As the document prints it.</summary>
    public static string TextOf(DeploymentType type) => type switch
    {
        DeploymentType.CrewChangeOnboarding => "Crew Change – Onboarding",
        DeploymentType.VesselTransfer => "Vessel Transfer",
        DeploymentType.ContractExtension => "Contract Extension",
        _ => "Other",
    };

    public static string Of(DeploymentClearanceValidity validity) => validity switch
    {
        DeploymentClearanceValidity.Valid => "valid",
        DeploymentClearanceValidity.NotYetValid => "not-yet-valid",
        DeploymentClearanceValidity.Expired => "expired",
        DeploymentClearanceValidity.Revoked => "revoked",
        _ => "not-valid",
    };
}

// ---- What the browser gets ----

/// <summary>Whether the crew member can be cleared now. Status level.</summary>
/// <param name="Reason">A <see cref="ReadinessReasons"/> code.</param>
/// <param name="Checks">Every required certificate, and those that might be.</param>
/// <param name="CertificatesValidUntil">The earliest expiry of the required certificates; null when none expires.</param>
public sealed record ClearanceChecksView(bool Ready, bool WithRestrictions, string Reason, IReadOnlyList<CertificateLineView> Checks, DateOnly? CertificatesValidUntil);

/// <param name="Title">Printed under the approval.</param>
public sealed record ClearanceApproverView(int Id, string Name, string Title);

/// <param name="Mine">The viewer made it, so they can go on with it.</param>
public sealed record OpenClearanceView(int Id, string Status, bool Mine, string? CreatedByName);

/// <param name="Status">As stored.</param>
/// <param name="Validity">Of an issued or revoked one, now.</param>
public sealed record ClearanceListItem(int Id, string? Number, string Status, string? Validity, string? Vessel, DateOnly? ValidFrom, DateOnly? ValidUntil, DateTimeOffset? IssuedAt);

/// <summary>Step 1, and what the form can offer.</summary>
/// <param name="Restrictions">From the examination that decides the medical status, to start with.</param>
/// <param name="MaxMonths">The longest a clearance may run.</param>
/// <param name="Open">The crew member's clearance that isn't issued yet: only one at a time.</param>
/// <param name="Recent">The issued and revoked ones, newest first.</param>
public sealed record ClearanceReadinessView(
    CrewRecordRowView Crew,
    ClearanceChecksView Readiness,
    string? Restrictions,
    DateOnly Today,
    int MaxMonths,
    IReadOnlyList<string> DeploymentTypes,
    IReadOnlyList<RecordChangeDeploymentView> Deployments,
    IReadOnlyList<ClearanceApproverView> Approvers,
    OpenClearanceView? Open,
    IReadOnlyList<ClearanceListItem> Recent);

/// <param name="Available">False when they left, or lost the permission or title: withdraw and choose someone else.</param>
/// <param name="Decision"><c>approved</c> or <c>rejected</c>.</param>
/// <param name="Note">Left out without clinical access.</param>
public sealed record ClearanceApprovalView(
    int OfficerId,
    string? OfficerName,
    string? OfficerTitle,
    bool Available,
    DateTimeOffset? DueAt,
    bool Overdue,
    string? Decision,
    DateTimeOffset? DecidedAt,
    string? ReasonName,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);

/// <param name="Note">Left out without clinical access.</param>
public sealed record ClearanceRevokedView(
    DateTimeOffset At, string? ByName, string ReasonCode, string ReasonName, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Note);

/// <summary>What the viewer can do with it now.</summary>
public sealed record ClearanceActions(bool Edit, bool Withdraw, bool Decide, bool Issue, bool Download, bool Notify, bool Revoke, bool Replace);

/// <summary>A clearance, whole.</summary>
/// <param name="Validity"><c>valid</c>, <c>not-yet-valid</c>, <c>expired</c>, <c>not-valid</c> or <c>revoked</c>; null until it is issued.</param>
/// <param name="WithRestrictions">As submitted; on a draft, as the record is now.</param>
/// <param name="Restrictions">Left out without clinical access.</param>
/// <param name="Readiness">Now, until it is issued.</param>
/// <param name="LatestValidUntil">The latest Valid until it can have; null when nothing limits it yet.</param>
/// <param name="VerificationCode">Left out for viewers who can't have the document.</param>
/// <param name="Notified">When Planning &amp; Deployment was told.</param>
public sealed record DeploymentClearanceView(
    int Id,
    uint Version,
    string Status,
    string? Validity,
    string CompanyName,
    DraftCrewView Crew,
    int? DeploymentId,
    string DeploymentType,
    string? Vessel,
    string? Position,
    DateOnly? JoinDate,
    DateOnly? EndDate,
    DateOnly? ValidFrom,
    DateOnly? ValidUntil,
    bool WithRestrictions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Restrictions,
    ClearanceChecksView? Readiness,
    DateOnly? LatestValidUntil,
    ClearanceApprovalView? Approval,
    string? CreatedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SubmittedAt,
    string? Number,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VerificationCode,
    DateTimeOffset? IssuedAt,
    string? IssuedByName,
    DateTimeOffset? Notified,
    ClearanceRevokedView? Revoked,
    int? ReplacesId,
    ClearanceActions Actions);

/// <summary>One line of Approvals › Crew records. Status level.</summary>
public sealed record ClearanceApprovalItem(
    int Id,
    int CrewId,
    string EmployeeNumber,
    string CrewName,
    string DeploymentType,
    string? Vessel,
    DateOnly? JoinDate,
    DateOnly? ValidUntil,
    string? SubmittedByName,
    DateTimeOffset SubmittedAt,
    string Status,
    DateTimeOffset? DueAt,
    bool Overdue,
    DateTimeOffset? DecidedAt);

/// <param name="Pending">How many wait for the viewer, whichever list this is.</param>
public sealed record ClearanceApprovalsView(int Pending, IReadOnlyList<ClearanceApprovalItem> Items);

/// <param name="RejectionReasons">For Reject.</param>
/// <param name="RevocationReasons">For Revoke.</param>
public sealed record ClearanceReasonsView(IReadOnlyList<RecordUpdateReasonView> RejectionReasons, IReadOnlyList<RecordUpdateReasonView> RevocationReasons);

/// <summary>
/// What a number and code belong to. Never a reason, a restriction or anything clinical, whoever asks.
/// </summary>
/// <param name="Kind"><c>clearance</c> or <c>summary</c>.</param>
/// <param name="Validity">Of a clearance; null for a summary, which says how a record was on one day and doesn't expire.</param>
/// <param name="ValidFrom">Of a clearance, like the vessel and the next date.</param>
/// <param name="IssuedAt">When it was issued, or the summary generated.</param>
public sealed record VerificationView(
    string Kind,
    string Number,
    string? Validity,
    string EmployeeNumber,
    string CrewName,
    string? Vessel,
    DateOnly? ValidFrom,
    DateOnly? ValidUntil,
    DateTimeOffset IssuedAt);

public sealed record ClearanceNotifiedView(int Notified);

/// <param name="CrewMemberId">For the access log, like the id.</param>
/// <param name="ClinicalContent">Whether the answer has the restrictions.</param>
public sealed record DeploymentClearanceResult(
    RecordDraftOutcome Outcome,
    int? CrewMemberId = null,
    int? ClearanceId = null,
    string? Code = null,
    IReadOnlyDictionary<string, string[]>? Errors = null,
    string? MissingPermission = null,
    bool ClinicalContent = false,
    ClearanceReadinessView? Readiness = null,
    DeploymentClearanceView? View = null,
    SummaryFile? File = null,
    ClearanceNotifiedView? Notified = null,
    VerificationView? Verification = null)
{
    public static readonly DeploymentClearanceResult NotFound = new(RecordDraftOutcome.NotFound);
}

public interface IDeploymentClearances
{
    Task<DeploymentClearanceResult> ReadinessAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>Starts a draft; when the crew member already has the user's own one, that is the answer, unchanged.</summary>
    Task<DeploymentClearanceResult> StartAsync(int crewId, ClearanceInput input, CancellationToken cancellationToken);

    Task<DeploymentClearanceResult> GetAsync(int id, CancellationToken cancellationToken);

    Task<DeploymentClearanceResult> SaveAsync(int id, ClearanceInput input, CancellationToken cancellationToken);

    Task<DeploymentClearanceResult> SubmitAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken);

    Task<DeploymentClearanceResult> WithdrawAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken);

    Task<DeploymentClearanceResult> ApproveAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken);

    Task<DeploymentClearanceResult> RejectAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken);

    /// <summary>Gives it its number, code and document.</summary>
    Task<DeploymentClearanceResult> IssueAsync(int id, ClearanceVersionInput input, CancellationToken cancellationToken);

    Task<DeploymentClearanceResult> RevokeAsync(int id, ClearanceDecisionInput input, CancellationToken cancellationToken);

    /// <summary>"Notify Planning &amp; Deployment", once.</summary>
    Task<DeploymentClearanceResult> NotifyAsync(int id, CancellationToken cancellationToken);

    Task<DeploymentClearanceResult> FileAsync(int id, CancellationToken cancellationToken);

    /// <summary>Those waiting for the user, or the last they decided. Null when they may not decide any.</summary>
    Task<ClearanceApprovalsView?> ApprovalsAsync(bool decided, CancellationToken cancellationToken);

    Task<ClearanceReasonsView> ReasonsAsync(CancellationToken cancellationToken);

    /// <summary>By number and code. A wrong code and an unknown number get the same answer.</summary>
    Task<DeploymentClearanceResult> VerifyAsync(ClearanceVerifyInput input, CancellationToken cancellationToken);

    /// <summary>The same answer for a clearance the user was told about.</summary>
    Task<DeploymentClearanceResult> VerificationAsync(int id, CancellationToken cancellationToken);
}

/// <summary>Planning &amp; Deployment was told that a clearance was issued. Payload: ids only.</summary>
public sealed record DeploymentClearanceIssuedEvent(int ClientId, int CrewMemberId, int DeploymentClearanceId)
{
    public const string Type = "DeploymentClearanceIssued";
    public const int PayloadVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public OutboxEvent ToOutbox() => new(Type, PayloadVersion, JsonSerializer.Serialize(this, Json));
}

// ---- What the service needs ----

/// <summary>What the document says. It has no restrictions to print: it only says that there are some.</summary>
/// <param name="ApprovedAt">On the company's clock, like the next.</param>
public sealed record ClearanceDocument(
    string CompanyName,
    string Number,
    string VerificationCode,
    string CrewName,
    string EmployeeNumber,
    string? Position,
    string Vessel,
    string DeploymentType,
    DateOnly JoinDate,
    bool WithRestrictions,
    DateOnly ValidFrom,
    DateOnly ValidUntil,
    ClearanceSignatory Signatory,
    DateTimeOffset ApprovedAt,
    DateTimeOffset IssuedAt);

/// <summary>Makes a clearance's PDF (Infrastructure).</summary>
public interface IClearancePdfWriter
{
    byte[] Write(ClearanceDocument document);
}

/// <summary>What the form offers beside the readiness.</summary>
/// <param name="Restrictions">Of the examination that decides the status.</param>
public sealed record ClearanceFormFacts(
    int MaxMonths,
    string? Restrictions,
    IReadOnlyList<RecordChangeDeploymentView> Deployments,
    DeploymentClearance? Open,
    IReadOnlyList<DeploymentClearance> Recent);

/// <summary>An assignment a clearance can be for.</summary>
public sealed record ClearanceDeployment(int Id, string Vessel, string Position, DateOnly JoiningDate);

/// <summary>What a clearance's view needs beside its own row.</summary>
/// <param name="Decision">The officer's, when there is one.</param>
public sealed record ClearanceFacts(
    string CompanyName,
    int MaxMonths,
    DraftCrew Crew,
    IReadOnlyDictionary<int, string> Names,
    ApprovalInstance? Approval,
    ApprovalStepDecision? Decision,
    string? RejectionReasonName);

public sealed record ClearanceApprovalFact(ClearanceApprovalItem Item, ApprovalInstance Approval);

/// <summary>What a printed number belongs to.</summary>
public sealed record SummaryVerificationFact(int Id, int CrewMemberId, string Number, string VerificationCode, DateTimeOffset GeneratedAt, string EmployeeNumber, string CrewName);

/// <summary>The database work (Infrastructure), limited to the session's company by the query filter.</summary>
public interface IDeploymentClearanceStore
{
    Task<ClearanceFormFacts> FormAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>Active users who can approve one and have a title, except <paramref name="exceptUserId"/>.</summary>
    Task<IReadOnlyList<ClearanceApproverView>> ApproversAsync(int exceptUserId, CancellationToken cancellationToken);

    Task<string?> UserNameAsync(int userId, CancellationToken cancellationToken);

    /// <summary>Null when there is none, or its crew member isn't active any more.</summary>
    Task<DeploymentClearance?> FindAsync(int id, CancellationToken cancellationToken);

    Task<ClearanceFacts> FactsAsync(DeploymentClearance clearance, CancellationToken cancellationToken);

    Task<CrewGeneratedDocument?> DocumentAsync(int id, CancellationToken cancellationToken);

    Task<IReadOnlyList<ClearanceApprovalFact>> ApprovalsAsync(int userId, bool decided, int limit, CancellationToken cancellationToken);

    Task<IReadOnlyList<RecordUpdateReasonView>> RejectionReasonsAsync(CancellationToken cancellationToken);

    /// <summary>An issued or revoked clearance, also of a crew member who isn't active any more.</summary>
    Task<(DeploymentClearance Clearance, DraftCrew Crew)?> IssuedAsync(int? id, string? number, CancellationToken cancellationToken);

    Task<SummaryVerificationFact?> SummaryAsync(string number, CancellationToken cancellationToken);

    /// <summary>One transaction for a command.</summary>
    Task<IDeploymentClearanceSession> BeginAsync(CancellationToken cancellationToken);
}

/// <summary>One transaction. Disposing without committing rolls back.</summary>
public interface IDeploymentClearanceSession : IAsyncDisposable
{
    int ClientId { get; }

    /// <summary>Locks the crew member's records, so readiness is of one moment. False for an unknown, inactive or other company's.</summary>
    Task<bool> LockCrewAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>The clearance to change, after locking its crew member's records and itself.</summary>
    Task<DeploymentClearance?> LockAsync(int id, CancellationToken cancellationToken);

    /// <summary>The crew member's clearance that isn't issued yet.</summary>
    Task<DeploymentClearance?> OpenAsync(int crewId, CancellationToken cancellationToken);

    /// <summary>One of the crew member's current assignments.</summary>
    Task<ClearanceDeployment?> DeploymentAsync(int crewId, int deploymentId, CancellationToken cancellationToken);

    Task<ApprovalInstance?> ApprovalAsync(int clearanceId, CancellationToken cancellationToken);

    Task<IReadOnlyList<ApprovalPolicy>> PoliciesAsync(CancellationToken cancellationToken);

    Task<bool> IsRejectionReasonAsync(string code, CancellationToken cancellationToken);

    Task<string> NextNumberAsync(int year, CancellationToken cancellationToken);

    void Add(DeploymentClearance clearance);

    void Add(ApprovalInstance approval);

    void Add(ApprovalStepDecision decision);

    void Add(CrewGeneratedDocument document);

    void Notify(NotificationKind kind, int clearanceId, IEnumerable<int> userIds);

    void Add(OutboxEvent outbox, DateTimeOffset at);

    /// <summary>Active users who may verify clearances.</summary>
    Task<IReadOnlyList<int>> VerifiersAsync(CancellationToken cancellationToken);

    /// <summary>False when somebody else changed it first.</summary>
    Task<bool> CommitAsync(CancellationToken cancellationToken);
}
