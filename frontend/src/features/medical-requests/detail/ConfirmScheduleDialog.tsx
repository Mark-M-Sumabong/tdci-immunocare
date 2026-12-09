import { useRef, useState } from 'react'
import { addMonths, monthOf } from '../../../components/calendar/calendarDates.ts'
import { SlotPicker, type SlotChoice } from '../../../components/calendar/SlotPicker.tsx'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { DecisionResult, ReadableStageDocument } from '../types/requestDetail.ts'
import {
  REFERENCE_MAX,
  REFERENCE_PATTERN,
  classifyCommandProblem,
  pickerDays,
  scheduleWarnings,
  st,
  useScheduleOptions,
  withoutFields,
} from './scheduleDialogShared.ts'

/** How far ahead the calendar goes, in months after the current one (as Step 3). */
const MONTHS_AHEAD = 12

type ConfirmScheduleDialogProps = {
  requestId: number
  requestNumber: string
  /** The frame's version; updated when the page reloads after a conflict. */
  version: number
  /** The request's clinic-scheduling uploads: one can be linked as the clinic's confirmation. */
  confirmations: ReadableStageDocument[]
  service: RequestDetailService
  onClose: () => void
  onConfirmed: (result: DecisionResult) => void
  /** Someone else changed the request: the page reloads it, and the dialog stays open with a message. */
  onChanged: () => void
}

/**
 * Confirm Schedule (S3): record the clinic's confirmation on its behalf. The requested slot is chosen to start with;
 * another time at the same clinic can be chosen. The reference number is required; a confirmation uploaded to this
 * request can be linked. One Idempotency-Key per attempt, reused after no answer, so a retry never confirms twice.
 */
export function ConfirmScheduleDialog({
  requestId,
  requestNumber,
  version,
  confirmations,
  service,
  onClose,
  onConfirmed,
  onChanged,
}: ConfirmScheduleDialogProps) {
  const [month, setMonth] = useState<string | undefined>(undefined)
  const options = useScheduleOptions(requestId, service, undefined, month)
  const shown = options.state.kind === 'loaded' ? options.state.value : options.state.last
  const held = shown?.current ? { date: shown.current.appointmentDate, time: shown.current.appointmentStartTime } : null

  const [choice, setChoice] = useState<SlotChoice | null>(null)
  const chosen: SlotChoice = choice ?? (held ? { date: held.date, time: held.time } : { date: null, time: null })
  const [reference, setReference] = useState('')
  const [documentId, setDocumentId] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  const thisMonth = monthOf(new Date().toISOString().slice(0, 10))
  const keepsHeld = held !== null && chosen.date === held.date && chosen.time === held.time
  const warnings = shown && chosen.date ? scheduleWarnings(chosen.date, shown) : []

  const submit = async () => {
    if (running.current) {
      return
    }
    const errors: Record<string, string> = {}
    const trimmed = reference.trim()
    if (!chosen.date || !chosen.time) {
      errors.appointmentStartTime = st('chooseTime')
    }
    if (trimmed === '') {
      errors.referenceNumber = st('reference.required')
    } else if (!REFERENCE_PATTERN.test(trimmed)) {
      errors.referenceNumber = st('reference.format')
    }
    if (Object.keys(errors).length > 0) {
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
      const result = await service.confirmSchedule(
        requestId,
        {
          version,
          // The held slot is sent as "keep it", so it needs no new capacity check.
          appointmentDate: keepsHeld ? null : chosen.date,
          appointmentStartTime: keepsHeld ? null : chosen.time,
          referenceNumber: trimmed,
          documentId: documentId === '' ? null : Number(documentId),
        },
        key,
      )
      pendingKey.current = null
      onConfirmed(result)
    } catch (problem: unknown) {
      const outcome = classifyCommandProblem(problem, ['appointmentDate', 'appointmentStartTime', 'referenceNumber', 'documentId'])
      if (!outcome.keepKey) {
        pendingKey.current = null
      }
      setError(outcome.message)
      setFieldErrors(outcome.fieldErrors)
      if (outcome.slotTaken) {
        options.retry()
      }
      if (outcome.changed) {
        onChanged()
      }
    } finally {
      running.current = false
      setBusy(false)
    }
  }

  const loadProblem = options.state.kind === 'error' ? options.state.message : null

  return (
    <FormDialog
      title={st('confirm.title', { number: requestNumber })}
      description={<p>{st('confirm.description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={st('confirm.submit')}
      busyLabel={st('confirm.busy')}
      cancelLabel={st('cancel')}
      busy={busy}
      error={error}
      size="wide"
    >
      <div className="schedule-dialog">
        {shown ? (
          <p className="schedule-dialog__clinic">
            <strong>{shown.clinic.name}</strong>, {shown.clinic.city}
          </p>
        ) : null}
        {shown && !shown.current ? <InfoCallout tone="info">{st('confirm.noSlot')}</InfoCallout> : null}
        <SlotPicker
          name="confirm-schedule-time"
          month={month ?? shown?.month ?? thisMonth}
          onMonthChange={setMonth}
          days={shown ? pickerDays(shown, held) : []}
          value={chosen}
          onChange={(next) => {
            setChoice(next)
            setFieldErrors((errors) => withoutFields(errors, 'appointmentDate', 'appointmentStartTime'))
          }}
          minMonth={thisMonth}
          maxMonth={addMonths(thisMonth, MONTHS_AHEAD)}
          loading={options.state.kind === 'loading'}
          problem={loadProblem ? st('calendar.failed', { message: loadProblem }) : undefined}
          dateError={fieldErrors.appointmentDate}
          timeError={fieldErrors.appointmentStartTime}
          required
          locale="en"
          texts={{
            calendarLabel: st('calendar.label'),
            slotsLabel: st('calendar.slots'),
            previousMonth: st('calendar.previousMonth'),
            nextMonth: st('calendar.nextMonth'),
            loading: st('calendar.loading'),
            chooseDateFirst: st('calendar.chooseDateFirst'),
            noSlots: st('calendar.noSlots'),
            required: st('required'),
          }}
        />
        {loadProblem ? (
          <button type="button" className="button button--small" onClick={options.retry}>
            {st('calendar.retry')}
          </button>
        ) : null}
        {warnings.length > 0 ? (
          <InfoCallout tone="warning">
            <p className="schedule-dialog__warnings-title">{st('warnings.title')}</p>
            <ul className="schedule-dialog__warnings">
              {warnings.map((warning) => (
                <li key={warning}>{warning}</li>
              ))}
            </ul>
          </InfoCallout>
        ) : null}
        <TextField
          label={st('reference.label')}
          name="referenceNumber"
          value={reference}
          onChange={(next) => {
            setReference(next)
            setFieldErrors((errors) => withoutFields(errors, 'referenceNumber'))
          }}
          maxLength={REFERENCE_MAX}
          required
          requiredText={st('required')}
          hint={st('reference.hint')}
          error={fieldErrors.referenceNumber}
          disabled={busy}
          autoComplete="off"
        />
        <SelectField
          label={st('confirm.document')}
          name="documentId"
          options={[
            { value: '', label: st('confirm.documentNone') },
            ...confirmations.map((document) => ({ value: String(document.id), label: `${document.fileName} (${document.documentType})` })),
          ]}
          value={documentId}
          onChange={setDocumentId}
          hint={st('confirm.documentHint')}
          error={fieldErrors.documentId}
          disabled={busy}
        />
      </div>
    </FormDialog>
  )
}
