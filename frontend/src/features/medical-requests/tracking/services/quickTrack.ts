import { requestJson } from '../../services/http.ts'
import type { QuickTrack } from '../types.ts'

/** The Quick Track presets the user may see, with their counts (decision 5). The server keeps them for a minute. */
export interface QuickTrackService {
  get(signal?: AbortSignal): Promise<QuickTrack>
}

export const apiQuickTrackService: QuickTrackService = {
  get: (signal) => requestJson<QuickTrack>('/quick-track', { signal }),
}
