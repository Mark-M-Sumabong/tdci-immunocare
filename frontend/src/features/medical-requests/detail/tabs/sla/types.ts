import type { IsoDate, MilestoneKey } from '../../../types/medicalRequest.ts'
import type { DetailMilestoneState, SlaStatus } from '../../../types/requestDetail.ts'
import type { ProcessStepStatus } from '../processTracking/types.ts'

// GET /api/medical-requests/{id}/sla (medical-request-detail.md, section 16.4; medical-request-sla-tab.md).

/** A step against its own target (S2): Process Tracking's milestone timing, or where the step stands. */
export type StepTimeliness = 'OnTime' | 'Late' | 'InProgress' | 'NotStarted'

/** Risk of Delay (S3), for open requests with a running SLA only. */
export type DelayRisk = 'Low' | 'Medium' | 'High'

/** The SLA's result, as the summary strip has it (S1): the same status, due date, elapsed and remaining. */
export type SlaSummaryData = {
  status: SlaStatus
  targetWorkingDays: number
  startedAt: string | null
  /** The SLA's last working day; it ends at the end of that day on the client's clock. */
  dueDate: IsoDate | null
  elapsedDays: number | null
  /** While the clock runs on an open request; null otherwise. */
  remaining: { days: number; overdue: boolean } | null
  /** When the recorded results stopped the clock (R6); null otherwise. */
  stoppedAt: string | null
}

export type SlaProgressStep = {
  key: MilestoneKey
  name: string
  state: DetailMilestoneState
  /** Completed steps and the current one (so far); null otherwise. */
  durationDays: number | null
  targetDays: number
}

export type SlaProgressData = {
  elapsedDays: number | null
  targetWorkingDays: number
  /** Elapsed of the target, whole; above 100 once breached; null before the clock starts. */
  percent: number | null
  steps: SlaProgressStep[]
}

export type StepPerformanceRow = {
  number: number
  key: MilestoneKey
  name: string
  targetDays: number
  /** So far for the step in progress; null when not reached or not recorded. */
  actualDays: number | null
  /** Duration − target, for completed steps; negative is faster. */
  varianceDays: number | null
  /** Null for the step where the request ended, a skipped step, or a time that isn't known. */
  timeliness: StepTimeliness | null
  status: ProcessStepStatus
  inProgress: boolean
  /** Reached, but a time predates the status history. */
  notRecorded: boolean
}

export type StepPerformanceData = { rows: StepPerformanceRow[] }

/** One insight (S7): a key under `medicalRequests.detail.sla.insights.*` with safe parameters (numbers, dates, step names). */
export type SlaInsight = {
  key: string
  tone: 'success' | 'info' | 'warning' | 'danger'
  params: Record<string, string>
}

export type SlaInsightsData = { items: SlaInsight[] }

export type SlaCountdownKind = 'running' | 'overdue' | 'closed' | 'not-started' | 'not-applicable'

export type SlaCountdownData = {
  kind: SlaCountdownKind
  /** Running: left; overdue: past the due time; closed: Time Elapsed; otherwise null. */
  days: number | null
  dueDate: IsoDate | null
  status: SlaStatus
}

export type SlaRequestPerformanceData = {
  status: SlaStatus
  /** Null unless open with a running SLA, or when no delay is projected. */
  projectedDelayDays: number | null
  /** The projected stop's date on the client's clock; null unless open with a running SLA. */
  projectedCompletion: IsoDate | null
  risk: DelayRisk | null
  /** The projection used the company's step medians rather than the targets. */
  usesCompanyHistory: boolean
}

/** One month of the trend; `month` is `yyyy-MM`. Below the minimum sample the rate is null and the month is a gap. */
export type SlaTrendMonth = { month: string; completed: number; compliancePercent: number | null; notEnoughData: boolean }

export type SlaTrendData = { purpose: string; months: SlaTrendMonth[] }

export type PerformanceMetricsYtdData = {
  purpose: string
  year: number
  totalRequests: number
  compliancePercent: number | null
  averageCycleDays: number | null
  onTime: number
  delayed: number
  delayedPercent: number | null
  /** Fewer completed requests than the minimum: the rates and the average are null; counts are still sent. */
  notEnoughData: boolean
}

export type AverageFigure = { averageDays: number | null; sample: number; notEnoughData: boolean }

export type RelatedPerformanceData = {
  /** This request's own clinic; null when it has none. */
  clinic: (AverageFigure & { name: string }) | null
  approval: AverageFigure
  overallCycle: AverageFigure & { purpose: string }
}

export type SlaSectionData = {
  slaSummary: SlaSummaryData
  slaProgress: SlaProgressData
  stepPerformance: StepPerformanceData
  slaInsights: SlaInsightsData
  slaCountdown: SlaCountdownData
  slaRequestPerformance: SlaRequestPerformanceData
  slaTrend: SlaTrendData
  performanceMetricsYtd: PerformanceMetricsYtdData
  relatedPerformance: RelatedPerformanceData
}

export type SlaSectionType = keyof SlaSectionData

/**
 * A section with its data, or `error: true` when the server couldn't build it (the others still render). Section B
 * (`slaTrend`, `performanceMetricsYtd`, `relatedPerformance`) is absent without `medical-requests.view-sla-analytics`.
 */
export type SlaSection = {
  [T in SlaSectionType]: { type: T; data: SlaSectionData[T]; error?: false } | { type: T; data?: undefined; error: true }
}[SlaSectionType]

export type SlaTabData = {
  layout: 'default'
  sections: SlaSection[]
}
