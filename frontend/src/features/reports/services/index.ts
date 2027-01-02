import { ApiProblem, requestFile, requestJson } from '../../medical-requests/services/http.ts'
import { refusalNamed, type ExportedFile } from '../../workforce-readiness/services/index.ts'
import type { ReportClinics, ReportCost, ReportMonths, ReportOptions, ReportPerformance, ReportReadiness, ReportVolume } from '../types.ts'

/** An address may hold months, a purpose or a clinic the server refuses. It says why on the field; the section shows that. */
export function withReason(error: unknown): unknown {
  const reason = error instanceof ApiProblem && error.kind === 'validation' ? Object.values(error.fieldErrors).find((messages) => messages?.length)?.[0] : undefined
  return error instanceof ApiProblem && reason ? new ApiProblem(error.kind, error.status, reason, { traceId: error.traceId }) : error
}

const BASE = '/api/reports'
const EXPORT_TIMEOUT_MS = 60_000

const explained = <T>(answer: Promise<T>) =>
  refusalNamed(answer, 'reports.refused').catch((error: unknown) => {
    throw withReason(error)
  })

const reportsJson = <T>(path: string, options: { query?: Record<string, string | number | undefined>; signal?: AbortSignal }) =>
  explained(requestJson<T>(path, { ...options, base: BASE }))

export type SectionQuery = ReportMonths & { purpose?: number; clinic?: number }

/** What the page loads. Every section read is logged, with its months. */
export type ReportServices = {
  /** The filters' choices and the sections the user may see. */
  options(signal?: AbortSignal): Promise<ReportOptions>
  volume(query: SectionQuery, signal?: AbortSignal): Promise<ReportVolume>
  readiness(months: ReportMonths, signal?: AbortSignal): Promise<ReportReadiness>
  /** These three only for those whose sections include them. */
  performance(query: SectionQuery, signal?: AbortSignal): Promise<ReportPerformance>
  clinics(query: SectionQuery, signal?: AbortSignal): Promise<ReportClinics>
  cost(query: SectionQuery, signal?: AbortSignal): Promise<ReportCost>
  /** One of a section's tables as CSV. Logged before it is sent. */
  file(section: string, table: string, query: SectionQuery): Promise<ExportedFile>
}

export const apiReportServices: ReportServices = {
  options: (signal) => reportsJson<ReportOptions>('/options', { signal }),
  volume: (query, signal) => reportsJson<ReportVolume>('/volume', { query, signal }),
  readiness: (months, signal) => reportsJson<ReportReadiness>('/readiness', { query: months, signal }),
  performance: (query, signal) => reportsJson<ReportPerformance>('/performance', { query, signal }),
  clinics: (query, signal) => reportsJson<ReportClinics>('/clinics', { query, signal }),
  cost: (query, signal) => reportsJson<ReportCost>('/cost', { query, signal }),
  file: async (section, table, query) => {
    const { blob, fileName } = await explained(requestFile(`/${section}.csv`, { query: { ...query, table }, timeoutMs: EXPORT_TIMEOUT_MS, base: BASE }))
    return { blob, fileName: fileName ?? `${section}.csv` }
  },
}
