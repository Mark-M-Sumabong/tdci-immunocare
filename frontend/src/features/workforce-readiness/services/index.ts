import { t } from '../../../i18n/i18n.ts'
import type { ApiSchemas } from '../../../api/apiTypes.ts'
import { ApiProblem, requestFile, requestJson } from '../../medical-requests/services/http.ts'
import type { WorkforceCrew, WorkforceFilterOptions, WorkforceFilters, WorkforceList, WorkforceSummary } from '../types.ts'

const BASE = '/api/workforce-readiness'
const EXPORT_TIMEOUT_MS = 60_000

type Options = Omit<NonNullable<Parameters<typeof requestJson>[1]>, 'base'>

/** A refusal reads as one about this page; the shared client's text is about medical requests. */
export async function refusalNamed<T>(answer: Promise<T>, textKey = 'workforce.refused'): Promise<T> {
  try {
    return await answer
  } catch (error) {
    if (error instanceof ApiProblem && error.kind === 'forbidden') {
      throw new ApiProblem('forbidden', error.status, t(textKey), { traceId: error.traceId, code: error.code })
    }
    throw error
  }
}

const workforceJson = <T>(path: string, options: Options) => refusalNamed(requestJson<T>(path, { ...options, base: BASE }))

export type ExportedFile = { blob: Blob; fileName: string }
export type WorkforceListQuery = WorkforceFilters & { sort: string; page: number; pageSize: number }

/** What the page loads. Every page of the list read is logged with the crew members on it. */
export type WorkforceServices = {
  list(query: WorkforceListQuery, signal?: AbortSignal): Promise<WorkforceList>
  /** The tiles, charts and vessels. The server keeps them for a minute. */
  summary(signal?: AbortSignal): Promise<WorkforceSummary>
  filterOptions(signal?: AbortSignal): Promise<WorkforceFilterOptions>
  /** The side panel. Every one opened is logged. */
  crew(crewId: number, signal?: AbortSignal): Promise<WorkforceCrew>
  /** The whole filtered list as a CSV file, logged before it is sent. Refused above 5,000 rows. */
  exportList(filters: WorkforceFilters, sort: string): Promise<ExportedFile>
}

export const apiWorkforceServices: WorkforceServices = {
  list: (query, signal) => workforceJson<WorkforceList>('', { query, signal }),
  summary: (signal) => workforceJson<WorkforceSummary>('/summary', { signal }),
  filterOptions: (signal) => workforceJson<WorkforceFilterOptions>('/filters', { signal }),
  crew: (crewId, signal) => workforceJson<WorkforceCrew>(`/${crewId}`, { signal }),
  exportList: async (filters, sort) => {
    const { blob, fileName } = await refusalNamed(requestFile('/export.csv', { query: { ...filters, sort }, timeoutMs: EXPORT_TIMEOUT_MS, base: BASE }))
    return { blob, fileName: fileName ?? 'workforce-readiness.csv' }
  },
}

/** What a new medical request starts with (W-4): the crew member and purpose, nothing about their record. */
export const loadRequestStart = (crewId: number, signal?: AbortSignal) =>
  workforceJson<ApiSchemas['WorkforceRequestStartView']>(`/${crewId}/request-start`, { signal })
