import { t } from '../../../i18n/i18n.ts'
import type { DeploymentStatus, IsoDate } from '../types/medicalRequest.ts'

const dateFormat = new Intl.DateTimeFormat('en', { month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' })

/** "2026-03-15" → "Mar 15, 2026". The date has no time zone, so it is formatted as UTC to keep the same day. */
export function formatDate(date: IsoDate): string {
  const parsed = new Date(`${date}T00:00:00Z`)
  return Number.isNaN(parsed.getTime()) ? date : dateFormat.format(parsed)
}

/** "MV Ocean Star / Joining – Mar 15, 2026" (translated; the API's `label` is only the English fallback). */
export function formatDeployment(deployment: { vesselName: string; status: DeploymentStatus; joiningDate: IsoDate }): string {
  return t(`medicalRequests.create.details.deployment.${deployment.status}`, {
    vessel: deployment.vesselName,
    date: formatDate(deployment.joiningDate),
  })
}

const timeFormat = new Intl.DateTimeFormat('en', { hour: 'numeric', minute: '2-digit', timeZone: 'UTC' })

/** "14:30" → "2:30 PM". The time is on the clinic's clock, so it is formatted as UTC to keep it as it is. */
export function formatTime(time: string): string {
  const parsed = new Date(`1970-01-01T${time}:00Z`)
  return /^\d{2}:\d{2}$/.test(time) && !Number.isNaN(parsed.getTime()) ? timeFormat.format(parsed) : time
}

const weekdayDateFormat = new Intl.DateTimeFormat('en', { weekday: 'short', month: 'short', day: 'numeric', year: 'numeric', timeZone: 'UTC' })

/** "2026-02-20" → "Fri, Feb 20, 2026" (the date has no time zone; formatted as UTC to keep the same day). */
export function formatDateWithWeekday(date: IsoDate): string {
  const parsed = new Date(`${date}T00:00:00Z`)
  return Number.isNaN(parsed.getTime()) ? date : weekdayDateFormat.format(parsed)
}

const momentFormat = new Intl.DateTimeFormat('en', { dateStyle: 'medium', timeStyle: 'short' })

/** An instant from the API ("2026-12-07T09:30:12Z") in the browser's time zone, e.g. "Dec 7, 2026, 5:30 PM". */
export function formatMoment(instant: string): string {
  const parsed = new Date(instant)
  return Number.isNaN(parsed.getTime()) ? instant : momentFormat.format(parsed)
}
