import { useEffect, useState } from 'react'
import { getApiHealth } from '../api/health.ts'

export type ApiHealth =
  | { kind: 'checking' }
  | { kind: 'healthy' }
  | { kind: 'unavailable'; message: string }

function describeError(error: unknown): string {
  if (error instanceof DOMException && error.name === 'TimeoutError') {
    return 'The API did not respond within 10 seconds.'
  }
  if (error instanceof Error && error.message.startsWith('The API')) {
    return error.message
  }
  return 'The API is unavailable. Make sure it is running.'
}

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
          setHealth({ kind: 'unavailable', message: describeError(error) })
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
