import { ShieldCheck } from 'lucide-react'
import { DonutChart } from '../../../components/data/DonutChart.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { formatCount } from '../../../utils/format.ts'
import { COMPLIANCE_RESULTS, type RecordsDashboard } from '../types.ts'
import { ht, percentText, rt } from './recordsText.ts'

/** Active crew by compliance, against the company's target. */
export function ComplianceDonutCard({ dashboard }: { dashboard: RecordsDashboard }) {
  const tiles = { compliant: dashboard.compliant, 'action-required': dashboard.actionRequired, 'non-compliant': dashboard.nonCompliant }
  return (
    <Panel title={ht('donut.title')} icon={<ShieldCheck size={18} aria-hidden="true" />} className="records__compliance">
      {dashboard.totalCrew === 0 ? (
        <p className="hub__note">{ht('donut.empty')}</p>
      ) : (
        <DonutChart
          title={ht('donut.chart')}
          slices={COMPLIANCE_RESULTS.map((id) => ({
            id,
            label: rt(`compliance.${id}`),
            amount: formatCount(tiles[id].count),
            percent: (tiles[id].percent ?? 0).toFixed(1),
          }))}
          total={{ label: ht('donut.total'), amount: percentText(dashboard.compliant.percent) }}
          columns={{ item: ht('donut.item'), amount: ht('donut.amount'), percent: ht('donut.percent') }}
        />
      )}
      <p className="hub__note records__target">{ht('donut.target', { percent: dashboard.targetPercent })}</p>
    </Panel>
  )
}
