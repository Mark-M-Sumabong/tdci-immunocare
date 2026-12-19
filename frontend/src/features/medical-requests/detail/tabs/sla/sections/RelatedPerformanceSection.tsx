import { Building2 } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { MetricList, type Metric } from '../../../../../../components/data/MetricList.tsx'
import { averageMetric, slaText } from '../slaText.ts'
import type { AverageFigure, RelatedPerformanceData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Related Performance (S5): this year's averages for this request's clinic, HR approval and the purpose's whole cycle.
 * The clinic is the request's own, which the viewer already sees; nothing names another request or crew member (S9).
 */
export function RelatedPerformanceSection({ data }: { data: RelatedPerformanceData | null }) {
  return (
    <Panel title={slaText('related.title')} icon={<Building2 size={18} aria-hidden="true" />}>
      {data ? (
        <>
          <p className="sla-tab__subtitle">{slaText('related.subtitle')}</p>
          <MetricList columns={1} className="sla-tab__side-metrics" metrics={relatedMetrics(data)} />
          <p className="sla-tab__note">{slaText('company.note')}</p>
        </>
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}

function metric(id: string, label: string, figure: AverageFigure, what: string): Metric {
  const { value, muted, count } = averageMetric(figure)
  return { id, label, value, muted, hint: `${what} · ${count}` }
}

function relatedMetrics(data: RelatedPerformanceData): Metric[] {
  const metrics: Metric[] = []
  if (data.clinic) {
    metrics.push(metric('clinic', slaText('related.clinic'), data.clinic, slaText('related.clinicHint', { clinic: data.clinic.name })))
  }
  metrics.push(metric('approval', slaText('related.approval'), data.approval, slaText('related.approvalHint')))
  metrics.push(
    metric(
      'overall',
      slaText('related.overall', { purpose: data.overallCycle.purpose }),
      data.overallCycle,
      slaText('related.overallHint'),
    ),
  )
  return metrics
}
