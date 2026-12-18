import { useEffect, useRef } from 'react'
import { useLoad, type Loaded } from '../../useRequestDetail.ts'
import { apiProcessTrackingService, type ProcessTrackingService } from './services/processTrackingService.ts'
import type { ProcessTrackingTabData } from './types.ts'

/** Coming back to the window refreshes after this pause, so a quick tab switch causes one load, not several (D8). */
export const FOCUS_DEBOUNCE_MS = 1000

/** No refresh on return when the tab was loaded less than this long ago (D8). */
export const FOCUS_MIN_AGE_MS = 30_000

/**
 * The Process Tracking tab, loaded only while it is the open tab (D8): when opened, after an action (the page calls
 * `refresh`), and when the user comes back to the window (focus, or the browser tab becoming visible), debounced and
 * skipped when the last load is recent. No polling. A refresh keeps the current data on screen until the new one.
 */
export function useProcessTracking(id: number, enabled: boolean, service: ProcessTrackingService = apiProcessTrackingService): Loaded<ProcessTrackingTabData> {
  const lastLoadedAt = useRef(0)
  const loaded = useLoad<ProcessTrackingTabData>(`process-tracking:${id}`, enabled, async (signal) => {
    const value = await service.get(id, signal)
    lastLoadedAt.current = Date.now()
    return value
  })

  const refresh = useRef(loaded.refresh)
  useEffect(() => {
    refresh.current = loaded.refresh
  })

  useEffect(() => {
    if (!enabled) {
      return
    }
    let timer: number | undefined
    const onReturn = () => {
      if (document.visibilityState !== 'visible') {
        return
      }
      window.clearTimeout(timer)
      timer = window.setTimeout(() => {
        if (Date.now() - lastLoadedAt.current >= FOCUS_MIN_AGE_MS) {
          refresh.current()
        }
      }, FOCUS_DEBOUNCE_MS)
    }
    window.addEventListener('focus', onReturn)
    document.addEventListener('visibilitychange', onReturn)
    return () => {
      window.clearTimeout(timer)
      window.removeEventListener('focus', onReturn)
      document.removeEventListener('visibilitychange', onReturn)
    }
  }, [enabled])

  return loaded
}
