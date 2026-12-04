import { useEffect, useState } from 'react'
import { describeApiError } from '../../api/apiError.ts'
import { AUDIT_TIMEOUT_MS, type AuditPage } from '../../api/audit.ts'

export type AuditLogState<T> =
  | { kind: 'loading' }
  /** Loaded. `more` is true while older entries are being added; `moreError` when that failed. */
  | { kind: 'ready'; items: T[]; nextBefore: number | null; more: boolean; moreError: string | null }
  | { kind: 'error'; message: string }

type Loader<T> = (before: number | null, signal: AbortSignal) => Promise<AuditPage<T>>

/**
 * Loads the newest page for the current filter and adds older pages on request. `filterKey` must change when
 * the filter does (the loader itself is recreated on every render); null loads nothing (e.g. a hidden tab).
 * A new filter starts again from the newest entries; a response for an old filter is ignored.
 */
export function useAuditLog<T>(
  load: Loader<T>,
  filterKey: string | null,
): { state: AuditLogState<T>; loadOlder: () => void; reload: () => void } {
  const [state, setState] = useState<AuditLogState<T>>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  // The request for older entries: the `before` id, or null when none is wanted.
  const [olderFrom, setOlderFrom] = useState<number | null>(null)
  const [loaded, setLoaded] = useState({ filterKey, attempt })

  // A new filter or a reload shows the loading state at once (React's "adjust state during render" pattern).
  if (loaded.filterKey !== filterKey || loaded.attempt !== attempt) {
    setLoaded({ filterKey, attempt })
    setState({ kind: 'loading' })
    setOlderFrom(null)
  }

  useEffect(() => {
    if (filterKey === null) {
      return
    }
    const controller = new AbortController()
    load(null, controller.signal).then(
      (page) => setState({ kind: 'ready', items: page.items, nextBefore: page.nextBefore, more: false, moreError: null }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setState({ kind: 'error', message: describeApiError(error, AUDIT_TIMEOUT_MS) })
        }
      },
    )
    return () => controller.abort()
    // The loader is recreated on every render; filterKey and attempt are what decide a new load.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [filterKey, attempt])

  useEffect(() => {
    if (olderFrom === null) {
      return
    }
    const controller = new AbortController()
    load(olderFrom, controller.signal).then(
      (page) => {
        setOlderFrom(null)
        setState((previous) =>
          previous.kind === 'ready'
            ? { kind: 'ready', items: [...previous.items, ...page.items], nextBefore: page.nextBefore, more: false, moreError: null }
            : previous,
        )
      },
      (error: unknown) => {
        if (controller.signal.aborted) {
          return
        }
        setOlderFrom(null)
        const message = describeApiError(error, AUDIT_TIMEOUT_MS)
        setState((previous) => (previous.kind === 'ready' ? { ...previous, more: false, moreError: message } : previous))
      },
    )
    return () => controller.abort()
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [olderFrom])

  const loadOlder = () => {
    if (state.kind === 'ready' && state.nextBefore !== null && !state.more) {
      setState({ ...state, more: true, moreError: null })
      setOlderFrom(state.nextBefore)
    }
  }

  const reload = () => setAttempt((value) => value + 1)

  return { state, loadOlder, reload }
}
