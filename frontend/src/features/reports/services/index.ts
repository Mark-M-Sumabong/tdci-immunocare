import { ApiProblem, requestJson } from '../../medical-requests/services/http.ts'
import { refusalNamed } from '../../workforce-readiness/services/index.ts'
import type { ReportMonths, ReportOptions, ReportReadiness, ReportVolume } from '../types.ts'

/** An address may hold months, a purpose or a clinic the server refuses. It says why on the field; the section shows that. */
export function withReason(error: unknown): unknown {
  const reason = error instanceof ApiProblem && error.kind === 'validation' ? Object.values(error.fieldErrors).find((messages) => messages?.length)?.[0] : undefined
  return error instanceof ApiProblem && reason ? new ApiProblem(error.kind, error.status, reason, { traceId: error.traceId }) : error
}

const reportsJson = <T>(path: string, options: { query?: Record<string, string | number | undefined>; signal?: AbortSignal }) =>
  refusalNamed(requestJson<T>(path, { ...options, base: '/api/reports' }), 'reports.refused').catch((error: unknown) => {
    throw withReason(error)
  })

export type VolumeQuery = ReportMonths & { purpose?: number; clinic?: number }

/** What the page loads. Every section read is logged, with its months. */
export type ReportServices = {
  /** The filters' choices and the sections the user may see. */
  options(signal?: AbortSignal): Promise<ReportOptions>
  volume(query: VolumeQuery, signal?: AbortSignal): Promise<ReportVolume>
  readiness(months: ReportMonths, signal?: AbortSignal): Promise<ReportReadiness>
}

export const apiReportServices: ReportServices = {
  options: (signal) => reportsJson<ReportOptions>('/options', { signal }),
  volume: (query, signal) => reportsJson<ReportVolume>('/volume', { query, signal }),
  readiness: (months, signal) => reportsJson<ReportReadiness>('/readiness', { query: months, signal }),
}
