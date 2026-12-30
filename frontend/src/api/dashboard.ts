import { apiFetch } from './apiFetch.ts'
import type { AppointmentDay } from '../features/dashboard/appointmentSchedule.ts'
import type { ComplianceRate } from '../features/dashboard/complianceRates.ts'
import type { CrewForAttention } from '../features/dashboard/crewAttention.types.ts'
import type { DashboardInsight } from '../features/dashboard/dashboardInsights.ts'
import type { DashboardSummary } from '../features/dashboard/dashboardSummary.ts'
import type { RequestPipeline } from '../features/dashboard/pipelineCounts.ts'
import type { RequestTypeCount } from '../features/dashboard/requestTypeCounts.ts'
import type { TurnaroundSummary } from '../features/dashboard/tatSummary.ts'
import type { ReadinessTrendPoint } from '../features/dashboard/trendPoints.ts'

/** Response of GET /api/dashboard (backend: DashboardResponse.cs). */
export type DashboardData = {
  /** Dates the period-based figures cover, ISO "YYYY-MM-DD" (1 January to today). */
  period: { from: string; to: string }
  /** When the server calculated the figures (ISO timestamp). */
  generatedAt: string
  summary: DashboardSummary
  pipeline: RequestPipeline
  insights: DashboardInsight[]
  appointments: AppointmentDay
  attention: CrewForAttention
  compliance: ComplianceRate[]
  readinessTrend: ReadinessTrendPoint[]
  turnaround: TurnaroundSummary
  requestTypes: RequestTypeCount[]
}

export const DASHBOARD_TIMEOUT_MS = 15_000

const objectKeys = ['period', 'summary', 'pipeline', 'appointments', 'attention', 'turnaround'] as const
const listKeys = ['insights', 'compliance', 'readinessTrend', 'requestTypes'] as const

/** Checks the top-level shape, so a wrong response fails clearly instead of breaking a widget. */
function isDashboardData(body: unknown): body is DashboardData {
  if (typeof body !== 'object' || body === null) {
    return false
  }
  const record = body as Record<string, unknown>
  return (
    objectKeys.every((key) => typeof record[key] === 'object' && record[key] !== null) &&
    listKeys.every((key) => Array.isArray(record[key]))
  )
}

/**
 * Loads every dashboard figure through the Vite /api proxy.
 * Rejects on network failure, timeout, non-success status or an unexpected body.
 */
export async function getDashboard(signal: AbortSignal): Promise<DashboardData> {
  const response = await apiFetch('/api/dashboard', {
    headers: { Accept: 'application/json' },
    signal: AbortSignal.any([signal, AbortSignal.timeout(DASHBOARD_TIMEOUT_MS)]),
  })

  // 502–504 come from the Vite proxy when the API process is not reachable.
  if ([502, 503, 504].includes(response.status)) {
    throw new Error('The API is unavailable. Make sure it is running.')
  }
  if (response.status === 403) {
    // The role changed since the menu was built (e.g. dashboard access removed); a new sign-in updates the menu.
    throw new Error('The API refused: your role does not include the dashboard.')
  }
  if (!response.ok) {
    throw new Error(`The API responded with HTTP ${response.status}.`)
  }

  const body: unknown = await response.json()
  if (!isDashboardData(body)) {
    throw new Error('The API returned an unexpected response.')
  }

  return body
}
