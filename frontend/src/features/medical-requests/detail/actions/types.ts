import type { ApiSchemas, Narrow } from '../../../../api/apiTypes.ts'
import type { CoverageType, MedicalRequestPriority } from '../../types/medicalRequest.ts'
import type { ScheduleOptions } from '../../types/requestDetail.ts'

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
export type ChangeRequestAction =
  | 'update'
  | 'submit'
  | 'withdraw'
  | 'approve'
  | 'reject'
  | 'acknowledge'
  | 'add-note'
  | 'resolve'
  | 'escalate-further'

export type ChangeRequest = Narrow<ApiSchemas['ChangeRequestView'], { allowedActions: ChangeRequestAction[] }>

/** One field of a change request, before and after; `before` is null where the change replaced nothing. */
export type ChangedField = Pick<ApiSchemas['ChangeRequestFieldView'], 'field' | 'after'> & { before: ApiSchemas['ChangeRequestFieldView']['before'] | null }

// ---- Edit ----

/** What an edit would do (`POST .../edit/preview`): each field's rule, before and after, and the change's effect. */
export type EditPreview = ApiSchemas['EditPreviewView']
export type EditField = ApiSchemas['EditFieldView']
export type EditCoverageSide = ApiSchemas['EditCoverageSide']
export type EditSplit = ApiSchemas['EditSplitView']
export type EditOptions = ApiSchemas['EditOptionsView']

/** Only the fields to change; null clears the vessel or the remarks. */
export type EditPayload = {
  priority?: MedicalRequestPriority
  requestingUnitId?: number | null
  deploymentId?: number | null
  remarks?: string | null
  coverageType?: CoverageType
  companySharePercent?: number
}

// ---- Reschedule ----

/** One clinic's month with the first date the notice allows (`GET .../reschedule/options`). */
export type RescheduleOptions = Narrow<ApiSchemas['RescheduleOptionsView'], { schedule: ScheduleOptions }>
/** What moving the appointment would do (`POST .../reschedule/preview`): the checks, and the estimate at another clinic. */
export type ReschedulePreview = ApiSchemas['ReschedulePreviewView']

/** The slot asked for. A draft may be incomplete. */
export type ReschedulePayload = { clinicId: number | null; appointmentDate: string | null; appointmentStartTime: string | null }

// ---- Escalate ----

export type EscalationPriority = ApiSchemas['EscalationPriority']
/** The level to start at and how urgent it is. */
export type EscalationPayload = { level: number; priority: EscalationPriority }
/** Every level's people and deadline, and the impact now (`POST .../escalate/preview`). */
export type EscalationPreview = ApiSchemas['EscalationPreviewView']
export type EscalationLevel = ApiSchemas['EscalationLevelView']
export type EscalationParty = ApiSchemas['EscalationPartyView']
export type EscalationPerson = ApiSchemas['EscalationPersonView']
export type EscalationImpact = ApiSchemas['EscalationImpactView']
export type EscalationRisk = ApiSchemas['EscalationRiskView']
export type EscalationEvent = ApiSchemas['EscalationEventView']
/** A submitted escalation: who has it, by when they must answer, and what happened. */
export type Escalation = ApiSchemas['EscalationView']

// ---- Cancel and Reopen ----

/** Always the entire request. `effectiveDate` is recorded; the cancellation applies once its last step is done. */
export type CancellationPayload = { scope: 'entire'; effectiveDate: string | null; chargesAcknowledged: boolean }
/** The impact analysis, the dates allowed and the approval it would start (`POST .../cancel/preview`). */
export type CancellationPreview = ApiSchemas['CancellationPreviewView']
export type CancellationStep = ApiSchemas['CancellationStepView']

/** What a change request asks for, by kind. Reopen has none. */
export type ChangeRequestPayload = EditPayload | ReschedulePayload | EscalationPayload | CancellationPayload

export type CreateChangeRequest = Omit<ApiSchemas['CreateChangeRequestInput'], 'kind' | 'payload'> & {
  kind: ChangeRequestKind
  payload: ChangeRequestPayload
}
export type UpdateChangeRequest = Omit<ApiSchemas['UpdateChangeRequestInput'], 'payload'> & { payload: ChangeRequestPayload }

export type StepDecision = 'approve' | 'reject' | 'acknowledge'

/** How the clinic answered, for an acknowledgement recorded on its behalf. */
export type AcknowledgementSource = 'Email' | 'Phone' | 'InPerson'

export type ImpactStatus = 'pass' | 'warn' | 'fail'

/**
 * One line of a preview's impact check: a rule key, how it came out, and safe display values. Its text is
 * `medicalRequests.actions.impact.checks.{key}.{status}`, or `.{status}-{reason}` for one that says why.
 */
export type ImpactCheck = { key: string; status: ImpactStatus; params?: Record<string, string> }
