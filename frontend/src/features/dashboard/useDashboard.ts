import { useEffect, useState } from 'react'
import { describeApiError } from '../../api/apiError.ts'
import { DASHBOARD_TIMEOUT_MS, getDashboard, type DashboardData } from '../../api/dashboard.ts'

export type DashboardState =
  /** First load, nothing to show yet. */
  | { kind: 'loading' }
  /** Figures loaded. While refreshing they stay on screen; a failed refresh keeps them and sets refreshError. */
  | { kind: 'ready'; data: DashboardData; refreshing: boolean; refreshError: string | null }
  /** The first load failed. */
  | { kind: 'error'; message: string }

/** Loads the dashboard on mount and whenever refresh() is called. */
export function useDashboard(): { state: DashboardState; refresh: () => void } {
  const [state, setState] = useState<DashboardState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()

    getDashboard(controller.signal).then(
      (data) => setState({ kind: 'ready', data, refreshing: false, refreshError: null }),
      (error: unknown) => {
        if (controller.signal.aborted) {
          return
        }
        const message = describeApiError(error, DASHBOARD_TIMEOUT_MS)
        setState((previous) =>
          previous.kind === 'ready'
            ? { ...previous, refreshing: false, refreshError: message }
            : { kind: 'error', message },
        )
      },
    )

    return () => controller.abort()
  }, [attempt])

  const refresh = () => {
    setState((previous) =>
      previous.kind === 'ready' ? { ...previous, refreshing: true, refreshError: null } : { kind: 'loading' },
    )
    setAttempt((value) => value + 1)
  }

  return { state, refresh }
}
