import type { StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import { hasText } from '../../../i18n/i18n.ts'
import { formatCount, formatOneDecimal } from '../../../utils/format.ts'
import { percentText, rt } from '../hub/recordsText.ts'
import { NO_VESSEL, type ComplianceQuery } from './complianceQuery.ts'
import { COMPLIANCE_CATEGORIES, type ComplianceCategory, type ComplianceFilterOptions, type ComplianceInsight } from './types.ts'

/** A text under `crewMedicalRecords.compliance.report.*`. */
export const ct = (key: string, options?: Record<string, unknown>) => rt(`compliance.report.${key}`, options)

export const CATEGORY_TONES: Record<ComplianceCategory, StatusTone> = {
  compliant: 'success',
  'expiring-soon': 'info',
  'action-required': 'warning',
  'non-compliant': 'danger',
}

/** "5 days overdue", "Expires today", "30 days". */
export function daysLeftText(days: number): string {
  if (days === 0) return ct('atRisk.today')
  return ct(days < 0 ? 'atRisk.overdue' : 'atRisk.left', { count: Math.abs(days) })
}

/** An insight's or recommendation's sentence; null for a code this screen doesn't know yet. */
export function complianceInsightText(insight: ComplianceInsight): string | null {
  const key = `crewMedicalRecords.compliance.report.insights.${insight.code}`
  if (!hasText(key) && !hasText(`${key}_other`)) return null
  const change = insight.changePoints ?? 0
  const said = ct(`insights.${insight.code}`, {
    count: insight.count ?? 0,
    formatted: formatCount(insight.count ?? 0),
    percent: percentText(insight.percent ?? null),
    vessel: insight.vessel ?? '',
  })
  return insight.code === 'overall-compliance' && change !== 0
    ? `${said} ${ct(change > 0 ? 'insights.up' : 'insights.down', { points: formatOneDecimal(Math.abs(change)) })}`
    : said
}

/** The filters' choices, as the drop-downs list them. */
export function choices(options: ComplianceFilterOptions | null) {
  return {
    vessels: [...(options?.vessels ?? []).map((vessel) => ({ value: String(vessel.id), label: vessel.name })), { value: NO_VESSEL, label: ct('filters.noVessel') }],
    types: (options?.certificateTypes ?? []).map((type) => ({ value: type.code, label: type.name })),
    clinics: (options?.clinics ?? []).map((clinic) => ({ value: String(clinic.id), label: clinic.name })),
    categories: COMPLIANCE_CATEGORIES.map((value) => ({ value, label: rt(`compliance.${value}`) })),
  }
}

/** The filters in use, in words: for print, a review and a share. */
export function scopeText(query: ComplianceQuery, options: ComplianceFilterOptions | null): string | null {
  const { vessels, types, clinics, categories } = choices(options)
  const named = (items: readonly { value: string; label: string }[], value: string) => (value ? (items.find((item) => item.value === value)?.label ?? value) : null)
  const parts = [named(vessels, query.vessel), named(types, query.certificate), named(clinics, query.clinicId ? String(query.clinicId) : ''), named(categories, query.category)]
  return parts.filter(Boolean).join(', ') || null
}
