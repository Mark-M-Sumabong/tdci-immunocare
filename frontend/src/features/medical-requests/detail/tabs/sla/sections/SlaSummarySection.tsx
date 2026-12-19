import { Gauge } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { MetricList, type Metric } from '../../../../../../components/data/MetricList.tsx'
import { StatusBadge } from '../../../../../../components/feedback/StatusBadge.tsx'
import { formatDate, formatMoment } from '../../../../create/format.ts'
import { remainingText, slaFinalText, slaLabel, slaTone } from '../../../detailText.ts'
import { slaText, workingDays } from '../slaText.ts'
import type { SlaSummaryData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * The tab's heading, its subtitle, and SLA Summary: `SlaCalculator`'s result (S1), so the status, due date, elapsed
 * and remaining read exactly as on the summary strip and the Overview.
 */
export function SlaSummarySection({ data }: { data: SlaSummaryData | null }) {
  return (
    <Panel title={slaText('title')} icon={<Gauge size={18} aria-hidden="true" />}>
      <p className="sla-tab__subtitle">{slaText('subtitle')}</p>
      <h3 className="sla-tab__subheading">{slaText('summary.title')}</h3>
      {data ? (
        <>
          <MetricList columns={3} metrics={summaryMetrics(data)} />
          <p className="sla-tab__note">{slaText('summary.rule')}</p>
        </>
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}

function summaryMetrics(data: SlaSummaryData): Metric[] {
  const none = slaText('none')
  const stoppedAt = data.stoppedAt
  const final = stoppedAt ? slaFinalText({ ...data, stoppedAt }) : null
  return [
    { id: 'status', label: slaText('summary.status'), value: <StatusBadge label={slaLabel(data.status)} tone={slaTone(data.status)} /> },
    { id: 'target', label: slaText('summary.target'), value: workingDays(data.targetWorkingDays) },
    {
      id: 'started',
      label: slaText('summary.started'),
      value: data.startedAt ? formatMoment(data.startedAt) : data.status === 'NotStarted' ? slaText('summary.notStarted') : none,
    },
    { id: 'due', label: slaText('summary.due'), value: data.dueDate ? formatDate(data.dueDate) : none },
    { id: 'elapsed', label: slaText('summary.elapsed'), value: data.elapsedDays !== null ? workingDays(data.elapsedDays) : none },
    final && stoppedAt
      ? { id: 'result', label: slaText('summary.result'), value: final, hint: slaText('summary.stoppedAt', { time: formatMoment(stoppedAt) }) }
      : { id: 'remaining', label: slaText('summary.remaining'), value: remainingText(data) },
  ]
}
