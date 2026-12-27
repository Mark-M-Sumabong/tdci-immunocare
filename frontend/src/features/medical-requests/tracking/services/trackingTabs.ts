import { requestJson } from '../../services/http.ts'
import type { TrackingTab, TrackingTabContent } from '../types.ts'

/** Step 3's tabs made of sections (decision 6). Notes & Communication has its own endpoints. */
export interface TrackingTabService {
  get(id: number, tab: Exclude<TrackingTab, 'notes-communication'>, signal?: AbortSignal): Promise<TrackingTabContent>
}

export const apiTrackingTabService: TrackingTabService = {
  get: (id, tab, signal) => requestJson<TrackingTabContent>(`/${id}/tabs/${tab}`, { query: { context: 'tracking' }, signal }),
}
