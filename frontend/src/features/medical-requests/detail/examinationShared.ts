import { toZonedInputValue } from '../../../utils/zonedDateTime.ts'
import { dt } from './detailText.ts'

// What the Check In and Update Progress dialogs share (medical-request-detail.md, M3 and M4).

export function et(key: string, options?: Record<string, unknown>): string {
  return dt(`examination.${key}`, options)
}

/** The clinic's zone, or the browser's when the clinic has none on file. */
export function clinicZone(timeZoneId: string | null | undefined): string {
  return timeZoneId || Intl.DateTimeFormat().resolvedOptions().timeZone
}

/** Now on the clinic's clock, as a datetime-local value. */
export function nowInZone(timeZone: string): string {
  return toZonedInputValue(new Date(), timeZone) ?? ''
}
