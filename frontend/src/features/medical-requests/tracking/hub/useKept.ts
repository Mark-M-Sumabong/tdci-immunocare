import { useEffect, useState } from 'react'
import { describeProblem } from '../../services/http.ts'

export type Kept<T> = {
  /** The last answer, also while the next one loads; null before the first and after a failure. */
  value: T | null
  /** Whether an answer to the current question is on the way. */
  busy: boolean
  error: string | null
  retry: () => void
}

/** Loads `load` whenever `key` changes, keeping the last answer on screen meanwhile; a late answer to an older key is dropped. */
export function useKept<T>(key: string, load: (signal: AbortSignal) => Promise<T>): Kept<T> {
  const [attempt, setAttempt] = useState(0)
  const [result, setResult] = useState<{ key: string; value: T | null; error: string | null } | null>(null)
  const fullKey = `${key}#${attempt}`

  useEffect(() => {
    const controller = new AbortController()
    load(controller.signal).then(
      (value) => {
        if (!controller.signal.aborted) {
          setResult({ key: fullKey, value, error: null })
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setResult({ key: fullKey, value: null, error: describeProblem(error) })
        }
      },
    )
    return () => controller.abort()
    // `load` is rebuilt on every render; the key names everything it depends on.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [fullKey])

  const busy = result?.key !== fullKey
  return { value: result?.value ?? null, busy, error: busy ? null : (result?.error ?? null), retry: () => setAttempt((count) => count + 1) }
}
