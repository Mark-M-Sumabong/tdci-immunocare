import { useRef } from 'react'
import { useRefreshOnReturn } from '../../../../../hooks/useRefreshOnReturn.ts'
import { useLoad, type Loaded } from '../../useRequestDetail.ts'
import { apiSlaService, type SlaService } from './services/slaService.ts'
import type { SlaTabData } from './types.ts'

/**
 * The SLA & Performance tab, loaded only while it is the open tab, with Process Tracking's rules (S8): when opened,
 * after an action (the page calls `refresh`), and when the user comes back to the window (useRefreshOnReturn). No
 * polling. A refresh keeps the current data on screen until the new one.
 */
export function useSla(id: number, enabled: boolean, service: SlaService = apiSlaService): Loaded<SlaTabData> {
  const lastLoadedAt = useRef(0)
  const loaded = useLoad<SlaTabData>(`sla:${id}`, enabled, async (signal) => {
    const value = await service.get(id, signal)
    lastLoadedAt.current = Date.now()
    return value
  })
  useRefreshOnReturn(enabled, loaded.refresh, lastLoadedAt)
  return loaded
}
