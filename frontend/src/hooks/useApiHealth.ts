import { useEffect, useState } from 'react'
import { describeApiError } from '../api/apiError.ts'
import { getApiHealth, HEALTH_TIMEOUT_MS } from '../api/health.ts'

export type ApiHealth =
  | { kind: 'checking' }
  | { kind: 'healthy' }
  | { kind: 'unavailable'; message: string }

/** Checks the API health endpoint on mount and whenever recheck() is called. */
export function useApiHealth(): { health: ApiHealth; recheck: () => void } {
  const [health, setHealth] = useState<ApiHealth>({ kind: 'checking' })
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    const controller = new AbortController()

    getApiHealth(controller.signal).then(
      (result) =>
        setHealth(
          result.status === 'Healthy'
            ? { kind: 'healthy' }
            : { kind: 'unavailable', message: `The API reported "${result.status}".` },
        ),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setHealth({ kind: 'unavailable', message: describeApiError(error, HEALTH_TIMEOUT_MS) })
        }
      },
    )

    return () => controller.abort()
  }, [attempt])

  const recheck = () => {
    setHealth({ kind: 'checking' })
    setAttempt((value) => value + 1)
  }

  return { health, recheck }
}
