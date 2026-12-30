import { t } from '../../../i18n/i18n.ts'
import { ApiProblem, requestJson } from '../../medical-requests/services/http.ts'
import type { WorkforceFilterOptions, WorkforceFilters, WorkforceList, WorkforceSummary } from '../types.ts'

const BASE = '/api/workforce-readiness'

type Options = Omit<NonNullable<Parameters<typeof requestJson>[1]>, 'base'>

/** A refusal reads as one about this page; the shared client's text is about medical requests. */
async function workforceJson<T>(path: string, options: Options): Promise<T> {
  try {
    return await requestJson<T>(path, { ...options, base: BASE })
  } catch (error) {
    if (error instanceof ApiProblem && error.kind === 'forbidden') {
      throw new ApiProblem('forbidden', error.status, t('workforce.refused'), { traceId: error.traceId, code: error.code })
    }
    throw error
  }
}

export type WorkforceListQuery = WorkforceFilters & { sort: string; page: number; pageSize: number }

/** What the page loads. Every page of the list read is logged with the crew members on it. */
export type WorkforceServices = {
  list(query: WorkforceListQuery, signal?: AbortSignal): Promise<WorkforceList>
  /** The tiles, charts and vessels. The server keeps them for a minute. */
  summary(signal?: AbortSignal): Promise<WorkforceSummary>
  filterOptions(signal?: AbortSignal): Promise<WorkforceFilterOptions>
}

export const apiWorkforceServices: WorkforceServices = {
  list: (query, signal) => workforceJson<WorkforceList>('', { query, signal }),
  summary: (signal) => workforceJson<WorkforceSummary>('/summary', { signal }),
  filterOptions: (signal) => workforceJson<WorkforceFilterOptions>('/filters', { signal }),
}
