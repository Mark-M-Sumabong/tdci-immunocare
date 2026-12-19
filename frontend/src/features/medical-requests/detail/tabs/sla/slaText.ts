import type { StatusTone } from '../../../../../components/feedback/StatusBadge.tsx'
import type { DeltaDirection } from '../../../../../components/feedback/DeltaIndicator.tsx'
import { hasText } from '../../../../../i18n/i18n.ts'
import { formatDate } from '../../../create/format.ts'
import { dt, formatDays } from '../../detailText.ts'
import type { AverageFigure, DelayRisk, SlaInsight, StepTimeliness } from './types.ts'

/** A text under `medicalRequests.detail.sla.*`. */
export function slaText(key: string, options?: Record<string, unknown>): string {
  return dt(`sla.${key}`, options)
}

/** "3.6 working days". */
export function workingDays(days: number): string {
  return slaText('workingDays', { days: formatDays(days) })
}

const TIMELINESS_TONES: Record<StepTimeliness, StatusTone> = {
  OnTime: 'success',
  Late: 'danger',
  InProgress: 'info',
  NotStarted: 'neutral',
}

export function timelinessBadge(timeliness: StepTimeliness): { label: string; tone: StatusTone } {
  return { label: slaText(`steps.timeliness.${timeliness}`), tone: TIMELINESS_TONES[timeliness] }
}

const RISK_TONES: Record<DelayRisk, StatusTone> = { Low: 'success', Medium: 'warning', High: 'danger' }

export function riskBadge(risk: DelayRisk): { label: string; tone: StatusTone } {
  return { label: slaText(`performance.riskLevel.${risk}`), tone: RISK_TONES[risk] }
}

/** A step's variance (S2): signed, with whether that is faster, slower or on target. Fewer days is better. */
export function varianceParts(days: number): { value: string; label: string; direction: DeltaDirection } {
  if (days === 0) {
    return { value: formatDays(0), label: slaText('steps.variance.even'), direction: 'even' }
  }
  const value = `${days > 0 ? '+' : '−'}${formatDays(Math.abs(days))}`
  return days > 0
    ? { value, label: slaText('steps.variance.slower'), direction: 'worse' }
    : { value, label: slaText('steps.variance.faster'), direction: 'better' }
}

/**
 * An insight's text (S7). The parameters are numbers in invariant form ("3.6"), step names and dates; numbers are
 * formatted here. An unknown key (a newer server) shows nothing rather than the raw key.
 */
export function insightText(insight: SlaInsight): string {
  if (!hasText(`medicalRequests.detail.sla.insights.${insight.key}`)) {
    return ''
  }
  const params: Record<string, string> = {}
  for (const [name, value] of Object.entries(insight.params ?? {})) {
    params[name] = formatParam(name, value)
  }
  return slaText(`insights.${insight.key}`, { ...params, context: params.next ? 'next' : undefined })
}

function formatParam(name: string, value: string): string {
  if (name === 'date' && /^\d{4}-\d{2}-\d{2}$/.test(value)) {
    return formatDate(value)
  }
  if (name === 'days' || name === 'over') {
    const number = Number(value)
    return Number.isFinite(number) ? formatDays(number) : value
  }
  return value
}

/** "Jul" from "2026-07"; the year is added when the months span two years ("Jan 2027"). */
export function monthLabel(month: string, withYear: boolean): string {
  const [year, number] = month.split('-').map(Number)
  if (!year || !number) {
    return month
  }
  return new Intl.DateTimeFormat('en', { month: 'short', year: withYear ? 'numeric' : undefined, timeZone: 'UTC' }).format(
    new Date(Date.UTC(year, number - 1, 1)),
  )
}

/** A company average (S5): "1.2 working days", or "Not enough data" below the minimum sample, with the sample size. */
export function averageMetric(figure: AverageFigure): { value: string; muted: boolean; count: string } {
  const count = slaText('company.requests', { count: figure.sample })
  return figure.notEnoughData || figure.averageDays === null
    ? { value: slaText('company.notEnoughData'), muted: true, count }
    : { value: workingDays(figure.averageDays), muted: false, count }
}
