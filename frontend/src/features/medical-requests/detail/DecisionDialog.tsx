import { useRef, useState } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import { ApiProblem, describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { DecisionResult, RequestDecision } from '../types/requestDetail.ts'
import { alreadyDecided, dt } from './detailText.ts'

/** The note's and the reason's limit, as the API checks it (section 9.3). */
export const DECISION_TEXT_MAX = 500

type DecisionDialogProps = {
  decision: RequestDecision
  requestId: number
  requestNumber: string
  /** The frame's version; updated when the page reloads after a conflict. */
  version: number
  service: RequestDetailService
  onClose: () => void
  /** The request was approved or rejected (or this attempt replayed an earlier answer). */
  onDecided: (result: DecisionResult) => void
  /** Someone else changed the request: the page reloads it, and the dialog stays open with a message. */
  onChanged: () => void
  /** Opens the Documents tab, offered when approval waits on unverified documents (D4). */
  onOpenDocuments?: () => void
}

type Outcome = {
  message: string | null
  fieldError: string | null
  /** No answer came back: the next attempt reuses the key, so the server answers the first result if it arrived. */
  keepKey: boolean
  /** The request changed: reload the page. */
  changed: boolean
  /** Approval waits on these documents (D4): the dialog offers the Documents tab. */
  unverified: boolean
}

function classify(error: unknown, field: 'note' | 'reason'): Outcome {
  const outcome = (message: string | null, more: Partial<Outcome> = {}): Outcome => ({
    message,
    fieldError: null,
    keepKey: false,
    changed: false,
    unverified: false,
    ...more,
  })
  if (!(error instanceof ApiProblem)) {
    return outcome(dt('decision.problems.noAnswer', { message: describeProblem(error) }), { keepKey: true })
  }
  switch (error.kind) {
    case 'validation': {
      const fieldError = error.fieldErrors[field]?.[0] ?? null
      return fieldError ? outcome(null, { fieldError }) : outcome(dt('decision.problems.failed', { message: error.message }))
    }
    case 'forbidden':
      return outcome(dt(error.code === 'own-request' ? 'decision.problems.ownRequest' : 'decision.problems.forbidden'))
    case 'not-found':
      return outcome(dt('decision.problems.notFound'))
    case 'conflict':
      if (error.code === 'documents-not-verified') {
        const list = error.missing.map((m) => dt('decision.problems.unverifiedItem', { name: m.documentType, state: dt(`decision.problems.unverifiedState.${m.state}`) }))
        return outcome(dt('decision.problems.documentsNotVerified', { list: list.join('; ') }), { unverified: true })
      }
      if (error.decided) {
        return outcome(alreadyDecided(error.decided), { changed: true })
      }
      if (error.code === 'clarification-open') {
        return outcome(dt('decision.problems.clarificationOpen'), { changed: true })
      }
      // not-pending-approval, stale-version, or the key already used for the other decision.
      return outcome(dt('decision.problems.changed'), { changed: true })
    default:
      return error.status >= 500
        ? outcome(dt('decision.problems.noAnswer', { message: error.message }), { keepKey: true })
        : outcome(dt('decision.problems.failed', { message: error.message }))
  }
}

/**
 * The Approve or Reject dialog (section 9.2, A6). One Idempotency-Key per attempt, reused when the last attempt got
 * no answer, so a retry never decides twice. The note is optional; the reason is required. Both are seen by everyone
 * who can open the request and kept in the history, so the field warns against medical details.
 */
export function DecisionDialog({ decision, requestId, requestNumber, version, service, onClose, onDecided, onChanged, onOpenDocuments }: DecisionDialogProps) {
  const field = decision === 'approve' ? 'note' : 'reason'
  const text = (key: string, options?: Record<string, unknown>) => dt(`decision.${decision}.${key}`, options)
  const [value, setValue] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldError, setFieldError] = useState<string | null>(null)
  const [unverified, setUnverified] = useState(false)
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  const submit = async () => {
    if (running.current) {
      return
    }
    const trimmed = value.trim()
    if (decision === 'reject' && trimmed === '') {
      setFieldError(text('reasonRequired'))
      return
    }
    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setBusy(true)
    setError(null)
    setFieldError(null)
    try {
      const result =
        decision === 'approve'
          ? await service.approve(requestId, { version, note: trimmed === '' ? null : trimmed }, key)
          : await service.reject(requestId, { version, reason: trimmed }, key)
      pendingKey.current = null
      onDecided(result)
    } catch (problem: unknown) {
      const outcome = classify(problem, field)
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      setError(outcome.message)
      setFieldError(outcome.fieldError)
      setUnverified(outcome.unverified)
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  return (
    <FormDialog
      title={text('title', { number: requestNumber })}
      description={<p>{text('description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={text('submit')}
      busyLabel={text('busy')}
      cancelLabel={dt('decision.cancel')}
      busy={busy}
      error={error}
      tone={decision === 'reject' ? 'danger' : 'primary'}
    >
      <TextareaWithCounter
        label={text('label')}
        name={field}
        value={value}
        onChange={(next) => {
          setValue(next)
          setFieldError(null)
        }}
        maxLength={DECISION_TEXT_MAX}
        required={decision === 'reject'}
        requiredText={dt('decision.required')}
        hint={text('warning')}
        error={fieldError ?? undefined}
        disabled={busy}
        formatCount={(used, max) => dt('decision.count', { used, max })}
        formatRemaining={(left) => dt('decision.remaining', { count: left })}
      />
      {unverified && onOpenDocuments ? (
        <button type="button" className="button button--small" onClick={onOpenDocuments}>
          {dt('decision.problems.openDocuments')}
        </button>
      ) : null}
    </FormDialog>
  )
}
