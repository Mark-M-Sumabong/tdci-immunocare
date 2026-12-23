import { useEffect, useRef, type RefObject } from 'react'

/** Coming back to the window refreshes after this pause, so a quick tab switch causes one load, not several (D8). */
export const FOCUS_DEBOUNCE_MS = 1000

/** No refresh on return when the data was loaded less than this long ago (D8). */
export const FOCUS_MIN_AGE_MS = 30_000

/**
 * Refreshes when the user comes back to the window (focus, or the browser tab becoming visible), debounced and skipped
 * when the last load is recent. No polling. Used by the Process Tracking and SLA tabs (platform-hardening.md, 2.5).
 * @param lastLoadedAt When the data was last loaded (`Date.now()`), kept up to date by the caller's loader.
 */
export function useRefreshOnReturn(enabled: boolean, refresh: () => void, lastLoadedAt: RefObject<number>): void {
  // The latest refresh, without restarting the listeners each render.
  const latestRefresh = useRef(refresh)
  useEffect(() => {
    latestRefresh.current = refresh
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
          latestRefresh.current()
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
  }, [enabled, lastLoadedAt])
}
