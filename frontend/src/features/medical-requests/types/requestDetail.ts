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

export type RequestAction = 'edit' | 'approve' | 'reject' | 'escalate' | 'cancel'

/** The header's order (section 9.2, A4). */
export const REQUEST_ACTION_ORDER: readonly RequestAction[] = ['edit', 'approve', 'reject', 'escalate', 'cancel']

/** Approve or Reject: the decisions on a request waiting for approval (section 9.3). */
export type RequestDecision = 'approve' | 'reject'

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
  /** The concurrency token the Approve and Reject dialogs send (frame change F1). */
  version: number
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

// ---- The Overview's sections (section 9.4): today's six cards keep the data of section 3.2. ----

export type CreationDetails = {
  requestNumber: string
  requestedAt: string | null
  requestedBy: string
  requestType: { kind: MedicalRequestKind; otherText: string | null }
  purpose: string
  vesselName: string | null
  priority: MedicalRequestPriority
  coverage: { type: CoverageType; companySharePercent: number | null } | null
}

export type InitiationSummary = {
  callout: { key: CalloutKey; params: { purpose: string; approverRoles: string[] } }
  checklist: { key: ChecklistKey; done: boolean }[]
}

export type OverviewTimelineItem = {
  key: MilestoneKey
  state: OverviewTimelineState
  at: string | null
  expectedOn: IsoDate | null
  by: string | null
}

export type InformationAtCreation = {
  purpose: string
  targetCompletion: TargetCompletion
  slaTargetWorkingDays: number
  slaStartsAt: 'approval'
  slaStatus: SlaStatus
  estimatedCompletion: IsoDate | null
}

export type NextAction = {
  key: NextActionKey
  params: { approverRoles: string[] | null; appointmentDate: IsoDate | null; clinicName: string | null }
  yourTurn: boolean
}

export type ApprovalDetails = {
  approvedAt: string | null
  /** Null when that user no longer exists. */
  approvedBy: string | null
  /** The approver's own roles that can approve, Administrator included (A6). */
  approverRoles: string[]
  note: string | null
}

export type RequestedSchedule = {
  clinic: { name: string; address: string | null; city: string | null } | null
  date: IsoDate | null
  /** The slot's start on the clinic's clock, HH:mm. */
  startTime: string | null
  timeZoneId: string | null
  packageName: string | null
  /** 'requested' until the clinic confirms (the Clinic Scheduled task). */
  status: 'requested'
}

export type SlaTurnaround = {
  status: SlaStatus
  targetWorkingDays: number
  /** Working days since the SLA started (A5); null before approval. */
  elapsedDays: number | null
  remaining: { days: number; overdue: boolean } | null
  startedAt: string | null
  dueDate: IsoDate | null
}

/** The workflow stage a document belongs to (A3). Only request creation exists so far. */
export type DocumentStage = 'request-creation'

export type StageDocument = InitialDocument & { stage: DocumentStage; uploadedAt: string }

export type RejectionDetails = {
  rejectedAt: string | null
  /** Null when that user no longer exists. */
  rejectedBy: string | null
  reason: string | null
}

/** Each section type with its data. The server's OverviewSectionTypes has the same names. */
export type OverviewSection =
  | { type: 'creationDetails'; data: CreationDetails }
  | { type: 'initiationSummary'; data: InitiationSummary }
  | { type: 'requestTimeline'; data: { items: OverviewTimelineItem[] } }
  | { type: 'informationAtCreation'; data: InformationAtCreation }
  | { type: 'initialDocuments'; data: { documents: InitialDocument[] } }
  | { type: 'nextAction'; data: NextAction }
  | { type: 'approvalDetails'; data: ApprovalDetails }
  | { type: 'requestedSchedule'; data: RequestedSchedule }
  | { type: 'slaTurnaround'; data: SlaTurnaround }
  | { type: 'stageDocuments'; data: { documents: StageDocument[] } }
  | { type: 'rejectionDetails'; data: RejectionDetails }

export type OverviewSectionType = OverviewSection['type']

export type OverviewLayout = 'PendingApproval' | 'Approved' | 'Rejected'

/** GET /{id}/overview (section 9.2, A2): the status's layout and its sections, in order. */
export type RequestOverview = { layout: OverviewLayout; sections: OverviewSection[] }

/** POST /{id}/approve and /reject: 200 (section 9.3). */
/** A procedure's status (S4). The Medical Examination task adds more. */
export type ProcedureStatus = 'Scheduled' | 'Pending'

export type DecisionResult = { id: number; status: MedicalRequestStatus; version: number }

/** The problem codes of the decision endpoints (section 9.3). */
export type DecisionProblemCode =
  | 'idempotency-key'
  | 'own-request'
  | 'not-pending-approval'
  | 'stale-version'
  | 'idempotency-key-reused'

export type { ContentDisposition }
