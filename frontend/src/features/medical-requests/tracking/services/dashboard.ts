import { requestJson } from '../../services/http.ts'
import type { RequestDashboard, TrackingScope } from '../types.ts'

/** The hub's tiles (decision 4): the scope's requests submitted between two days. The server keeps them for a minute. */
export interface TrackingDashboardService {
  get(scope: TrackingScope, from: string, to: string, signal?: AbortSignal): Promise<RequestDashboard>
}

export const apiTrackingDashboardService: TrackingDashboardService = {
  get: (scope, from, to, signal) => requestJson<RequestDashboard>('/dashboard', { query: { scope, from, to }, signal }),
}
