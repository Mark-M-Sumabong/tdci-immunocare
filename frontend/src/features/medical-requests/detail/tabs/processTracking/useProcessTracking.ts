import { useRef } from 'react'
import { useRefreshOnReturn } from '../../../../../hooks/useRefreshOnReturn.ts'
import { useLoad, type Loaded } from '../../useRequestDetail.ts'
import { apiProcessTrackingService, type ProcessTrackingService } from './services/processTrackingService.ts'
import type { ProcessTrackingTabData } from './types.ts'

/**
 * The Process Tracking tab, loaded only while it is the open tab (D8): when opened, after an action (the page calls
 * `refresh`), and when the user comes back to the window (useRefreshOnReturn: debounced, skipped when the last load is
 * recent). No polling. A refresh keeps the current data on screen until the new one.
 */
export function useProcessTracking(id: number, enabled: boolean, service: ProcessTrackingService = apiProcessTrackingService): Loaded<ProcessTrackingTabData> {
  const lastLoadedAt = useRef(0)
  const loaded = useLoad<ProcessTrackingTabData>(`process-tracking:${id}`, enabled, async (signal) => {
    const value = await service.get(id, signal)
    lastLoadedAt.current = Date.now()
    return value
  })
  useRefreshOnReturn(enabled, loaded.refresh, lastLoadedAt)
  return loaded
}
