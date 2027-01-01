import type { StatusTone } from '../../components/feedback/StatusBadge.tsx'
import { hasText, t } from '../../i18n/i18n.ts'
import { formatCount, formatDate, formatOneDecimal, formatTime } from '../../utils/format.ts'
import type { ClinicAttention, ClinicHours, ClinicRow, ClinicStatus, Weekday } from './types.ts'
import { WEEKDAYS } from './types.ts'

/** A text under `clinics.*`. */
export const ct = (key: string, options?: Record<string, unknown>) => t(`clinics.${key}`, options)
/** A counted text; the number is shown with its thousands separators. */
export const counted = (key: string, count: number, options?: Record<string, unknown>) => ct(key, { ...options, count, formatted: formatCount(count) })

/** A code's name; one this screen doesn't know yet is shown as sent. */
export function codeText(group: string, code: string): string {
  return hasText(`clinics.${group}.${code}`) ? ct(`${group}.${code}`) : code
}

export const STATUS_TONES: Record<ClinicStatus, StatusTone> = { active: 'success', 'not-accredited': 'warning', inactive: 'neutral' }

/** Red for what is wrong now, orange for what is coming or incomplete. */
export const ATTENTION_TONES: Record<ClinicAttention, StatusTone> = {
  'appointments-affected': 'danger',
  'no-services': 'danger',
  'no-hours': 'danger',
  'accreditation-expired': 'danger',
  'contract-expired': 'danger',
  'no-contract': 'warning',
  'no-prices': 'warning',
  'accreditation-expiring': 'warning',
  'contract-expiring': 'warning',
}

export const percentText = (percent: number) => `${formatOneDecimal(percent)}%`

/** The first day with an open slot. A clinic that isn't offered has none, and that says nothing about its calendar. */
export function nextOpenText({ nextOpenDay, status }: ClinicRow): string {
  return nextOpenDay ? formatDate(nextOpenDay) : ct(status === 'active' ? 'nextOpen.none' : 'nextOpen.notOffered')
}

/** "2027-01-01" is a Friday. */
export function weekdayOf(day: string): Weekday {
  return WEEKDAYS[(new Date(`${day}T00:00:00Z`).getUTCDay() + 6) % 7]
}

/** "08:00 AM – 12:00 PM, 01:00 PM – 05:00 PM", or that it is closed. */
export function hoursText(hours: readonly ClinicHours[], day: Weekday): string {
  const periods = hours.filter((period) => period.day === day)
  return periods.length === 0 ? ct('hours.closed') : periods.map((p) => `${formatTime(p.opensAt)} – ${formatTime(p.closesAt)}`).join(', ')
}
