import { useEffect, useRef, useState } from 'react'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import { ApiProblem, describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { MedicalRequestStatus } from '../types/medicalRequest.ts'
import type { CancelReason, DecisionResult } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'

/** The note's limit, as the API checks it (C3). */
export const CANCEL_NOTE_MAX = 500

type CancelDialogProps = {
  requestId: number
  requestNumber: string
  /** The frame's status: a Scheduled request gets the clinic warning (C5). */
  status: MedicalRequestStatus
  /** The frame's version; updated when the page reloads after a conflict. */
  version: number
  service: RequestDetailService
  onClose: () => void
  /** The request was cancelled (or this attempt replayed an earlier answer). */
  onCancelled: (result: DecisionResult) => void
  /** Someone else changed the request: the page reloads it, and the dialog stays open with a message. */
  onChanged: () => void
}

type ReasonsState = { kind: 'loading' } | { kind: 'loaded'; value: CancelReason[] } | { kind: 'error'; message: string }

type Outcome = {
  message: string | null
  fieldErrors: { reasonCode?: string; note?: string }
  /** No answer came back: the next attempt reuses the key, so the server answers the first result if it arrived. */
  keepKey: boolean
  /** The request changed: reload the page. */
  changed: boolean
}

function text(key: string, options?: Record<string, unknown>): string {
  return dt(`cancelRequest.${key}`, options)
}

function classify(error: unknown): Outcome {
  const outcome = (message: string | null, more: Partial<Outcome> = {}): Outcome => ({
    message,
    fieldErrors: {},
    keepKey: false,
    changed: false,
    ...more,
  })
  if (!(error instanceof ApiProblem)) {
    return outcome(text('problems.noAnswer', { message: describeProblem(error) }), { keepKey: true })
  }
  switch (error.kind) {
    case 'validation': {
      const reasonCode = error.fieldErrors.reasonCode?.[0]
      const note = error.fieldErrors.note?.[0]
      return reasonCode || note
        ? outcome(null, { fieldErrors: { reasonCode, note } })
        : outcome(text('problems.failed', { message: error.message }))
    }
    case 'forbidden':
      return outcome(text('problems.forbidden'))
    case 'not-found':
      return outcome(text('problems.notFound'))
    case 'conflict':
      // request-closed, wrong-status (the examination started), stale-version, or the key used for something else.
      return outcome(
        text(error.code === 'request-closed' ? 'problems.closed' : error.code === 'wrong-status' ? 'problems.started' : 'problems.changed'),
        { changed: true },
      )
    default:
      return error.status >= 500
        ? outcome(text('problems.noAnswer', { message: error.message }), { keepKey: true })
        : outcome(text('problems.failed', { message: error.message }))
  }
}

/**
 * Cancel (medical-request-actions.md, C1–C6). A reason is required, and a note with "Other". One Idempotency-Key per
 * attempt, reused when the last attempt got no answer, so a retry never cancels twice. The note is seen by everyone
 * who can open the request, so the field warns against medical details. A Scheduled request warns that the clinic
 * has to be told (C5): TODO(clinic-integration).
 */
export function CancelDialog({ requestId, requestNumber, status, version, service, onClose, onCancelled, onChanged }: CancelDialogProps) {
  const [reasons, setReasons] = useState<ReasonsState>({ kind: 'loading' })
  const [attempt, setAttempt] = useState(0)
  const [reasonCode, setReasonCode] = useState('')
  const [note, setNote] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Outcome['fieldErrors']>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    service.cancelReasons(requestId, controller.signal).then(
      (value) => setReasons({ kind: 'loaded', value }),
      (problem: unknown) => {
        if (!controller.signal.aborted) {
          setReasons({ kind: 'error', message: describeProblem(problem) })
        }
      },
    )
    return () => controller.abort()
  }, [requestId, service, attempt])

  const reasonList = reasons.kind === 'loaded' ? reasons.value : []
  const noteRequired = reasonList.find((reason) => reason.code === reasonCode)?.requiresNote ?? false

  const submit = async () => {
    if (running.current) {
      return
    }
    const trimmed = note.trim()
    const errors: Outcome['fieldErrors'] = {}
    if (reasonCode === '') {
      errors.reasonCode = text('reasonRequired')
    }
    if (noteRequired && trimmed === '') {
      errors.note = text('noteRequired')
    }
    if (errors.reasonCode || errors.note) {
      setFieldErrors(errors)
      return
    }
    running.current = true
    const key = pendingKey.current ?? crypto.randomUUID()
    pendingKey.current = key
    setBusy(true)
    setError(null)
    setFieldErrors({})
    try {
      const result = await service.cancel(requestId, { version, reasonCode, note: trimmed === '' ? null : trimmed }, key)
      pendingKey.current = null
      onCancelled(result)
    } catch (problem: unknown) {
      const outcome = classify(problem)
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      setError(outcome.message)
      setFieldErrors(outcome.fieldErrors)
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
      cancelLabel={text('keep')}
      busy={busy}
      error={error}
      tone="danger"
      submitDisabled={reasons.kind !== 'loaded'}
    >
      {status === 'Scheduled' ? (
        <InfoCallout tone="warning" title={text('scheduledTitle')}>
          <p>{text('scheduledMessage')}</p>
        </InfoCallout>
      ) : null}
      <SelectField
        label={text('reason')}
        name="reasonCode"
        options={reasonList.map((reason) => ({ value: reason.code, label: reason.name }))}
        placeholder={reasons.kind === 'loading' ? text('reasonsLoading') : text('reasonPlaceholder')}
        value={reasonCode}
        onChange={(value) => {
          setReasonCode(value)
          setFieldErrors((current) => ({ ...current, reasonCode: undefined, note: undefined }))
        }}
        required
        requiredText={text('required')}
        error={fieldErrors.reasonCode ?? (reasons.kind === 'error' ? text('reasonsFailed', { message: reasons.message }) : undefined)}
        disabled={busy || reasons.kind !== 'loaded'}
      />
      {reasons.kind === 'error' ? (
        <button type="button" className="button button--small" onClick={() => {
            setReasons({ kind: 'loading' })
            setAttempt((a) => a + 1)
          }}>
          {text('retry')}
        </button>
      ) : null}
      <TextareaWithCounter
        label={noteRequired ? text('note') : text('noteOptional')}
        name="note"
        value={note}
        onChange={(next) => {
          setNote(next)
          setFieldErrors((current) => ({ ...current, note: undefined }))
        }}
        maxLength={CANCEL_NOTE_MAX}
        required={noteRequired}
        requiredText={text('required')}
        hint={text('warning')}
        error={fieldErrors.note}
        disabled={busy}
        formatCount={(used, max) => text('count', { used, max })}
        formatRemaining={(left) => text('remaining', { count: left })}
      />
    </FormDialog>
  )
}
