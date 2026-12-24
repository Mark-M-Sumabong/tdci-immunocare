import type { SlotPickerDay } from '../../../../../components/calendar/SlotPicker.tsx'
import { isIsoDate } from '../../../../../components/calendar/calendarDates.ts'
import { formatDate, formatTime } from '../../../create/format.ts'
import { ApiProblem } from '../../../services/http.ts'
import { pickerDays, st } from '../../scheduleDialogShared.ts'
import { at } from '../actionText.ts'
import type { ChangeRequest, RescheduleOptions, ReschedulePayload } from '../types.ts'

// The Reschedule form's values and rules (medical-request-actions.md, Part 2, decisions 7 to 9). Pure. Whether a slot
// may be asked for comes from the server's preview; this only compares and formats.

/** `clinicId` null: the clinic it has now. */
export type RescheduleFormState = { clinicId: number | null; date: string | null; time: string | null; reasonCode: string; reasonText: string }

export type RescheduleErrors = Partial<Record<'clinicId' | 'appointmentDate' | 'appointmentStartTime' | 'reasonCode' | 'reasonText', string>>

/** The appointment the request holds. */
export type HeldSlot = NonNullable<RescheduleOptions['schedule']['current']>

export const REASON_TEXT_MAX = 500
/** This reason needs its explanation. */
export const OTHER_REASON = 'other'

const TIME = /^\d{2}:\d{2}$/

/** The draft's values, or an empty form. */
export function initialForm(draft: Pick<ChangeRequest, 'payload' | 'reasonCode' | 'reasonText'> | null, heldClinicId: number | null): RescheduleFormState {
  const stored = (draft?.payload ?? {}) as Record<string, unknown>
  const { clinicId, appointmentDate, appointmentStartTime } = stored
  const date = typeof appointmentDate === 'string' && isIsoDate(appointmentDate) ? appointmentDate : null
  return {
    clinicId: typeof clinicId === 'number' && clinicId !== heldClinicId ? clinicId : null,
    date,
    time: date && typeof appointmentStartTime === 'string' && TIME.test(appointmentStartTime) ? appointmentStartTime : null,
    reasonCode: draft?.reasonCode ?? '',
    reasonText: draft?.reasonText ?? '',
  }
}

export function sameForm(a: RescheduleFormState, b: RescheduleFormState): boolean {
  return a.clinicId === b.clinicId && a.date === b.date && a.time === b.time && a.reasonCode === b.reasonCode && a.reasonText.trim() === b.reasonText.trim()
}

export function payloadOf(form: RescheduleFormState, heldClinicId: number | null): ReschedulePayload {
  return { clinicId: form.clinicId ?? heldClinicId, appointmentDate: form.date, appointmentStartTime: form.time }
}

function isHeldSlot(form: RescheduleFormState, held: HeldSlot | null): boolean {
  return held !== null && form.clinicId === null && form.date === held.appointmentDate && form.time === held.appointmentStartTime
}

/** Whether there is a new slot for the server to check. */
export function hasNewSlot(form: RescheduleFormState, held: HeldSlot | null): boolean {
  return form.date !== null && form.time !== null && !isHeldSlot(form, held)
}

/** What must be filled in before submitting. A draft may stay incomplete. */
export function validateForm(form: RescheduleFormState, held: HeldSlot | null): RescheduleErrors {
  const errors: RescheduleErrors = {}
  if (!form.date) {
    errors.appointmentDate = at('reschedule.problems.date')
  } else if (!form.time) {
    errors.appointmentStartTime = at('reschedule.problems.time')
  } else if (isHeldSlot(form, held)) {
    errors.appointmentStartTime = at('reschedule.problems.same')
  }
  if (form.reasonCode === '') {
    errors.reasonCode = at('reschedule.problems.reason')
  } else if (form.reasonCode === OTHER_REASON && form.reasonText.trim() === '') {
    errors.reasonText = at('reschedule.problems.remarks')
  }
  return errors
}

/**
 * The clinic's month as the calendar shows it. The slot held now is marked and can't be chosen again, and the days
 * before the notice period ends are closed; the server checks both again.
 */
export function rescheduleDays({ schedule, earliestDate }: RescheduleOptions): SlotPickerDay[] {
  const { current } = schedule
  const held = current && current.clinicId === schedule.clinic.id ? { date: current.appointmentDate, time: current.appointmentStartTime } : null
  return pickerDays(schedule, held).map((day) => {
    if (day.date < earliestDate && !day.state.disabled) {
      return { ...day, state: { disabled: true, tone: 'unavailable', description: at('reschedule.tooSoon') } }
    }
    return day.date === held?.date
      ? { ...day, slots: day.slots.map((slot) => (slot.value === held.time ? { ...slot, disabled: true, status: st('calendar.current') } : slot)) }
      : day
  })
}

/** The chosen slot was free when chosen, and the clinic's calendar now says it isn't. */
export function slotLost(form: RescheduleFormState, options: RescheduleOptions, heldClinicId: number | null): boolean {
  if (!form.date || !form.time || options.schedule.clinic.id !== (form.clinicId ?? heldClinicId)) {
    return false
  }
  const day = options.schedule.days.find((candidate) => candidate.date === form.date)
  return day !== undefined && day.slots.find((slot) => slot.startTime === form.time)?.status !== 'available'
}

/**
 * Loads something that is loaded again and again: when a later load of the same thing (`key`) fails, the last value
 * stays, so a moment without a connection doesn't take the form away. Losing access still shows.
 */
export function keepLast<T>(): (key: string, load: () => Promise<T>) => Promise<T> {
  let last: { key: string; value: T } | null = null
  return async (key, load) => {
    try {
      const value = await load()
      last = { key, value }
      return value
    } catch (problem: unknown) {
      const refused = problem instanceof ApiProblem && problem.status >= 400 && problem.status < 500
      if (last?.key === key && !refused) {
        return last.value
      }
      throw problem
    }
  }
}

/** "Mar 4, 2027, 9:00 AM" */
export function slotText(date: string, time: string): string {
  return `${formatDate(date)}, ${formatTime(time)}`
}

/** The message Notify Crew starts from: what is true for the crew member now. It never has medical details or the reason. */
export function crewMessage(change: Pick<ChangeRequest, 'status' | 'changes'> | null): string {
  if (change?.status === 'Applied') {
    const after = (field: string) => change.changes.find((candidate) => candidate.field === field)?.after
    const [date, time, clinic] = [after('appointmentDate')?.value, after('appointmentStartTime')?.value, after('clinicId')?.label]
    if (date && time) {
      return clinic ? at('notifyCrew.movedClinic', { slot: slotText(date, time), clinic }) : at('notifyCrew.moved', { slot: slotText(date, time) })
    }
  }
  return at('notifyCrew.arranging')
}
