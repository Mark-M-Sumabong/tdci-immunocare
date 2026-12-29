import type { KpiTrend } from '../../../components/data/KpiTile.tsx'
import type { StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { hasText, t } from '../../../i18n/i18n.ts'
import { formatCount, formatOneDecimal } from '../../../utils/format.ts'
import type { CertificateStatus, ComplianceResult, CrewRecordRow, DashboardTile, MedicalStatus, RecordInsight, RecordsDashboard } from '../types.ts'

/** A text under `crewMedicalRecords.*`. */
export const rt = (key: string, options?: Record<string, unknown>) => t(`crewMedicalRecords.${key}`, options)
/** A text under `crewMedicalRecords.hub.*`. */
export const ht = (key: string, options?: Record<string, unknown>) => rt(`hub.${key}`, options)
/** A counted text; the number is shown with its thousands separators. */
export const counted = (key: string, count: number, options?: Record<string, unknown>) => ht(key, { ...options, count, formatted: formatCount(count) })

/** A code's name; one this screen doesn't know yet is shown as sent. */
export function codeText(group: string, code: string): string {
  return hasText(`crewMedicalRecords.${group}.${code}`) ? rt(`${group}.${code}`) : code
}

export const MEDICAL_STATUS_TONES: Record<MedicalStatus, StatusTone> = {
  'fit-to-work': 'success',
  'fit-with-restrictions': 'warning',
  unfit: 'danger',
  'pending-update': 'info',
  'no-record': 'neutral',
}
export const COMPLIANCE_TONES: Record<ComplianceResult, StatusTone> = { compliant: 'success', 'action-required': 'warning', 'non-compliant': 'danger' }
export const CERTIFICATE_TONES: Record<CertificateStatus, StatusTone> = { valid: 'success', expiring: 'warning', expired: 'danger', missing: 'neutral' }

function trend(change: number, text: string): KpiTrend {
  const direction = change > 0 ? 'up' : change < 0 ? 'down' : 'flat'
  return { direction, text: direction === 'flat' ? ht('trend.same') : text, spoken: direction === 'flat' ? '' : ht(`trend.${direction}`) }
}

/** "2 vs. previous period", in crew members. */
export function countTrend(tile: DashboardTile): KpiTrend {
  return trend(tile.trend.change, ht('trend.change', { value: formatCount(Math.abs(tile.trend.change)) }))
}

/** "11.1 pts vs. previous period", for a rate. */
export function rateTrend(tile: DashboardTile): KpiTrend | undefined {
  const points = tile.trend.changePoints
  return points === null ? undefined : trend(points, ht('trend.points', { value: formatOneDecimal(Math.abs(points)) }))
}

export function gapTrend(gap: RecordsDashboard['renewalGap']): KpiTrend | undefined {
  if (gap.changeDays === null) return undefined
  const days = Math.abs(gap.changeDays)
  return trend(gap.changeDays, ht('trend.days', { count: days, value: formatOneDecimal(days) }))
}

export function percentText(percent: number | null): string {
  return percent === null ? rt('none') : `${formatOneDecimal(percent)}%`
}

/** An insight's sentence; null for a code this screen doesn't know yet. */
export function insightText(insight: RecordInsight, targetPercent: number): string | null {
  if (insight.code === 'overall-compliance') {
    const points = insight.changePoints ?? 0
    return [
      ht('insights.overall-compliance', { percent: formatOneDecimal(insight.percent ?? 0), target: targetPercent }),
      points === 0 ? null : ht('insights.overallChange', { direction: ht(points > 0 ? 'trend.up' : 'trend.down'), points: formatOneDecimal(Math.abs(points)) }),
    ]
      .filter(Boolean)
      .join(' ')
  }
  const known = hasText(`crewMedicalRecords.hub.insights.${insight.code}`) || hasText(`crewMedicalRecords.hub.insights.${insight.code}_other`)
  return known ? counted(`insights.${insight.code}`, insight.count ?? 0) : null
}

/** "MV Coral Horizon · Onboard", or that there is no assignment. */
export function vesselText(vessel: CrewRecordRow['vessel']): string {
  return vessel ? `${vessel.name} · ${codeText('assignment', vessel.assignment)}` : rt('assignment.none')
}

/** A record's purpose, with what was typed for Other. */
export function purposeText(item: { purpose: string | null; purposeOtherText: string | null }): string | null {
  return item.purpose === 'Other' && item.purposeOtherText ? item.purposeOtherText : item.purpose ? codeText('purpose', item.purpose) : null
}
