import type {
  ContentDisposition,
  CoverageType,
  IsoDate,
  MedicalRequestKind,
  MedicalRequestPriority,
  MedicalRequestStatus,
  MilestoneKey,
} from './medicalRequest.ts'

// The Request Full Details page's API (docs/architecture/medical-request-detail.md, section 3).

/** The detail page's tabs, in their order. `visibleTabs` says which of them the viewer gets (decision 9). */
export const REQUEST_TABS = [
  'overview',
  'request-details',
  'documents',
  'process-tracking',
  'sla',
  'cost-coverage',
  'notes',
  'audit-trail',
] as const

export type RequestTabId = (typeof REQUEST_TABS)[number]

export function isRequestTab(value: string): value is RequestTabId {
  return (REQUEST_TABS as readonly string[]).includes(value)
}

export type RequestAction = 'edit' | 'escalate' | 'cancel'

export type SlaStatus = 'NotStarted' | 'OnTrack' | 'AtRisk' | 'Breached' | 'Met' | 'NotApplicable'

export type DetailMilestoneState = 'completed' | 'current' | 'upcoming' | 'stopped'

export type CrewSummary = {
  id: number
  displayName: string
  employeeNumber: string
  initials: string
  position: string
  vesselName: string | null
  employment: 'Active' | 'Inactive'
}

export type TargetCompletion = { date: IsoDate; workingDays: number }

export type SlaSummary = {
  status: SlaStatus
  targetWorkingDays: number
  /** Always 'approval' (decision 2). */
  startsAt: 'approval'
  startedAt: string | null
  /** The SLA's last working day; it ends at the end of that day in the client's time zone. */
  dueDate: IsoDate | null
  /** While the clock runs on an open request; null otherwise. */
  remaining: { days: number; overdue: boolean } | null
}

export type DetailMilestone = {
  key: MilestoneKey
  state: DetailMilestoneState
  actualAt: string | null
  /** An expected date for a milestone not reached yet; never shown as done. */
  expectedOn: IsoDate | null
}

/** GET /{id} for a submitted request (section 3.1). */
export type RequestDetail = {
  id: number
  status: Exclude<MedicalRequestStatus, 'Draft'>
  requestNumber: string
  draftNumber: string
  crew: CrewSummary
  servicePurpose: { purpose: string; services: string[] }
  deployment: { vesselName: string; joiningDate: IsoDate } | null
  requestedAt: string | null
  targetCompletion: TargetCompletion
  sla: SlaSummary
  milestones: DetailMilestone[]
  allowedActions: RequestAction[]
  visibleTabs: RequestTabId[]
}

/** GET /{id} for the caller's own draft: open it in the wizard instead. */
export type DraftReference = { id: number; status: 'Draft'; draftNumber: string }

export type RequestFrame = RequestDetail | DraftReference

export function isDraftReference(frame: RequestFrame): frame is DraftReference {
  return frame.status === 'Draft'
}

export type CalloutKey =
  | 'pending-approval'
  | 'approved'
  | 'scheduled'
  | 'in-examination'
  | 'results-review'
  | 'completed'
  | 'rejected'
  | 'cancelled'

export type ChecklistKey = 'information-captured' | 'priority-and-target-set' | 'documents-listed' | 'submitted-to-approval'

export type OverviewTimelineState = 'completed' | 'next' | 'after-approval' | 'pending' | 'stopped'

export type NextActionKey =
  | 'approval-required'
  | 'awaiting-clinic-scheduling'
  | 'examination-scheduled'
  | 'awaiting-results'
  | 'clearance-review'
  | 'none'
  | 'request-rejected'
  | 'request-cancelled'

export type InitialDocument = {
  id: number
  fileName: string
  documentType: string
  contentType: string
  sizeBytes: number
}

/** GET /{id}/overview (section 3.2). */
export type RequestOverview = {
  creation: {
    requestNumber: string
    requestedAt: string | null
    requestedBy: string
    requestType: { kind: MedicalRequestKind; otherText: string | null }
    purpose: string
    vesselName: string | null
    priority: MedicalRequestPriority
    coverage: { type: CoverageType; companySharePercent: number | null } | null
  }
  initiation: {
    callout: { key: CalloutKey; params: { purpose: string; approverRoles: string[] } }
    checklist: { key: ChecklistKey; done: boolean }[]
  }
  timeline: { key: MilestoneKey; state: OverviewTimelineState; at: string | null; expectedOn: IsoDate | null; by: string | null }[]
  informationAtCreation: {
    purpose: string
    targetCompletion: TargetCompletion
    slaTargetWorkingDays: number
    slaStartsAt: 'approval'
    slaStatus: SlaStatus
    estimatedCompletion: IsoDate | null
  }
  initialDocuments: InitialDocument[]
  nextAction: {
    key: NextActionKey
    params: { approverRoles: string[] | null; appointmentDate: IsoDate | null; clinicName: string | null }
    yourTurn: boolean
  }
}

export type { ContentDisposition }
