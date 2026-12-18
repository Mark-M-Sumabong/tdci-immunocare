import { useEffect, useState } from 'react'
import { ApiProblem } from '../services/index.ts'
import { describeProblem } from '../services/http.ts'
import { apiRequestDetailService, type RequestDetailService } from '../services/requestDetailService.ts'
import type { DocumentsTabSections, RequestDetailsTab, RequestFrame, RequestOverview } from '../types/requestDetail.ts'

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

export type Loaded<T> = {
  state: LoadState<T>
  /** Loads again, showing "loading" meanwhile (after a failure). */
  retry: () => void
  /** Loads again while the current value stays on screen (after a decision changed the request). */
  refresh: () => void
}

/**
 * Loads `load` while `enabled`, again on `retry` or `refresh`. A result is kept with the key it was loaded for, so a
 * stale answer (an older id or attempt) is never shown; only a refresh keeps the last loaded value until the new one.
 */
export function useLoad<T>(key: string, enabled: boolean, load: (signal: AbortSignal) => Promise<T>): Loaded<T> {
  const [attempt, setAttempt] = useState({ count: 0, quiet: false })
  const [loaded, setLoaded] = useState<{ key: string; state: LoadState<T> } | null>(null)
  const fullKey = `${key}:${attempt.count}`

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

  const current =
    loaded !== null &&
    (loaded.key === fullKey || (attempt.quiet && loaded.key.startsWith(`${key}:`) && loaded.state.kind === 'loaded'))
  return {
    state: current ? loaded.state : { kind: 'loading' },
    retry: () => setAttempt((a) => ({ count: a.count + 1, quiet: false })),
    refresh: () => setAttempt((a) => ({ count: a.count + 1, quiet: true })),
  }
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

/** The Request Details tab (medical-request-details-tab.md), loaded only while it is the open tab. */
export function useRequestDetailsTab(id: number, enabled: boolean, service: RequestDetailService = apiRequestDetailService) {
  return useLoad<RequestDetailsTab>(`request-details:${id}`, enabled, (signal) => service.requestDetails(id, signal))
}

/** The Documents tab (medical-request-detail.md, section 14), loaded only while it is the open tab; `history` adds superseded documents. */
export function useDocumentsTab(id: number, enabled: boolean, history: boolean, service: RequestDetailService = apiRequestDetailService) {
  return useLoad<DocumentsTabSections>(`documents:${id}:${history}`, enabled, (signal) => service.documents(id, history, signal))
}
