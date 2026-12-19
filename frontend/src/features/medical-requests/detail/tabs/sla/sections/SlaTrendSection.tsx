import { ChartLine } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { TrendLineChart } from '../../../../../../components/data/TrendLineChart.tsx'
import { monthLabel, slaText } from '../slaText.ts'
import type { SlaTrendData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

const percent = (value: number) => `${value}%`

/**
 * SLA Compliance Trend (S11): the share of completed requests that met the SLA, for the request's purpose, over the
 * last six months. A month below the minimum sample is a gap. Aggregates of the session's company only (S9).
 */
export function SlaTrendSection({ data }: { data: SlaTrendData | null }) {
  return (
    <Panel title={slaText('trend.title')} icon={<ChartLine size={18} aria-hidden="true" />}>
      {!data ? (
        <SectionFailed />
      ) : data.months.every((month) => month.compliancePercent === null) ? (
        <p className="sla-tab__muted">{slaText('trend.empty', { purpose: data.purpose })}</p>
      ) : (
        <>
          <TrendLineChart
            title={slaText('trend.chartTitle', { purpose: data.purpose })}
            points={trendPoints(data)}
            format={percent}
            gapText={slaText('company.notEnoughData')}
            columns={{ period: slaText('trend.columns.period'), value: slaText('trend.columns.value') }}
          />
          {data.months.some((month) => month.notEnoughData) ? <p className="sla-tab__note">{slaText('trend.gapNote')}</p> : null}
          <p className="sla-tab__note">{slaText('company.note')}</p>
        </>
      )}
    </Panel>
  )
}

function trendPoints(data: SlaTrendData) {
  const years = new Set(data.months.map((month) => month.month.slice(0, 4)))
  return data.months.map((month) => ({
    label: monthLabel(month.month, years.size > 1 && month.month.endsWith('-01')),
    value: month.notEnoughData ? null : month.compliancePercent,
  }))
}
