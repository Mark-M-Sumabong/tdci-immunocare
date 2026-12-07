import { useRef, useState } from 'react'
import { ApiProblem, type MedicalRequestServices } from '../../services/index.ts'
import { describeProblem } from '../../services/http.ts'
import type { Readiness, ReadinessRule, SubmissionResult } from '../../types/medicalRequest.ts'
import type { DraftIdentity } from './formModel.ts'

/** Why the last submission didn't go through (section 14.15). */
export type SubmitProblem =
  /** A readiness rule failed; nothing was saved. */
  | { kind: 'not-ready'; rules: ReadinessRule[] }
  /** Only the slot failed: it filled up since Step 3. */
  | { kind: 'slot-taken' }
  /** The draft changed since it was loaded: reload it (the wizard's banner). */
  | { kind: 'stale-version' }
  /** Already submitted, e.g. in another tab. */
  | { kind: 'not-a-draft' }
  /** No answer (network, timeout, API down): retrying sends the same key, so it can't submit twice. */
  | { kind: 'network'; message: string }
  | { kind: 'forbidden' }
  | { kind: 'error'; message: string }

export type SubmissionData = {
  /** The attestation checkbox; sent with the submission only, never saved in the draft. */
  attested: boolean
  setAttested: (attested: boolean) => void
  submitting: boolean
  problem: SubmitProblem | null
  dismissProblem: () => void
  /** Submits the saved draft; resolves with the result, or null when it didn't go through (see `problem`). */
  submit: () => Promise<SubmissionResult | null>
}

/** A problem that got an answer: the next attempt is a new one, with a new key. */
function answered(problem: SubmitProblem): { problem: SubmitProblem; keepKey: boolean } {
  return { problem, keepKey: false }
}

function classify(error: unknown): { problem: SubmitProblem; keepKey: boolean; readiness: Readiness | null } {
  if (!(error instanceof ApiProblem)) {
    // No answer at all (offline, timeout): the server may have submitted it, so keep the key for the retry.
    return { problem: { kind: 'network', message: describeProblem(error) }, keepKey: true, readiness: null }
  }
  const readiness = error.readiness
  switch (error.kind) {
    case 'validation':
      return error.code === 'not-ready'
        ? { ...answered({ kind: 'not-ready', rules: readiness?.rules.filter((rule) => !rule.passed) ?? [] }), readiness }
        : { ...answered({ kind: 'error', message: error.message }), readiness: null }
    case 'conflict':
      if (error.conflictCode === 'slot-taken') {
        return { ...answered({ kind: 'slot-taken' }), readiness }
      }
      return { ...answered(error.conflictCode === 'stale-version' ? { kind: 'stale-version' } : { kind: 'not-a-draft' }), readiness: null }
    case 'forbidden':
      return { ...answered({ kind: 'forbidden' }), readiness: null }
    case 'unavailable':
      // 5xx: the server may or may not have finished; the same key makes the retry safe.
      return { problem: { kind: 'network', message: error.message }, keepKey: true, readiness: null }
    default:
      return { ...answered({ kind: 'error', message: error.message }), readiness: null }
  }
}

/**
 * Step 5's submission (section 14.6): one Idempotency-Key per attempt, reused when the last attempt got no answer, so
 * a retry after a network error answers the first success instead of submitting twice. A second click while one is
 * running does nothing. A readiness answered with a refusal is handed to `onReadiness` (the rail shows it).
 */
export function useSubmissionData(
  services: MedicalRequestServices,
  draft: DraftIdentity | null,
  onReadiness: (readiness: Readiness) => void,
): SubmissionData {
  const [attested, setAttested] = useState(false)
  const [submitting, setSubmitting] = useState(false)
  const [problem, setProblem] = useState<SubmitProblem | null>(null)
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  const submit = async (): Promise<SubmissionResult | null> => {
    if (draft === null || running.current) {
      return null
    }
    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setSubmitting(true)
    setProblem(null)
    try {
      const result = await services.submission.submit(draft.id, { version: draft.version, attested }, key)
      pendingKey.current = null
      return result
    } catch (error: unknown) {
      const outcome = classify(error)
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      if (outcome.readiness) {
        onReadiness(outcome.readiness)
      }
      setProblem(outcome.problem)
      return null
    } finally {
      running.current = false
      setSubmitting(false)
    }
  }

  return { attested, setAttested, submitting, problem, dismissProblem: () => setProblem(null), submit }
}
