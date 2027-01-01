import type { CalendarDayState } from '../../../components/calendar/MonthCalendar.tsx'
import { formatCount } from '../../../utils/format.ts'
import { codeText, counted, ct } from '../clinicText.ts'
import type { ClinicDay, DayStatus } from '../types.ts'

const TONES: Record<DayStatus, CalendarDayState['tone']> = { available: 'available', full: 'limited', closed: 'unavailable', past: undefined }

const isClosedDay = (day: ClinicDay) => day.status === 'closed' || day.capacity === 0

/** "3 of 64 places booked"; a closed day only says how many are booked all the same, if any. */
export const bookedText = (day: ClinicDay) =>
  isClosedDay(day) ? (day.booked > 0 ? counted('calendar.bookedOnly', day.booked) : null) : ct('calendar.booked', { booked: formatCount(day.booked), capacity: formatCount(day.capacity) })

/** A day's colour in the calendar, and what it means in words. Every day can be chosen, a closed one too. */
export function dayState(day: ClinicDay | undefined): CalendarDayState {
  if (!day) return {}
  const words = [
    codeText('calendar.status', day.status),
    bookedText(day),
    ...(day.affected > 0 ? [counted('calendar.affected', day.affected)] : []),
  ]
  return { tone: day.affected > 0 ? 'limited' : TONES[day.status], description: words.filter(Boolean).join(', ') }
}
