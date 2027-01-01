import { ShieldCheck } from 'lucide-react'
import { DonutChart } from '../../../components/data/DonutChart.tsx'
import { Panel } from '../../../components/Panel.tsx'
import { formatCount } from '../../../utils/format.ts'
import { codeText, percentText } from '../hub/recordsText.ts'
import { ct } from './complianceText.ts'
import type { ComplianceReport } from './types.ts'

/** The four categories. They never overlap, so they add up to everyone shown. */
export function OverallComplianceDonut({ report }: { report: ComplianceReport }) {
  const percent = percentText(report.compliant.percent)
  return (
    <Panel title={ct('donut.title')} icon={<ShieldCheck size={18} aria-hidden="true" />} className="compliance__donut">
      {report.totalCrew === 0 ? (
        <p className="hub__note">{ct('donut.empty')}</p>
      ) : (
        <>
          <p className="hub__strong">{ct('donut.headline', { percent, count: formatCount(report.compliant.count), total: formatCount(report.totalCrew) })}</p>
          <DonutChart
            title={ct('donut.chart')}
            slices={report.categories.map((slice) => ({
              id: slice.category,
              label: codeText('compliance', slice.category),
              amount: formatCount(slice.count),
              percent: (slice.percent ?? 0).toFixed(1),
            }))}
            total={{ label: ct('donut.total'), amount: percent }}
            columns={{ item: ct('donut.item'), amount: ct('donut.amount'), percent: ct('donut.percent') }}
          />
        </>
      )}
    </Panel>
  )
}
