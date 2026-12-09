import { useEffect, useState } from 'react'
import type { CalendarDayState } from '../../../components/calendar/MonthCalendar.tsx'
import { addDays } from '../../../components/calendar/calendarDates.ts'
import type { SlotPickerDay } from '../../../components/calendar/SlotPicker.tsx'
import { formatDate, formatTime } from '../create/format.ts'
import { ApiProblem, describeProblem } from '../services/http.ts'
import type { RequestDetailService } from '../services/requestDetailService.ts'
import type { ScheduleDayStatus, ScheduleOptions } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'

// What the Confirm Schedule, Reschedule, Upload Document, Check In and Update Progress dialogs share
// (medical-request-detail.md, sections 10 and 11).

/** The clinic's reference number, as the API checks it (S3). */
export const REFERENCE_PATTERN = /^[A-Za-z0-9/_.-]{1,50}$/
export const REFERENCE_MAX = 50
/** The reschedule note's limit (S5). */
export const NOTE_MAX = 500

export function st(key: string, options?: Record<string, unknown>): string {
  return dt(`scheduling.${key}`, options)
}

export type OptionsState =
  | { kind: 'loading'; last: ScheduleOptions | null }
  | { kind: 'loaded'; value: ScheduleOptions }
  | { kind: 'error'; message: string; problem: unknown; last: ScheduleOptions | null }

/**
 * GET schedule-options for one clinic and month (each undefined: the server's default), again on `retry`. The last
 * month stays on screen while the next one loads, so the calendar doesn't jump.
 */
export function useScheduleOptions(requestId: number, service: RequestDetailService, clinicId: number | undefined, month: string | undefined) {
  const [attempt, setAttempt] = useState(0)
  const [result, setResult] = useState<{ key: string; state: OptionsState } | null>(null)
  const key = `${clinicId ?? ''}:${month ?? ''}:${attempt}`

  useEffect(() => {
    const controller = new AbortController()
    service.scheduleOptions(requestId, { clinicId, month }, controller.signal).then(
      (value) => setResult({ key, state: { kind: 'loaded', value } }),
      (problem: unknown) => {
        if (!controller.signal.aborted) {
          setResult((previous) => ({
            key,
            state: { kind: 'error', message: describeProblem(problem), problem, last: lastOf(previous?.state) },
          }))
        }
      },
    )
    return () => controller.abort()
  }, [requestId, service, clinicId, month, key])

  const state: OptionsState = result?.key === key ? result.state : { kind: 'loading', last: lastOf(result?.state) }
  return { state, retry: () => setAttempt((a) => a + 1) }
}

function lastOf(state: OptionsState | undefined): ScheduleOptions | null {
  if (!state) {
    return null
  }
  return state.kind === 'loaded' ? state.value : state.last
}

const DAY_STATE: Record<ScheduleDayStatus, CalendarDayState> = {
  available: { tone: 'available' },
  full: { disabled: true, tone: 'unavailable' },
  closed: { disabled: true },
  past: { disabled: true },
  unavailable: { disabled: true, tone: 'unavailable' },
}

/**
 * The month as SlotPicker shows it. The request's own slot (`held`) is never counted against it, so it is offered
 * as "Current" even when the clinic shows it full.
 */
export function pickerDays(options: ScheduleOptions, held: { date: string; time: string } | null): SlotPickerDay[] {
  return options.days.map((day) => {
    const isHeldDay = held?.date === day.date
    return {
      date: day.date,
      state: isHeldDay && day.status === 'full' ? { tone: 'available', description: st('calendar.status.available') } : {
        ...DAY_STATE[day.status],
        description: st(`calendar.status.${day.status}`),
      },
      slots: day.slots.map((slot) => {
        const isHeld = isHeldDay && held?.time === slot.startTime && slot.status !== 'past'
        return {
          value: slot.startTime,
          label: formatTime(slot.startTime),
          disabled: !isHeld && slot.status !== 'available',
          status: isHeld
            ? st('calendar.current')
            : slot.status === 'full'
              ? st('calendar.slotFull')
              : slot.status === 'past'
                ? st('calendar.slotPast')
                : undefined,
        }
      }),
    }
  })
}

/** `days` working days (Monday to Friday, no holidays) after `date`, as the API counts them. */
function addWorkingDays(date: string, days: number): string {
  let result = date
  for (let added = 0; added < days; ) {
    result = addDays(result, 1)
    const weekday = new Date(`${result}T00:00:00Z`).getUTCDay()
    if (weekday !== 0 && weekday !== 6) {
      added++
    }
  }
  return result
}

