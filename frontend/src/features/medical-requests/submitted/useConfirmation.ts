import { useEffect, useState } from 'react'
import { ApiProblem, apiServices, type MedicalRequestServices } from '../services/index.ts'
import { describeProblem } from '../services/http.ts'
import type { SubmissionConfirmation } from '../types/medicalRequest.ts'

export type ConfirmationState =
  | { kind: 'loading' }
  | { kind: 'loaded'; request: SubmissionConfirmation }
  | { kind: 'not-found' }
  | { kind: 'error'; message: string }

/** GET .../{id}/confirmation, again on `retry` (every load is access-logged by the API). */
export function useConfirmation(id: number, services: MedicalRequestServices = apiServices): { state: ConfirmationState; retry: () => void } {
  const [attempt, setAttempt] = useState(0)
  const [loaded, setLoaded] = useState<{ key: string; state: ConfirmationState } | null>(null)
  const key = `${id}:${attempt}`

  useEffect(() => {
    const controller = new AbortController()
    services.submission.confirmation(id, controller.signal).then(
      (request) => setLoaded({ key, state: { kind: 'loaded', request } }),
      (error: unknown) => {
        if (!controller.signal.aborted) {
          setLoaded({
            key,
            state: error instanceof ApiProblem && error.kind === 'not-found' ? { kind: 'not-found' } : { kind: 'error', message: describeProblem(error) },
          })
        }
      },
    )
    return () => controller.abort()
  }, [services, id, key])

  return { state: loaded?.key === key ? loaded.state : { kind: 'loading' }, retry: () => setAttempt((a) => a + 1) }
}
