import { useRef, useState } from 'react'
import { addMonths, monthOf } from '../../../components/calendar/calendarDates.ts'
import { SlotPicker, type SlotChoice } from '../../../components/calendar/SlotPicker.tsx'
import { FormDialog } from '../../../components/FormDialog.tsx'
import { InfoCallout } from '../../../components/feedback/InfoCallout.tsx'
import { SelectField } from '../../../components/form/SelectField.tsx'
import { TextareaWithCounter } from '../../../components/form/TextareaWithCounter.tsx'
import { TextField } from '../../../components/form/TextField.tsx'
import { formatDate, formatTime } from '../create/format.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { DecisionResult } from '../types/requestDetail.ts'
import {
  NOTE_MAX,
  REFERENCE_MAX,
  REFERENCE_PATTERN,
  classifyCommandProblem,
  pickerDays,
  scheduleWarnings,
  st,
  useScheduleOptions,
  withoutFields,
} from './scheduleDialogShared.ts'

const MONTHS_AHEAD = 12

type RescheduleDialogProps = {
  requestId: number
  requestNumber: string
  version: number
  service: RequestDetailService
  onClose: () => void
  onRescheduled: (result: DecisionResult) => void
  onChanged: () => void
}

/**
 * Reschedule (S5): move a confirmed appointment to another date, time or clinic, with a reason. A new clinic must be
 * one that offers the request's services, and then needs its own reference number. The note is optional and kept in
 * the history, so it warns against medical details. Same key rules as Confirm Schedule.
 */
export function RescheduleDialog({ requestId, requestNumber, version, service, onClose, onRescheduled, onChanged }: RescheduleDialogProps) {
  const [clinicId, setClinicId] = useState<number | undefined>(undefined)
  const [month, setMonth] = useState<string | undefined>(undefined)
  const options = useScheduleOptions(requestId, service, clinicId, month)
  const shown = options.state.kind === 'loaded' ? options.state.value : options.state.last
  const current = shown?.current ?? null
  const shownClinicId = clinicId ?? shown?.clinic.id
  const held = shown && current && shown.clinic.id === current.clinicId ? { date: current.appointmentDate, time: current.appointmentStartTime } : null
  const clinicChanges = current !== null && shownClinicId !== undefined && shownClinicId !== current.clinicId

  const [choice, setChoice] = useState<SlotChoice>({ date: null, time: null })
  const [reasonCode, setReasonCode] = useState('')
  const [note, setNote] = useState('')
  const [reference, setReference] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<Record<string, string>>({})
  const running = useRef(false)
  const pendingKey = useRef<string | null>(null)

  const thisMonth = monthOf(new Date().toISOString().slice(0, 10))
  const warnings = shown && choice.date ? scheduleWarnings(choice.date, shown) : []
  const left = shown ? Math.max(shown.maxReschedules - shown.rescheduleCount, 0) : null
  const clear = (...fields: string[]) => setFieldErrors((errors) => withoutFields(errors, ...fields))

  const submit = async () => {
    if (running.current || shownClinicId === undefined) {
      return
    }
    const errors: Record<string, string> = {}
    const trimmedReference = reference.trim()
    if (!choice.date || !choice.time) {
      errors.appointmentStartTime = st('chooseTime')
    } else if (held && choice.date === held.date && choice.time === held.time) {
      errors.appointmentStartTime = st('reschedule.sameSlot')
    }
    if (reasonCode === '') {
      errors.reasonCode = st('reschedule.reasonRequired')
    }
    if (trimmedReference === '' && clinicChanges) {
      errors.referenceNumber = st('reference.required')
    } else if (trimmedReference !== '' && !REFERENCE_PATTERN.test(trimmedReference)) {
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
      const trimmedNote = note.trim()
      const result = await service.reschedule(
        requestId,
        {
          version,
          clinicId: shownClinicId,
          appointmentDate: choice.date!,
          appointmentStartTime: choice.time!,
          reasonCode,
          note: trimmedNote === '' ? null : trimmedNote,
          referenceNumber: trimmedReference === '' ? null : trimmedReference,
        },
        key,
      )
      pendingKey.current = null
      onRescheduled(result)
    } catch (problem: unknown) {
      const outcome = classifyCommandProblem(problem, ['clinicId', 'appointmentDate', 'appointmentStartTime', 'reasonCode', 'note', 'referenceNumber'])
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
      title={st('reschedule.title', { number: requestNumber })}
      description={<p>{st('reschedule.description')}</p>}
      onSubmit={() => void submit()}
      onClose={onClose}
      submitLabel={st('reschedule.submit')}
      busyLabel={st('reschedule.busy')}
      cancelLabel={st('cancel')}
      busy={busy}
      error={error}
      size="wide"
    >
      <div className="schedule-dialog">
        {current && shown ? (
          <p className="schedule-dialog__clinic">
            {st('current', {
              clinic: shown.clinics.find((c) => c.id === current.clinicId)?.name ?? shown.clinic.name,
              date: formatDate(current.appointmentDate),
              time: formatTime(current.appointmentStartTime),
            })}
          </p>
        ) : null}
        {left !== null ? <InfoCallout tone="info">{st('reschedule.remaining', { count: left })}</InfoCallout> : null}
        <SelectField
          label={st('reschedule.clinic')}
          name="clinicId"
          options={(shown?.clinics ?? []).map((clinic) => ({ value: String(clinic.id), label: `${clinic.name}, ${clinic.city}` }))}
          value={shownClinicId !== undefined ? String(shownClinicId) : ''}
          onChange={(value) => {
            setClinicId(Number(value))
            setMonth(undefined)
            setChoice({ date: null, time: null })
            clear('clinicId', 'appointmentDate', 'appointmentStartTime')
          }}
          required
          requiredText={st('required')}
          error={fieldErrors.clinicId}
          disabled={busy || !shown}
        />
        <SlotPicker
          name="reschedule-time"
          month={month ?? shown?.month ?? thisMonth}
          onMonthChange={setMonth}
          days={shown ? pickerDays(shown, held) : []}
          value={choice}
          onChange={(next) => {
            setChoice(next)
            clear('appointmentDate', 'appointmentStartTime')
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
        <SelectField
          label={st('reschedule.reason')}
          name="reasonCode"
          options={(shown?.reasons ?? []).map((reason) => ({ value: reason.code, label: reason.name }))}
          placeholder={st('reschedule.reasonPlaceholder')}
          value={reasonCode}
          onChange={(value) => {
            setReasonCode(value)
            clear('reasonCode')
          }}
          required
          requiredText={st('required')}
          error={fieldErrors.reasonCode}
          disabled={busy}
        />
        <TextField
          label={st('reference.label')}
          name="referenceNumber"
          value={reference}
          onChange={(next) => {
            setReference(next)
            clear('referenceNumber')
          }}
          maxLength={REFERENCE_MAX}
          required={clinicChanges}
          requiredText={st('required')}
          hint={`${st('reference.hint')} ${st('reference.newClinic')}`}
          error={fieldErrors.referenceNumber}
          disabled={busy}
          autoComplete="off"
        />
        <TextareaWithCounter
          label={st('reschedule.note')}
          name="note"
          value={note}
          onChange={(next) => {
            setNote(next)
            clear('note')
          }}
          maxLength={NOTE_MAX}
          hint={st('reschedule.noteWarning')}
          error={fieldErrors.note}
          disabled={busy}
          formatCount={(used, max) => st('count', { used, max })}
          formatRemaining={(count) => st('remaining', { count })}
        />
      </div>
    </FormDialog>
  )
}
