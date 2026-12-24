import type { IsoDate, MilestoneKey } from '../../../types/medicalRequest.ts'
import type { DetailMilestoneState } from '../../../types/requestDetail.ts'

// GET /api/medical-requests/{id}/process-tracking (medical-request-detail.md, section 15.3).

/** A step's status in the details table (D3). */
export type ProcessStepStatus = 'Completed' | 'InProgress' | 'Pending' | 'Skipped' | 'Cancelled'

/** A milestone's status against its target (D3). */
export type ProcessMilestoneStatus = 'Completed' | 'Pending' | 'DueToday' | 'Overdue' | 'Skipped' | 'Cancelled'

/** A completed milestone against its target. */
export type MilestoneTiming = 'on-time' | 'late'

/**
 * A remark (D5): a text key under `medicalRequests.detail.processTracking` with safe parameters, or the step's
 * description from the process definition. Never a note or a clinical field.
 */
export type ProcessRemark = { key: string; params?: Record<string, string>; text?: undefined } | { key?: undefined; params?: undefined; text: string }

/** Who did (person) or is responsible for (responsible) a step (D4). */
export type ProcessOwnerKind = 'person' | 'responsible' | 'system' | 'unknown'

export type ProcessOwner = {
  kind: ProcessOwnerKind
  /** Only on completed rows. */
  person: string | null
  /** The person's current roles (step 1: the requesting unit), or the responsible role. */
  role: string | null
}

export type WorkflowProgressStep = { key: MilestoneKey; name: string; state: DetailMilestoneState }

export type WorkflowProgressData = {
  completed: number
  total: number
  percent: number
  steps: WorkflowProgressStep[]
}

/**
 * One row of Process Tracking Details: a step, or a change request or escalation under the step it was submitted in
 * (D6; medical-request-actions.md, X-8). A sub-event's `name` is a text key (`subEvents.{kind}`), a step's is its name.
 */
export type ProcessTrackingRow = (
  | { kind: 'step'; key: MilestoneKey; parentKey?: undefined }
  /** `parentKey` is left out after the last step. */
  | { kind: 'subEvent'; key: string; parentKey?: string }
) & {
  /** 0 for a sub-event. */
  number: number
  name: string
  status: ProcessStepStatus
  owner: ProcessOwner
  /** Completed: when; In Progress: since when; Cancelled: when it ended; otherwise null. */
  at: string | null
  remark: ProcessRemark
}

export type ProcessTrackingDetailsData = { rows: ProcessTrackingRow[] }

export type CurrentStepDetailsData = {
  step: { key: MilestoneKey; name: string; status: ProcessStepStatus } | null
  /** The confirmed appointment, on the clinic's clock; `time` is `HH:mm`. */
  scheduledDate: { date: IsoDate; time: string | null } | null
  clinic: string | null
  /** The responsible role. */
  owner: string | null
  /** Null on the last step. */
  next: { name: string; startsWhen: string } | null
  /** Set instead of `step` and `next` once the request is closed. */
  closed: { kind: 'completed' | 'ended'; at: string | null; reason: ProcessRemark | null } | null
}

export type KeyMilestoneRow = {
  key: MilestoneKey
  name: string
  /** Null before it is known (the later four before approval). */
  targetDate: IsoDate | null
  status: ProcessMilestoneStatus
  timing: MilestoneTiming | null
}

export type KeyMilestonesData = { rows: KeyMilestoneRow[] }

export type ProcessTrackingSectionData = {
  workflowProgress: WorkflowProgressData
  processTrackingDetails: ProcessTrackingDetailsData
  currentStepDetails: CurrentStepDetailsData
  keyMilestones: KeyMilestonesData
}

export type ProcessTrackingSectionType = keyof ProcessTrackingSectionData

/** A section with its data, or `error: true` when the server couldn't build it (the others still render). */
export type ProcessTrackingSection = {
  [T in ProcessTrackingSectionType]: { type: T; data: ProcessTrackingSectionData[T]; error?: false } | { type: T; data?: undefined; error: true }
}[ProcessTrackingSectionType]

export type ProcessTrackingTabData = {
  layout: 'default'
  sections: ProcessTrackingSection[]
}
