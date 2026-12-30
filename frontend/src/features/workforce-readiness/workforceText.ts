import type { StatusTone } from '../../components/feedback/StatusBadge.tsx'
import { hasText, t } from '../../i18n/i18n.ts'
import { formatCount, formatDate, formatOneDecimal } from '../../utils/format.ts'
import type { CertificateStatus, JoiningReadiness, Readiness, WorkforceBlocker } from './types.ts'

/** A text under `workforce.*`. */
export const wt = (key: string, options?: Record<string, unknown>) => t(`workforce.${key}`, options)
/** A counted text; the number is shown with its thousands separators. */
export const counted = (key: string, count: number, options?: Record<string, unknown>) => wt(key, { ...options, count, formatted: formatCount(count) })

/** A code's name; one this screen doesn't know yet is shown as sent. */
export function codeText(group: string, code: string): string {
  return hasText(`workforce.${group}.${code}`) ? wt(`${group}.${code}`) : code
}

export const READINESS_TONES: Record<Readiness, StatusTone> = {
  'ready-for-onboarding': 'success',
  'ready-with-restrictions': 'warning',
  expired: 'danger',
  'not-ready': 'danger',
}
export const JOINING_TONES: Record<JoiningReadiness, StatusTone> = {
  'ready-to-join': 'success',
  'ready-with-restrictions': 'warning',
  'expires-before-joining': 'danger',
  'not-ready': 'danger',
  overdue: 'neutral',
}

export const CERTIFICATE_TONES: Record<CertificateStatus, StatusTone> = { valid: 'success', expiring: 'warning', expired: 'danger', missing: 'danger' }

export function percentText(percent: number | null): string {
  return percent === null ? wt('none') : `${formatOneDecimal(percent)}%`
}

/** "Medical Certificate expired on Jun 1, 2026"; the general wording when the certificate or date isn't given. */
export function blockerText(blocker: WorkforceBlocker): string {
  const { code, certificate, expiresOn } = blocker
  const dated = code === 'certificate-expired' || code === 'expires-before-joining'
  if (certificate && (!dated || expiresOn) && hasText(`workforce.blockerOf.${code}`)) {
    return wt(`blockerOf.${code}`, { certificate, date: expiresOn ? formatDate(expiresOn) : undefined })
  }
  return codeText('blocker', code)
}

/** Renews what they have, or asks for a first or new medical when nothing on file can be renewed. */
export function requestActionText(blocker: WorkforceBlocker | null): string {
  const renews = blocker === null || blocker.code === 'certificate-expired' || blocker.code === 'expires-before-joining'
  return wt(renews ? 'panel.requestRenewal' : 'panel.requestMedical')
}

/** "Today", "In 12 days", "3 days ago". */
export function daysText(days: number): string {
  return days === 0 ? wt('days.today') : counted(days > 0 ? 'days.ahead' : 'days.ago', Math.abs(days))
}

const short = new Intl.DateTimeFormat('en-US', { month: 'short', day: 'numeric', timeZone: 'UTC' })
/** "2026-12-30" → "Dec 30". */
export const shortDate = (day: string) => short.format(new Date(`${day}T00:00:00Z`))
