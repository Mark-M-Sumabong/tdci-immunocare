import type { StatusTone } from '../../components/feedback/StatusBadge.tsx'
import { hasText, t } from '../../i18n/i18n.ts'
import { formatCount } from '../../utils/format.ts'
import type { Certificate, CertificateStatus, Renewal } from './types.ts'

/** A text under `peme.*`. */
export const pt = (key: string, options?: Record<string, unknown>) => t(`peme.${key}`, options)
/** A counted text; the number is shown with its thousands separators. */
export const counted = (key: string, count: number, options?: Record<string, unknown>) => pt(key, { ...options, count, formatted: formatCount(count) })

/** A code's name; one this screen doesn't know yet is shown as sent. */
export function codeText(group: string, code: string): string {
  return hasText(`peme.${group}.${code}`) ? pt(`${group}.${code}`) : code
}

export const STATUS_TONES: Record<CertificateStatus, StatusTone> = { valid: 'success', expiring: 'warning', expired: 'danger', missing: 'danger' }
export const RENEWAL_TONES: Record<Renewal, StatusTone> = { 'not-started': 'neutral', late: 'warning', 'in-progress': 'info' }

/** Nothing for a required certificate: that is what the page is about. */
export const requirementText = ({ required, toBeConfirmed }: Certificate): string | null =>
  required ? null : pt(toBeConfirmed ? 'requirement.toBeConfirmed' : 'requirement.notRequired')

/** Renews what they have, or asks for the medical that gives it. */
export const requestText = ({ status }: Certificate) => pt(status === 'missing' ? 'panel.requestMedical' : 'panel.requestRenewal')

const month = new Intl.DateTimeFormat('en-US', { month: 'short', timeZone: 'UTC' })
/** "2026-12-30" → "Dec". */
export const monthName = (day: string) => month.format(new Date(`${day}T00:00:00Z`))
