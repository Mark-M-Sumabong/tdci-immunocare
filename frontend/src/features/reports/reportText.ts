import type { KpiTrend } from '../../components/data/KpiTile.tsx'
import type { ChartPeriod } from '../../components/data/PeriodLineChart.tsx'
import { t } from '../../i18n/i18n.ts'
import { formatCount, formatOneDecimal } from '../../utils/format.ts'
import type { ReportMonths } from './types.ts'

/** A text under `reports.*`. */
export const rt = (key: string, options?: Record<string, unknown>) => t(`reports.${key}`, options)

const monthFormat = new Intl.DateTimeFormat('en-US', { month: 'short', year: 'numeric', timeZone: 'UTC' })
const shortFormat = new Intl.DateTimeFormat('en-US', { month: 'short', year: '2-digit', timeZone: 'UTC' })
const dateOf = (month: string) => new Date(`${month}-01T00:00:00Z`)

/** "2027-01" → "Jan 2027". */
export const monthText = (month: string) => monthFormat.format(dateOf(month))

/** "Jul 2026 – Dec 2026"; one month is named once. */
export const monthsText = ({ from, to }: ReportMonths) => (from === to ? monthText(from) : `${monthText(from)} – ${monthText(to)}`)

/** A rate the server rounded to a whole percentage. Without one there were too few requests. */
export const wholePercentText = (percent: number | null | undefined) => (percent === null || percent === undefined ? rt('notEnough') : `${percent}%`)

/** A median in working days, e.g. "4.3 days". */
export const daysText = (days: number | null | undefined) => (days === null || days === undefined ? rt('notEnough') : rt('days', { days: formatOneDecimal(days) }))

/** An axis's amount, e.g. "₱250K": a round step, never somebody's figure. */
export const shortAmount = (amount: number, currency: string) =>
  new Intl.NumberFormat('en-PH', { style: 'currency', currency, notation: 'compact', maximumFractionDigits: 1, minimumFractionDigits: 0 }).format(amount)

export const percentText = (percent: number) => `${formatOneDecimal(percent)}%`

/** A chart's month; the running one says so. */
export const chartPeriod = ({ month, soFar }: { month: string; soFar: boolean }): ChartPeriod => ({
  label: soFar ? rt('soFar', { month: monthText(month) }) : monthText(month),
  short: shortFormat.format(dateOf(month)),
  unfinished: soFar,
})

/** A table's month: as on the chart, and whether the totals leave it out. */
export const tableMonth = (row: { month: string; soFar: boolean; inPeriod: boolean }) =>
  row.inPeriod ? chartPeriod(row).label : rt('notInTotals', { month: chartPeriod(row).label })

function trend(difference: number, amount: string, key: string, period: string, count?: number): KpiTrend {
  const direction = difference > 0 ? 'up' : difference < 0 ? 'down' : 'flat'
  return { direction, spoken: rt(`trend.${direction}`), text: rt(`trend.${direction === 'flat' ? 'same' : `${key}-${direction}`}`, { amount, period, count }) }
}

/** "12 more than Jan 2026 – Jun 2026": the count itself, because a percentage of a few requests says little. */
export const countTrend = (now: number, before: number, period: string) => trend(now - before, formatCount(Math.abs(now - before)), 'count', period)

const tenths = (now: number, before: number) => Math.round((now - before) * 10) / 10

/** "2.5 points higher than Jun 2026". A difference that rounds to 0.0 is none. `whole` for rates without a decimal. */
export function percentTrend(now: number, before: number, period: string, whole = false) {
  const difference = tenths(now, before)
  const size = Math.abs(difference)
  return trend(difference, whole ? formatCount(size) : formatOneDecimal(size), 'points', period, whole ? size : undefined)
}

/** "1.2 days longer than Jan 2026 – Jun 2026". */
export function daysTrend(now: number, before: number, period: string) {
  const difference = tenths(now, before)
  return trend(difference, formatOneDecimal(Math.abs(difference)), 'days', period)
}
