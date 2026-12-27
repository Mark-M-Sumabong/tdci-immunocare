import { useRef, useState } from 'react'
import { classifyActionProblem } from '../../../detail/actions/actionProblems.ts'
import type { TrackingChange } from '../../types.ts'

/**
 * Sends one of step 4's own commands, one at a time, and keeps its refusal for the form. The same content keeps its key
 * after no answer, so trying again never does it twice.
 */
export function useTrackingCommand(fields: readonly string[], onChanged: () => void) {
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)
  const attempt = useRef<{ body: string; key: string } | null>(null)

  /** Null when it was refused or got no answer. */
  const run = async (content: unknown, send: (key: string) => Promise<TrackingChange>): Promise<TrackingChange | null> => {
    if (running.current) {
      return null
    }
    running.current = true
    setBusy(true)
    setError(null)
    setFieldErrors({})
    const body = JSON.stringify(content)
    const present = attempt.current?.body === body ? attempt.current : { body, key: crypto.randomUUID() }
    attempt.current = present
    try {
      const change = await send(present.key)
      attempt.current = null
      return change
    } catch (problem: unknown) {
      const outcome = classifyActionProblem(problem, fields)
      if (!outcome.keepKey) {
        attempt.current = null
      }
      setError(outcome.message)
      setFieldErrors(outcome.fieldErrors)
      if (outcome.changed) {
        onChanged()
      }
      return null
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  return { busy, error, fieldErrors, setFieldErrors, run }
}
