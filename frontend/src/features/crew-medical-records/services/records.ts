import type { CrewRecordList, RecordFilterOptions, RecordFilters } from '../types.ts'
import { recordsJson, type Query } from './recordsHttp.ts'

export type RecordListQuery = RecordFilters & { sort: string; page: number; pageSize: number }

/** The table (section 4). Every page read is logged with the crew members on it. */
export interface RecordsService {
  list(query: RecordListQuery, signal?: AbortSignal): Promise<CrewRecordList>
  filterOptions(signal?: AbortSignal): Promise<RecordFilterOptions>
}

/** The filters as the API's parameters; the list and the export both use it, so they always agree. */
export function filterParameters(filters: RecordFilters): Query {
  const { q, status, vessel, certificateType, expiryWithin, compliance, preset } = filters
  return { q: q?.trim(), status, vessel, certificateType, expiryWithin, compliance, preset }
}

export const apiRecordsService: RecordsService = {
  list: (query, signal) =>
    recordsJson<CrewRecordList>('', { query: { ...filterParameters(query), sort: query.sort, page: query.page, pageSize: query.pageSize }, signal }),
  filterOptions: (signal) => recordsJson<RecordFilterOptions>('/filters', { signal }),
}
