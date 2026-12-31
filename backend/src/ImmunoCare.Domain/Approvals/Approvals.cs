using ImmunoCare.Domain.Common;

namespace ImmunoCare.Domain.Approvals;

// The approval engine's model (medical-request-actions.md, Part 2, decision 1). Reasons and notes are free text the
// user wrote: they are never written to logs, the journal or outbox payloads.

/// <summary>What a policy approves. <see cref="RequestApproval"/> is reserved: the request's own approval stays off the engine (decision 2).</summary>
public enum ApprovalActionType
{
    RequestApproval,
    Edit,
    Reschedule,
    Cancellation,
    Reopen,

    /// <summary>A change to a crew member's medical record (crew-medical-records.md, C-8). Not about a medical request.</summary>
    RecordUpdate,

    /// <summary>
    /// A deployment clearance (crew-medical-records.md, E6 and C-8). Only the policy's due time is used: its one step names
    /// the officer chosen for the clearance, not the policy's role.
    /// </summary>
    DeploymentClearance,
}

/// <summary>Who decides a step.</summary>
public enum ApproverKind
{
    /// <summary>Anyone holding the role (<see cref="ApprovalStepSpec.RoleCode"/>).</summary>
    Role,

    /// <summary>One named user (<see cref="ApprovalStepSpec.UserId"/>).</summary>
    User,

    /// <summary>The requester's manager. Users have no manager yet, so resolving it fails (decision 1).</summary>
    RequesterManager,
}

/// <summary>How many of the step's approvers must decide. Only "any one of them" exists.</summary>
public enum ApprovalStepMode
{
    AnyOne,
}

/// <summary>An Approve step can approve or reject; an Acknowledge step (notify and confirm, e.g. the clinic's) acknowledges or rejects.</summary>
public enum ApprovalStepKind
{
    Approve,
    Acknowledge,
}

public enum ApprovalInstanceStatus
{
    Pending,
    Approved,
    Rejected,
    Withdrawn,
}

public enum ApprovalDecisionKind
{
    Approved,
    Rejected,
    Acknowledged,
    Commented,
}

/// <summary>How an acknowledgement recorded on the clinic's behalf reached the internal user.</summary>
public enum AcknowledgementSource
{
    Email,
    Phone,
    InPerson,
}

/// <summary>One step of a policy, as copied into an instance at submission.</summary>
/// <param name="DueWorkingHours">Working hours (08:00 to 17:00, client time) from the step's activation to its due time.</param>
public sealed record ApprovalStepSpec(
    int Level,
    ApproverKind ApproverKind,
    string? RoleCode,
    int? UserId,
    ApprovalStepMode Mode,
    ApprovalStepKind Kind,
    int DueWorkingHours);

/// <summary>
/// A client's approval policy for one action type (table <c>ApprovalPolicies</c>). Resolution takes the first active
/// policy, by <see cref="Order"/>, whose <see cref="ConditionCode"/> holds.
/// </summary>
public sealed class ApprovalPolicy : AuditableEntity, IClientOwned
{
    public const int NameMaxLength = 100;
    public const int ConditionMaxLength = 40;

    public int ClientId { get; set; }

    public ApprovalActionType ActionType { get; set; }

    public required string Name { get; set; }

    /// <summary>A code the server evaluates (<c>always</c>, <c>material-change</c>, <c>request-approved</c>); null means always.</summary>
    public string? ConditionCode { get; set; }

    public int Order { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Seeded values a business owner hasn't confirmed yet.</summary>
    public bool NeedsBusinessReview { get; set; }

    public List<ApprovalPolicyStep> Steps { get; set; } = [];
}

/// <summary>One step of a policy (table <c>ApprovalPolicySteps</c>).</summary>
public sealed class ApprovalPolicyStep : AuditableEntity, IClientOwned
{
    public const int RoleCodeMaxLength = 50;

    public int ClientId { get; set; }

    public int PolicyId { get; set; }

    public int Level { get; set; }

