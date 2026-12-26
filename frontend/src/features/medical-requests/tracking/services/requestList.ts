import { requestJson } from '../../services/http.ts'
import type { TrackingFilterOptions, TrackingFilters, TrackingList, TrackingListQuery } from '../types.ts'

/** The hub's table (section 4.1). Every page read is logged with the crew members on it. */
export interface TrackingListService {
  /** Throws ApiProblem 'validation' for bad parameters and 'forbidden' for a scope the user may not use. */
  list(query: TrackingListQuery, signal?: AbortSignal): Promise<TrackingList>
  /** The Service Type and Clinic filters' choices: those of the requests the user can open. */
  filterOptions(signal?: AbortSignal): Promise<TrackingFilterOptions>
}

/** The filters as the API's parameters; the list, the export and the printed copy all use it, so they always agree. */
export function filterParameters(filters: TrackingFilters): Record<string, string | number | null | undefined> {
  return {
    scope: filters.scope,
    q: filters.q?.trim(),
    serviceType: filters.serviceType,
    clinicId: filters.clinicId,
    crewId: filters.crewId,
    status: filters.status,
    from: filters.from,
    to: filters.to,
  }
}

export const apiTrackingListService: TrackingListService = {
  list: (query, signal) =>
    requestJson<TrackingList>('/tracking', {
      query: {
        ...filterParameters(query),
        preset: query.preset,
        groupBy: query.groupBy,
        sort: query.groupBy ? undefined : query.sort,
        page: query.page,
        pageSize: query.pageSize,
      },
      signal,
    }),
  filterOptions: (signal) => requestJson<TrackingFilterOptions>('/tracking/filters', { signal }),
}
