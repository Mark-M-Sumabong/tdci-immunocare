import type { ApiSchemas, Narrow } from '../../../../api/apiTypes.ts'

// Change requests and their approval (medical-request-actions.md, Part 2, section 11), from the generated API types.

export type ChangeRequestKind = ApiSchemas['ChangeRequestKind']
export type ChangeRequestStatus = ApiSchemas['ChangeRequestStatus']
export type ApprovalStepStatus = ApiSchemas['ApprovalStepStatus']
export type ApprovalStep = ApiSchemas['ApprovalStepView']
export type ApprovalProgressData = ApiSchemas['ApprovalProgressView']
export type ChangeRequestSummary = ApiSchemas['ChangeRequestSummaryView']
export type ChangeRequestList = ApiSchemas['ChangeRequestListView']
export type ChangeRequestFile = ApiSchemas['ChangeRequestFileView']
export type ChangeReason = ApiSchemas['ChangeReasonView']
export type ChangeReasons = ApiSchemas['ChangeReasonsView']
/** A command's answer: the change request's new state and version, and its approval's. */
export type ChangeRequestChange = ApiSchemas['ChangeRequestChange']

/** What the viewer may do on a change request. */
export type ChangeRequestAction = 'update' | 'submit' | 'withdraw' | 'approve' | 'reject' | 'acknowledge'

export type ChangeRequest = Narrow<ApiSchemas['ChangeRequestView'], { allowedActions: ChangeRequestAction[] }>

export type StepDecision = 'approve' | 'reject' | 'acknowledge'

/** How the clinic answered, for an acknowledgement recorded on its behalf. */
export type AcknowledgementSource = 'Email' | 'Phone' | 'InPerson'

export type ImpactStatus = 'pass' | 'warn' | 'fail'

/**
 * One line of a preview's impact check: a rule key, how it came out, and safe display values. Its text is
 * `medicalRequests.actions.impact.checks.{key}.{status}`; the previews of Parts B to E add their keys.
 */
export type ImpactCheck = { key: string; status: ImpactStatus; params?: Record<string, string> }