    public ApproverKind ApproverKind { get; set; }

    public string? ApproverRoleCode { get; set; }

    public int? ApproverUserId { get; set; }

    public ApprovalStepMode Mode { get; set; }

    public ApprovalStepKind Kind { get; set; }

    public int DueWorkingHours { get; set; }

    public ApprovalStepSpec ToSpec() => new(Level, ApproverKind, ApproverRoleCode, ApproverUserId, Mode, Kind, DueWorkingHours);
}

/// <summary>
/// One running (or finished) approval of a change request, a crew record's update or a deployment clearance (table
/// <c>ApprovalInstances</c>). Exactly one of the three is set. <see cref="Steps"/> is a copy of the policy's steps taken at submission, so a later
/// policy change doesn't move it.
/// </summary>
public sealed class ApprovalInstance : AuditableEntity, IClientOwned
{
    public int ClientId { get; set; }

    /// <summary>The change request's medical request; null for the other two.</summary>
    public int? MedicalRequestId { get; set; }

    public int? ChangeRequestId { get; set; }

    /// <summary>The crew record's update (<see cref="CrewRecords.RecordUpdate"/>), instead of a change request.</summary>
    public int? RecordUpdateId { get; set; }

    /// <summary>The deployment clearance (<see cref="CrewRecords.DeploymentClearance"/>), instead of either.</summary>
    public int? DeploymentClearanceId { get; set; }

    public int PolicyId { get; set; }

    public List<ApprovalStepSpec> Steps { get; set; } = [];

    /// <summary>
    /// The role codes the steps name, copied from <see cref="Steps"/> so the database can find "approvals that name this
    /// person" (who may open a request, X-7; the approvals queue) without reading JSON.
    /// </summary>
    public string[] ApproverRoleCodes { get; set; } = [];

    /// <summary>The user ids the steps name, as <see cref="ApproverRoleCodes"/>.</summary>
    public int[] ApproverUserIds { get; set; } = [];

    public ApprovalInstanceStatus Status { get; set; }

    /// <summary>The step waiting for a decision while <see cref="Status"/> is Pending; the last decided one after.</summary>
    public int CurrentLevel { get; set; }

