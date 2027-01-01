import { WEEKDAYS, type ClinicHours, type Weekday } from './types.ts'

// A week's opening hours while they are being edited. Pure. The server checks them.

export type Period = { opensAt: string; closesAt: string }
/** A day without a period is closed. */
export type Week = Record<Weekday, Period[]>

/** The API takes at most this many for a day. */
export const MAX_PERIODS = 4
const USUAL_DAY: Period = { opensAt: '08:00', closesAt: '17:00' }

export const closedWeek = (): Week => Object.fromEntries(WEEKDAYS.map((day) => [day, []])) as unknown as Week

export const weekOf = (hours: readonly ClinicHours[]): Week =>
  hours.reduce((week, { day, opensAt, closesAt }) => ({ ...week, [day]: [...week[day], { opensAt, closesAt }] }), closedWeek())

/** Whether a period has no opening or closing time yet. */
export const isIncomplete = (week: Week) => hoursOf(week).some((period) => !period.opensAt || !period.closesAt)

/** Opening a day copies the open day before it, so a regular week is typed once. */
export function toggleDay(week: Week, day: Weekday): Week {
  if (week[day].length > 0) return { ...week, [day]: [] }
  const before = WEEKDAYS.slice(0, WEEKDAYS.indexOf(day)).findLast((earlier) => week[earlier].length > 0)
  return { ...week, [day]: before ? week[before].map((period) => ({ ...period })) : [USUAL_DAY] }
}

export function setPeriod(week: Week, day: Weekday, index: number, change: Partial<Period>): Week {
  return { ...week, [day]: week[day].map((period, i) => (i === index ? { ...period, ...change } : period)) }
}

/** After a break; the user says when. */
export const addPeriod = (week: Week, day: Weekday): Week => ({ ...week, [day]: [...week[day], { opensAt: '', closesAt: '' }] })

export const removePeriod = (week: Week, day: Weekday, index: number): Week => ({ ...week, [day]: week[day].filter((_, i) => i !== index) })

export const hoursOf = (week: Week): ClinicHours[] => WEEKDAYS.flatMap((day) => week[day].map((period) => ({ day, ...period })))
