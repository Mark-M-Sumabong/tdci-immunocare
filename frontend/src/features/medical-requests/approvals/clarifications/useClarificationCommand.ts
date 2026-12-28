import { useRef, useState } from 'react'
import { classifyClarificationProblem, type ClarificationProblem } from './clarificationText.ts'

/**
 * Sends one command at a time with an Idempotency-Key, kept only while the last attempt got no answer: trying again
 * then never asks or answers twice.
 */
export function useClarificationCommand(fields: readonly string[], onChanged: () => void) {
  const [busy, setBusy] = useState<string | null>(null)
  const [problem, setProblem] = useState<ClarificationProblem | null>(null)
  const running = useRef(false)
  const pending = useRef<string | null>(null)

  const run = async <T,>(name: string, send: (idempotencyKey: string) => Promise<T>, onDone: (value: T) => void) => {
    if (running.current) {
      return
    }
    running.current = true
    pending.current ??= crypto.randomUUID()
    setBusy(name)
    setProblem(null)
    try {
      const value = await send(pending.current)
      pending.current = null
      onDone(value)
    } catch (error: unknown) {
      const outcome = classifyClarificationProblem(error, fields)
      if (!outcome.keepKey) {
        pending.current = null
      }
      setProblem(outcome)
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(null)
    }
  }

  return { busy, problem, clear: () => setProblem(null), run }
}