    /// <summary>When <see cref="CurrentLevel"/> became active: the start, or the previous step's decision.</summary>
    public DateTimeOffset LevelActivatedAt { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    /// <summary>The concurrency token (PostgreSQL's xmin).</summary>
    public uint Version { get; set; }

    public bool IsPending => Status == ApprovalInstanceStatus.Pending;

    public ApprovalStepSpec? Current => IsPending ? Steps.FirstOrDefault(s => s.Level == CurrentLevel) : null;

    /// <summary>Starts at the lowest level. Throws without steps: a policy with none can't be started.</summary>
    public static ApprovalInstance Start(int clientId, int requestId, int changeRequestId, int policyId, IReadOnlyList<ApprovalStepSpec> steps, DateTimeOffset at)
    {
        var instance = Start(clientId, policyId, steps, at);
        instance.MedicalRequestId = requestId;
        instance.ChangeRequestId = changeRequestId;
        return instance;
    }

    /// <summary>The same for a crew record's update.</summary>
    public static ApprovalInstance StartForRecordUpdate(int clientId, int recordUpdateId, int policyId, IReadOnlyList<ApprovalStepSpec> steps, DateTimeOffset at)
    {
        var instance = Start(clientId, policyId, steps, at);
        instance.RecordUpdateId = recordUpdateId;
        return instance;
    }

    /// <summary>The same for a deployment clearance: one step, for the officer chosen for it.</summary>
    public static ApprovalInstance StartForClearance(int clientId, int clearanceId, int policyId, int approverId, int dueWorkingHours, DateTimeOffset at)
    {
        var instance = Start(clientId, policyId, [new ApprovalStepSpec(1, ApproverKind.User, null, approverId, ApprovalStepMode.AnyOne, ApprovalStepKind.Approve, dueWorkingHours)], at);
        instance.DeploymentClearanceId = clearanceId;
        return instance;
    }

    private static ApprovalInstance Start(int clientId, int policyId, IReadOnlyList<ApprovalStepSpec> steps, DateTimeOffset at)
    {
        if (steps.Count == 0)
        {
            throw new InvalidOperationException("An approval needs at least one step.");
        }

        var ordered = steps.OrderBy(s => s.Level).ToList();
        return new ApprovalInstance
        {
            ClientId = clientId,
            PolicyId = policyId,
            Steps = ordered,
            ApproverRoleCodes = [.. ordered.Where(s => s.ApproverKind == ApproverKind.Role && s.RoleCode is not null).Select(s => s.RoleCode!).Distinct(StringComparer.Ordinal)],
            ApproverUserIds = [.. ordered.Where(s => s.ApproverKind == ApproverKind.User && s.UserId is not null).Select(s => s.UserId!.Value).Distinct()],
            Status = ApprovalInstanceStatus.Pending,
            CurrentLevel = ordered[0].Level,
            LevelActivatedAt = at,
            StartedAt = at,
        };
    }

    /// <summary>
    /// Records the current step's decision: an approval or acknowledgement moves to the next level, or finishes the
    /// instance as Approved after the last; a rejection finishes it as Rejected. Comments change nothing. The caller
    /// has checked who may decide (the engine's rules); this only refuses what can never be right.
    /// </summary>
    /// <returns>True when the instance finished with this decision.</returns>
    public bool Record(ApprovalDecisionKind decision, DateTimeOffset at)
    {
        var step = Current ?? throw new InvalidOperationException("The approval is not waiting for a decision.");
        switch (decision)
        {
            case ApprovalDecisionKind.Commented:
                return false;
            case ApprovalDecisionKind.Rejected:
                Finish(ApprovalInstanceStatus.Rejected, at);
                return true;
            case ApprovalDecisionKind.Approved when step.Kind != ApprovalStepKind.Approve:
            case ApprovalDecisionKind.Acknowledged when step.Kind != ApprovalStepKind.Acknowledge:
                throw new InvalidOperationException("The decision doesn't fit the step.");
        }

        var next = Steps.FirstOrDefault(s => s.Level > CurrentLevel);
        if (next is null)
        {
            Finish(ApprovalInstanceStatus.Approved, at);
            return true;
        }

        CurrentLevel = next.Level;
        LevelActivatedAt = at;
        return false;
    }

    /// <summary>The change request was withdrawn while waiting.</summary>
    public void Withdraw(DateTimeOffset at)
    {
        if (!IsPending)
        {
            throw new InvalidOperationException("Only a pending approval can be withdrawn.");
        }

        Finish(ApprovalInstanceStatus.Withdrawn, at);
    }

    private void Finish(ApprovalInstanceStatus status, DateTimeOffset at)
    {
        Status = status;
        FinishedAt = at;
    }
}

/// <summary>One decision on a step (table <c>ApprovalStepDecisions</c>, append-only).</summary>
public sealed class ApprovalStepDecision : AuditableEntity, IClientOwned
{
    public const int NoteMaxLength = 500;
    public const int ReasonCodeMaxLength = 50;

    public int ClientId { get; set; }

    public int InstanceId { get; set; }

    public int Level { get; set; }

    public ApprovalDecisionKind Decision { get; set; }

    public string? ReasonCode { get; set; }

    public string? Note { get; set; }

    /// <summary>For an acknowledgement recorded on the clinic's behalf: how it arrived.</summary>
    public AcknowledgementSource? Source { get; set; }

    /// <summary>For an acknowledgement recorded on the clinic's behalf: the clinic contact, when known.</summary>
    public int? ContactId { get; set; }

    public int DecidedBy { get; set; }

    public DateTimeOffset DecidedAt { get; set; }

    /// <summary>The <c>Idempotency-Key</c> of the command, unique per client: a retry finds this row.</summary>
    public Guid? IdempotencyKey { get; set; }
}
