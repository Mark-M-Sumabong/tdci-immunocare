import { CalendarRange } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { MetricList, type Metric } from '../../../../../../components/data/MetricList.tsx'
import { slaText, workingDays } from '../slaText.ts'
import type { PerformanceMetricsYtdData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Performance Metrics (YTD) (S5): the request's purpose, completed requests this year. Rates and the average need
 * the minimum sample; counts are always shown. Aggregates of the session's company only (S9).
 */
export function PerformanceMetricsYtdSection({ data }: { data: PerformanceMetricsYtdData | null }) {
  return (
    <Panel title={slaText('ytd.title')} icon={<CalendarRange size={18} aria-hidden="true" />}>
      {!data ? (
        <SectionFailed />
      ) : data.totalRequests === 0 ? (
        <p className="sla-tab__muted">{slaText('ytd.empty', { purpose: data.purpose, year: data.year })}</p>
      ) : (
        <>
          <p className="sla-tab__subtitle">{slaText('ytd.subtitle', { purpose: data.purpose, year: data.year })}</p>
          <MetricList columns={2} className="sla-tab__side-metrics" metrics={ytdMetrics(data)} />
        </>
      )}
    </Panel>
  )
}

function ytdMetrics(data: PerformanceMetricsYtdData): Metric[] {
  const notEnough = slaText('company.notEnoughData')
  return [
    { id: 'total', label: slaText('ytd.total'), value: data.totalRequests },
    {
      id: 'compliance',
      label: slaText('ytd.compliance'),
      value: data.compliancePercent !== null ? `${data.compliancePercent}%` : notEnough,
      muted: data.compliancePercent === null,
    },
    {
      id: 'average',
      label: slaText('ytd.average'),
      value: data.averageCycleDays !== null ? workingDays(data.averageCycleDays) : notEnough,
      muted: data.averageCycleDays === null,
      hint: slaText('ytd.averageHint'),
    },
    { id: 'on-time', label: slaText('ytd.onTime'), value: data.onTime },
    {
      id: 'delayed',
      label: slaText('ytd.delayed'),
      value: data.delayedPercent !== null ? slaText('ytd.delayedShare', { count: data.delayed, percent: data.delayedPercent }) : data.delayed,
    },
  ]
}
