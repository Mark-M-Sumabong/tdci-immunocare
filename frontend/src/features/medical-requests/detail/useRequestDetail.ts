import { useEffect, useState } from 'react'
import { ApiProblem } from '../services/index.ts'
import { describeProblem } from '../services/http.ts'
import { apiRequestDetailService, type RequestDetailService } from '../services/requestDetailService.ts'
import type { RequestFrame, RequestOverview } from '../types/requestDetail.ts'

export type LoadState<T> =
  | { kind: 'loading' }
  | { kind: 'loaded'; value: T }
  | { kind: 'not-found' }
  | { kind: 'forbidden' }
  | { kind: 'error'; message: string }

function toFailure(error: unknown): LoadState<never> {
  if (error instanceof ApiProblem && error.kind === 'not-found') {
    return { kind: 'not-found' }
  }
  if (error instanceof ApiProblem && error.kind === 'forbidden') {
    return { kind: 'forbidden' }
  }
  return { kind: 'error', message: describeProblem(error) }
}

/**
 * Loads `load` while `enabled`, again on `retry`. A result is kept with the key it was loaded for, so a stale answer
 * (an older id or attempt) is never shown.
 */
function useLoad<T>(
  key: string,
  enabled: boolean,
  load: (signal: AbortSignal) => Promise<T>,
): { state: LoadState<T>; retry: () => void } {
  const [attempt, setAttempt] = useState(0)
  const [loaded, setLoaded] = useState<{ key: string; state: LoadState<T> } | null>(null)
  const fullKey = `${key}:${attempt}`

  useEffect(() => {
    if (!enabled) {
      return
    }
    const controller = new AbortController()
    load(controller.signal).then(
      (value) => setLoaded({ key: fullKey, state: { kind: 'loaded', value } }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setLoaded({ key: fullKey, state: toFailure(error) })
        }
      },
    )
    return () => controller.abort()
    // `load` is rebuilt on every render; the key names everything it depends on.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [fullKey, enabled])

  return { state: loaded?.key === fullKey ? loaded.state : { kind: 'loading' }, retry: () => setAttempt((a) => a + 1) }
}

/** GET /{id}: the page frame. Each load writes one access-log entry (decision 7), so it runs once per page load. */
export function useRequestFrame(id: number, service: RequestDetailService = apiRequestDetailService) {
  return useLoad<RequestFrame>(`frame:${id}`, true, (signal) => service.frame(id, signal))
}

/**
 * GET /{id}/overview, once `enabled`: only after the frame has loaded, so the frame's access-log entry is already
 * there and the overview doesn't add a second one.
 */
export function useRequestOverview(id: number, enabled: boolean, service: RequestDetailService = apiRequestDetailService) {
  return useLoad<RequestOverview>(`overview:${id}`, enabled, (signal) => service.overview(id, signal))
}