/** The Step 3 warnings for an appointment on `date` (section 12.7): shown, never blocking. */
export function scheduleWarnings(date: string, options: ScheduleOptions): string[] {
  const warnings: string[] = []
  const turnaround = options.turnaroundWorkingDays
  if (turnaround !== null && turnaround > 0) {
    const results = addWorkingDays(date, turnaround)
    if (results > options.targetCompletionDate) {
      warnings.push(
        st('warnings.turnaround-after-target', {
          days: turnaround,
          date: formatDate(results),
          target: formatDate(options.targetCompletionDate),
        }),
      )
    }
  }
  if (options.joiningDate) {
    const daysBefore = (Date.parse(`${options.joiningDate}T00:00:00Z`) - Date.parse(`${date}T00:00:00Z`)) / 86_400_000
    if (daysBefore >= 0 && daysBefore < options.minDaysBeforeJoining) {
      warnings.push(st('warnings.close-to-joining', { days: options.minDaysBeforeJoining, date: formatDate(options.joiningDate) }))
    }
  }
  return warnings
}

/** What a failed command means for its dialog. */
export type CommandOutcome = {
  message: string | null
  /** Field errors by the API's field keys. */
  fieldErrors: Record<string, string>
  /** No answer came back: the next attempt reuses the key, so the server answers the first result if it arrived. */
  keepKey: boolean
  /** The request changed: reload the page. */
  changed: boolean
  /** The slot is gone: load the month again. */
  slotTaken: boolean
}

/** The field errors without the given fields: what is left after the user changes those fields. */
export function withoutFields(errors: Record<string, string>, ...fields: string[]): Record<string, string> {
  return Object.fromEntries(Object.entries(errors).filter(([field]) => !fields.includes(field)))
}

const CONFLICT_MESSAGES: Record<string, string> = {
  'slot-taken': 'problems.slotTaken',
  'appointment-started': 'problems.appointmentStarted',
  'reschedule-limit': 'problems.limit',
  'document-not-on-request': 'problems.documentNotOnRequest',
  'documents-closed': 'problems.documentsClosed',
  'before-appointment': 'problems.beforeAppointment',
  'tests-unfinished': 'problems.testsUnfinished',
  'request-closed': 'problems.requestClosed',
  'results-pending': 'problems.resultsPending',
  'final-documents-missing': 'problems.finalDocumentsMissing',
}

/** A failed confirm, reschedule, upload, check-in, progress update or results recording, as its dialog shows it. Only `fields` are shown at their field. */
export function classifyCommandProblem(error: unknown, fields: readonly string[]): CommandOutcome {
  const outcome = (message: string | null, more: Partial<CommandOutcome> = {}): CommandOutcome => ({
    message,
    fieldErrors: {},
    keepKey: false,
    changed: false,
    slotTaken: false,
    ...more,
  })
  if (!(error instanceof ApiProblem)) {
    return outcome(st('problems.noAnswer', { message: describeProblem(error) }), { keepKey: true })
  }
  switch (error.kind) {
    case 'validation': {
      const fieldErrors: Record<string, string> = {}
      const other: string[] = []
      for (const [field, messages] of Object.entries(error.fieldErrors)) {
        const first = messages?.[0]
        if (!first) {
          continue
        }
        if (fields.includes(field)) {
          fieldErrors[field] = first
        } else {
          other.push(first)
        }
      }
      const message = other.length > 0 ? other.join(' ') : Object.keys(fieldErrors).length === 0 ? st('problems.failed', { message: error.message }) : null
      return outcome(message, { fieldErrors })
    }
    case 'forbidden':
      return outcome(st('problems.forbidden'))
    case 'not-found':
      return outcome(st('problems.notFound'))
    case 'conflict': {
      const known = error.code ? CONFLICT_MESSAGES[error.code] : undefined
      if (known) {
        return outcome(st(known), {
          slotTaken: error.code === 'slot-taken',
          changed:
            error.code === 'documents-closed' ||
            error.code === 'tests-unfinished' ||
            error.code === 'request-closed' ||
            error.code === 'results-pending' ||
            error.code === 'final-documents-missing',
        })
      }
      // not-approved, not-scheduled, not-in-examination, procedure-not-on-request, stale-version, idempotency-key-reused.
      return outcome(st('problems.changed'), { changed: true })
    }
    default:
      return error.status >= 500
        ? outcome(st('problems.noAnswer', { message: error.message }), { keepKey: true })
        : outcome(st('problems.failed', { message: error.message }))
  }
}
