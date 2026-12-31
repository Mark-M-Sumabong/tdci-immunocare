using ImmunoCare.Application.Authorization;
using ImmunoCare.Domain.Approvals;

namespace ImmunoCare.Application.Approvals;

/// <summary>A seeded reason: its list, code, name and order.</summary>
public sealed record StandardChangeReason(ChangeReasonSet Set, string Code, string Name, int SortOrder);

/// <summary>A seeded policy: what it approves, when, and its steps in order.</summary>
public sealed record StandardPolicy(ApprovalActionType ActionType, string Name, string ConditionCode, int Order, IReadOnlyList<StandardPolicyStep> Steps);

/// <summary>A seeded escalation level (decision 10).</summary>
public sealed record StandardEscalationLevel(int Level, string RecipientRoleCode, IReadOnlyList<string> CcRoleCodes, int ResponseWorkingHours);

public sealed record StandardPolicyStep(int Level, string RoleCode, ApprovalStepKind Kind, int DueWorkingHours);

/// <summary>
/// What every client starts with for request actions (medical-request-actions.md, decision 1 and the reason lists).
/// Added when missing, by code or by action type, and never changed afterwards: a client's own edits stay.
/// TODO(product-review): every list and policy here is marked <c>NeedsBusinessReview</c>.
/// </summary>
public static class StandardApprovals
{
    public static readonly IReadOnlyList<StandardChangeReason> Reasons =
    [
        // Why the details are edited after submission (Part B).
        new(ChangeReasonSet.Edit, "deployment-changed", "Deployment changed", 10),
        new(ChangeReasonSet.Edit, "priority-changed", "Priority changed", 20),
        new(ChangeReasonSet.Edit, "coverage-correction", "Coverage correction", 30),
        new(ChangeReasonSet.Edit, "data-entry-error", "Data entry error", 40),
        new(ChangeReasonSet.Edit, ChangeReason.OtherCode, "Other", 90),

        // Why a request is escalated (decision 11).
        new(ChangeReasonSet.Escalation, "sla-delay-risk", "Risk of SLA delay", 10),
        new(ChangeReasonSet.Escalation, "clinic-unresponsive", "Clinic unresponsive", 20),
        new(ChangeReasonSet.Escalation, "document-issue", "Document issue", 30),
        new(ChangeReasonSet.Escalation, ChangeReason.OtherCode, "Other", 90),

        // Why an approver rejects a step.
        new(ChangeReasonSet.Rejection, "insufficient-justification", "Insufficient justification", 10),
        new(ChangeReasonSet.Rejection, "information-missing", "Information missing", 20),
        new(ChangeReasonSet.Rejection, "schedule-conflict", "Conflicts with the schedule", 30),
        new(ChangeReasonSet.Rejection, "not-in-policy", "Not allowed by policy", 40),
        new(ChangeReasonSet.Rejection, ChangeReason.OtherCode, "Other", 90),

        // Why a cancelled request is reopened (decision 16).
        new(ChangeReasonSet.Reopen, "cancelled-in-error", "Cancelled in error", 10),
        new(ChangeReasonSet.Reopen, "deployment-reinstated", "Deployment reinstated", 20),
        new(ChangeReasonSet.Reopen, "crew-available-again", "Crew member available again", 30),
        new(ChangeReasonSet.Reopen, ChangeReason.OtherCode, "Other", 90),

        // What needs clarification (Part 3, decision 9). The suggested texts go by these codes.
        .. ClarificationReasons.Standard.Select((r, i) =>
            new StandardChangeReason(ChangeReasonSet.Clarification, r.Code, r.Name, r.Code == ChangeReason.OtherCode ? 90 : (i + 1) * 10)),
    ];

    public static readonly IReadOnlyList<StandardPolicy> Policies =
    [
        new(ApprovalActionType.Edit, "Material edit", ApprovalConditions.MaterialChange, 10,
            [new(1, SystemRoles.HrManager, ApprovalStepKind.Approve, 16)]),
        new(ApprovalActionType.Reschedule, "Reschedule", ApprovalConditions.Always, 10,
            [new(1, SystemRoles.HrManager, ApprovalStepKind.Approve, 8)]),
        new(ApprovalActionType.Cancellation, "Cancellation after approval", ApprovalConditions.RequestApproved, 10,
        [
            new(1, SystemRoles.HrManager, ApprovalStepKind.Approve, 8),
            new(2, SystemRoles.ManningManager, ApprovalStepKind.Approve, 8),
            new(3, SystemRoles.ClinicCoordinator, ApprovalStepKind.Acknowledge, 8),
        ]),
        new(ApprovalActionType.Reopen, "Reopen", ApprovalConditions.Always, 10,
            [new(1, SystemRoles.HrManager, ApprovalStepKind.Approve, 16)]),
        new(ApprovalActionType.RecordUpdate, "Medical record update", ApprovalConditions.Always, 10,
            [new(1, SystemRoles.MedicalOfficer, ApprovalStepKind.Approve, 16)]),
        new(ApprovalActionType.DeploymentClearance, "Deployment clearance", ApprovalConditions.Always, 10,
            [new(1, SystemRoles.MedicalOfficer, ApprovalStepKind.Approve, 8)]),
    ];

    public static readonly IReadOnlyList<StandardEscalationLevel> EscalationLevels =
    [
        new(1, SystemRoles.TeamLead, [], 8),
        new(2, SystemRoles.HrManager, [SystemRoles.TeamLead], 8),
        new(3, SystemRoles.OperationsHead, [SystemRoles.HrManager], 4),
    ];

    public static EscalationLevel ToLevel(StandardEscalationLevel standard, int clientId) => new()
    {
        ClientId = clientId,
        Level = standard.Level,
        RecipientKind = ApproverKind.Role,
        RecipientRoleCode = standard.RecipientRoleCode,
        CcRoleCodes = [.. standard.CcRoleCodes],
        ResponseWorkingHours = standard.ResponseWorkingHours,
        NeedsBusinessReview = true,
    };

    /// <summary>A policy row with its steps, for one client, marked for review.</summary>
    public static ApprovalPolicy ToPolicy(StandardPolicy standard, int clientId) => new()
    {
        ClientId = clientId,
        ActionType = standard.ActionType,
        Name = standard.Name,
        ConditionCode = standard.ConditionCode,
        Order = standard.Order,
        IsActive = true,
        NeedsBusinessReview = true,
        Steps =
        [
            .. standard.Steps.Select(s => new ApprovalPolicyStep
            {
                ClientId = clientId,
                Level = s.Level,
                ApproverKind = ApproverKind.Role,
                ApproverRoleCode = s.RoleCode,
                Mode = ApprovalStepMode.AnyOne,
                Kind = s.Kind,
                DueWorkingHours = s.DueWorkingHours,
            }),
        ],
    };
}
