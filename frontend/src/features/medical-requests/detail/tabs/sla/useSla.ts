import { useEffect, useRef } from 'react'
import { useLoad, type Loaded } from '../../useRequestDetail.ts'
import { FOCUS_DEBOUNCE_MS, FOCUS_MIN_AGE_MS } from '../processTracking/useProcessTracking.ts'
import { apiSlaService, type SlaService } from './services/slaService.ts'
import type { SlaTabData } from './types.ts'

/**
 * The SLA & Performance tab, loaded only while it is the open tab, with Process Tracking's rules (S8): when opened,
 * after an action (the page calls `refresh`), and when the user comes back to the window, debounced and skipped when
 * the last load is recent. No polling. A refresh keeps the current data on screen until the new one.
 */
export function useSla(id: number, enabled: boolean, service: SlaService = apiSlaService): Loaded<SlaTabData> {
  const lastLoadedAt = useRef(0)
  const loaded = useLoad<SlaTabData>(`sla:${id}`, enabled, async (signal) => {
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
