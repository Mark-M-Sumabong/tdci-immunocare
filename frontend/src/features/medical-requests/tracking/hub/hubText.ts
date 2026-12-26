import { hasText, t } from '../../../../i18n/i18n.ts'
import { formatCount, formatOneDecimal } from '../../../../utils/format.ts'
import { formatDate, formatTime } from '../../create/format.ts'
import { statusLabel } from '../../statusConfig.ts'
import type { RequestDashboard, TrackingItem } from '../types.ts'
import type { HubStatus } from './hubQuery.ts'

/** A text under `medicalRequests.tracking.hub.*`. */
export function ht(key: string, options?: Record<string, unknown>): string {
  return t(`medicalRequests.tracking.hub.${key}`, options)
}

/** A counted text; the number is shown with its thousands separators. */
export function counted(key: string, count: number, options?: Record<string, unknown>): string {
  return ht(key, { ...options, count, formatted: formatCount(count) })
}

/** A status's or status group's name on the hub. Completed reads "Completed", as its tile and the export say. */
export function hubStatusLabel(status: HubStatus | TrackingItem['status']): string {
  const key = `medicalRequests.tracking.hub.status.${status}`
  return hasText(key) ? t(key) : statusLabel(status as TrackingItem['status'])
}

/** An issue's name; a code this screen doesn't know yet is shown as sent. */
export function issueLabel(code: string): string {
  return hasText(`medicalRequests.tracking.hub.issues.${code}`) ? ht(`issues.${code}`) : code
}

/** "Jan 5, 2027, 09:30 AM", the day alone, or null without an appointment. */
export function appointmentText(clinic: TrackingItem['clinic']): string | null {
  if (!clinic?.appointmentDate) {
    return null
  }
  const day = formatDate(clinic.appointmentDate)
  return clinic.appointmentTime ? `${day}, ${formatTime(clinic.appointmentTime.slice(0, 5))}` : day
}

/** The Total tile's change against the period before (decision 4): "—" when that period had none. */
export function totalTrend(total: RequestDashboard['total']): { direction: 'up' | 'down' | 'flat'; text: string; spoken: string } | null {
  if (total.changePercent === null) {
    return null
  }
  const direction = total.changePercent > 0 ? 'up' : total.changePercent < 0 ? 'down' : 'flat'
  return { direction, text: ht('tiles.trend', { percent: formatOneDecimal(Math.abs(total.changePercent)) }), spoken: ht(`tiles.${direction}`) }
}

/** "3.2 days", or "—" without a completed request. */
export function turnaroundText(turnaround: RequestDashboard['turnaround']): string {
  return turnaround.averageDays === null
    ? ht('tiles.none')
    : ht('tiles.days', { count: turnaround.averageDays, formatted: formatOneDecimal(turnaround.averageDays) })
}

/** A printed list's dates. */
export function printedDates(from: string, to: string): string {
  return ht('print.dates', { from: formatDate(from), to: formatDate(to) })
}
