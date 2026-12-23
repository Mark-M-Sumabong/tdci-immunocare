import type { ApiSchemas, ItemOf, Narrow } from '../../../../../api/apiTypes.ts'
import type { MilestoneKey } from '../../../types/medicalRequest.ts'
import type { DetailMilestoneState } from '../../../types/requestDetail.ts'
import type { ProcessStepStatus } from '../processTracking/types.ts'

// GET /api/medical-requests/{id}/sla (medical-request-detail.md, section 16.4; medical-request-sla-tab.md).
// Built from the generated API types (platform-hardening.md, 2.4): only the fields the frontend knows more precisely
// are narrowed, so a change to the API's payloads fails to compile here instead of breaking the tab at run time.

type Api = ApiSchemas

/** A step against its own target (S2): Process Tracking's milestone timing, or where the step stands. */
export type StepTimeliness = NonNullable<ItemOf<Api['StepPerformanceSection']['rows']>['timeliness']>

/** Risk of Delay (S3), for open requests with a running SLA only. */
export type DelayRisk = NonNullable<Api['SlaRequestPerformanceSection']['risk']>

/** The SLA's result, as the summary strip has it (S1): the same status, due date, elapsed and remaining. */
export type SlaSummaryData = Api['SlaSummarySection']

export type SlaProgressStep = Narrow<ItemOf<Api['SlaProgressSection']['steps']>, { key: MilestoneKey; state: DetailMilestoneState }>

export type SlaProgressData = Narrow<Api['SlaProgressSection'], { steps: SlaProgressStep[] }>

export type StepPerformanceRow = Narrow<ItemOf<Api['StepPerformanceSection']['rows']>, { key: MilestoneKey; status: ProcessStepStatus }>

export type StepPerformanceData = { rows: StepPerformanceRow[] }

/** One insight (S7): a key under `medicalRequests.detail.sla.insights.*` with safe parameters (numbers, dates, step names). */
export type SlaInsight = Narrow<ItemOf<Api['SlaInsightsSection']['items']>, { tone: 'success' | 'info' | 'warning' | 'danger' }>

export type SlaInsightsData = { items: SlaInsight[] }

export type SlaCountdownKind = 'running' | 'overdue' | 'closed' | 'not-started' | 'not-applicable'

export type SlaCountdownData = Narrow<Api['SlaCountdownSection'], { kind: SlaCountdownKind }>

export type SlaRequestPerformanceData = Api['SlaRequestPerformanceSection']

/** One month of the trend; `month` is `yyyy-MM`. Below the minimum sample the rate is null and the month is a gap. */
export type SlaTrendMonth = ItemOf<Api['SlaTrendSection']['months']>

export type SlaTrendData = Api['SlaTrendSection']

/** Fewer completed requests than the minimum: the rates and the average are null; counts are still sent. */
export type PerformanceMetricsYtdData = Api['PerformanceMetricsYtdSection']

export type AverageFigure = Api['RelatedPerformanceSection']['approval']

/** `clinic` is this request's own clinic; null when it has none. */
export type RelatedPerformanceData = Api['RelatedPerformanceSection']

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
