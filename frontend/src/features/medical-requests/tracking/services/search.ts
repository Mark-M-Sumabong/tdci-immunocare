import { requestJson } from '../../services/http.ts'
import type { TrackingSearchQuery, TrackingSearchResult } from '../types.ts'

/** Step 1's search, among everything the user can open. The server logs the crew members found, never the text searched for. */
export interface RequestSearchService {
  /** Nothing found is an empty list, whether the request doesn't exist or isn't visible. Throws ApiProblem 'validation' for bad parameters. */
  search(query: TrackingSearchQuery, signal?: AbortSignal): Promise<TrackingSearchResult>
}

export const apiRequestSearchService: RequestSearchService = {
  search: (query, signal) => requestJson<TrackingSearchResult>('/search', { query: { ...query, mine: query.mine ? 'true' : undefined }, signal }),
}
