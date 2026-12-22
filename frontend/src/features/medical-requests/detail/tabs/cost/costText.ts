import type { StatusTone } from '../../../../../components/feedback/StatusBadge.tsx'
import { hasText } from '../../../../../i18n/i18n.ts'
import { formatMoney, formatPercentText } from '../../../../../utils/money.ts'
import { formatDate } from '../../../create/format.ts'
import { dt } from '../../detailText.ts'
import type { CostInsight, CostTabData, CoverageStatus } from './types.ts'

/** A text under `medicalRequests.detail.cost.*`. */
export function costText(key: string, options?: Record<string, unknown>): string {
  return dt(`cost.${key}`, options)
}

const STATUS_TONES: Record<CoverageStatus, StatusTone> = {
  Covered: 'success',
  PartiallyCovered: 'info',
  ExceedsLimit: 'danger',
  NotCovered: 'warning',
}

/** The Coverage Status badge (C4, C8): its label and tone. An unknown status (a newer server) is shown neutral. */
export function coverageStatusBadge(status: CoverageStatus): { label: string; tone: StatusTone } {
  return hasText(`medicalRequests.detail.cost.coverage.statuses.${status}`)
    ? { label: costText(`coverage.statuses.${status}`), tone: STATUS_TONES[status] ?? 'neutral' }
    : { label: status, tone: 'neutral' }
}

/** Parameters that are amounts, sent as "1560.00" in the tab's currency. */
const AMOUNT_PARAMS = new Set(['amount', 'limit', 'min', 'max', 'from', 'to'])

/**
 * An insight's text (C9). Amounts are formatted in the tab's currency, percentages get their sign and dates are
 * written out; counts and clinic names are used as sent. An unknown key (a newer server) shows nothing rather than
 * the raw key.
 */
export function insightText(insight: CostInsight, currency: string): string {
  const base = `medicalRequests.detail.cost.insights.${insight.key}`
  if (!hasText(base) && !hasText(`${base}_other`)) {
    return ''
  }
  const params: Record<string, string | number> = {}
  for (const [name, value] of Object.entries(insight.params ?? {})) {
    params[name] = formatParam(name, value, currency)
  }
  return costText(`insights.${insight.key}`, params)
}

function formatParam(name: string, value: string, currency: string): string | number {
  if (AMOUNT_PARAMS.has(name)) {
    return formatMoney({ amount: value, currency })
  }
  if (name === 'percent') {
    return formatPercentText(value)
  }
  if (name === 'date' && /^\d{4}-\d{2}-\d{2}$/.test(value)) {
    return formatDate(value)
  }
  if (name === 'count' && /^\d+$/.test(value)) {
    // i18next picks the plural form from a number.
    return Number.parseInt(value, 10)
  }
  return value
}

/** No section has data and none failed: the request has no estimate (C8), so the tab shows one empty state. */
export function hasNoEstimate(data: CostTabData): boolean {
  return data.sections.every((section) => !section.error && section.data === undefined)
}
