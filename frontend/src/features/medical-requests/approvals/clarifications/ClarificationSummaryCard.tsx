import { ChartNoAxesColumn } from 'lucide-react'
import { MetricList } from '../../../../components/data/MetricList.tsx'
import { Panel } from '../../../../components/Panel.tsx'
import { formatCount } from '../../../../utils/format.ts'
import type { Kept } from '../../tracking/hub/useKept.ts'
import { durationText } from '../queue/queueText.ts'
import type { ClarificationsDashboard } from '../types.ts'
import { clarificationCount, clt } from './clarificationText.ts'

/** The team's figures: how many wait for an answer, how long answers take, and how many came in time. */
export function ClarificationSummaryCard({ dashboard }: { dashboard: Kept<ClarificationsDashboard> }) {
  const { value, error, retry } = dashboard
  return (
    <Panel title={clt('summary.title')} icon={<ChartNoAxesColumn size={18} aria-hidden="true" />}>
      {error ? (
        <>
          <p className="hub__problem">{clt('summary.failed')}</p>
          <button type="button" className="button button--small" onClick={retry}>
            {clt('send.retry')}
          </button>
        </>
      ) : !value ? (
        <p role="status">{clt('send.loading')}</p>
      ) : (
        <MetricList
          columns={3}
          metrics={[
            { id: 'open', label: clt('summary.open'), value: formatCount(value.open) },
            {
              id: 'average',
              label: clt('summary.average'),
              value: value.averageMinutes === null ? '—' : durationText(value.averageMinutes, value.minutesPerDay),
              hint: value.averageMinutes === null ? clt('summary.noData') : clarificationCount('summary.averageHint', value.answered),
              muted: value.averageMinutes === null,
            },
            {
              id: 'compliance',
              label: clt('summary.compliance'),
              value: value.compliancePercent === null ? '—' : clt('summary.percent', { percent: value.compliancePercent }),
              hint: value.compliancePercent === null ? clt('summary.noData') : clarificationCount('summary.complianceHint', value.counted),
              muted: value.compliancePercent === null,
            },
          ]}
        />
      )}
    </Panel>
  )
}
