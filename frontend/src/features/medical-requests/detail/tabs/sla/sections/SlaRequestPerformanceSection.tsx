import { Target } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { MetricList, type Metric } from '../../../../../../components/data/MetricList.tsx'
import { StatusBadge } from '../../../../../../components/feedback/StatusBadge.tsx'
import { formatDate } from '../../../../create/format.ts'
import { slaLabel, slaTone } from '../../../detailText.ts'
import { riskBadge, slaText, workingDays } from '../slaText.ts'
import type { SlaRequestPerformanceData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Request Performance (S3): SLA compliance, and for an open request with a running SLA the projected delay, when
 * the results are expected and the risk of delay. The projection never changes the SLA status (S4).
 */
export function SlaRequestPerformanceSection({ data }: { data: SlaRequestPerformanceData | null }) {
  return (
    <Panel title={slaText('performance.title')} icon={<Target size={18} aria-hidden="true" />}>
      {data ? <MetricList columns={1} className="sla-tab__side-metrics" metrics={performanceMetrics(data)} /> : <SectionFailed />}
    </Panel>
  )
}

function performanceMetrics(data: SlaRequestPerformanceData): Metric[] {
  const none = slaText('none')
  const projected = data.risk !== null
  const closed = data.status === 'Met' || data.status === 'Breached'
  const basis = projected ? slaText(data.usesCompanyHistory ? 'performance.fromHistory' : 'performance.fromTargets') : undefined
  const risk = data.risk ? riskBadge(data.risk) : null
  return [
    {
      id: 'compliance',
      label: slaText('performance.compliance'),
      value: <StatusBadge label={slaLabel(data.status)} tone={slaTone(data.status)} />,
    },
    {
      id: 'delay',
      label: slaText('performance.projectedDelay'),
      value:
        data.projectedDelayDays !== null && data.projectedDelayDays > 0
          ? workingDays(data.projectedDelayDays)
          : projected || closed
            ? slaText('performance.noDelay')
            : none,
      hint: basis,
    },
    {
      id: 'completion',
      label: slaText('performance.projectedCompletion'),
      value: data.projectedCompletion ? formatDate(data.projectedCompletion) : none,
      hint: data.projectedCompletion ? slaText('performance.projectedCompletionHint') : undefined,
    },
    {
      id: 'risk',
      label: slaText('performance.risk'),
      value: risk ? <StatusBadge label={risk.label} tone={risk.tone} /> : none,
    },
  ]
}
