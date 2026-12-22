import { PieChart } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { DonutChart } from '../../../../../../components/data/DonutChart.tsx'
import { formatMoney } from '../../../../../../utils/money.ts'
import { costText } from '../costText.ts'
import type { CostDistributionData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Cost Distribution: how the estimate splits across its items, as a ring with the total in the centre. The shares
 * and the "Other" slice are the server's (Q-M4-1); zero-cost items aren't sent.
 */
export function CostDistributionSection({ data }: { data: CostDistributionData | null }) {
  return (
    <Panel title={costText('distribution.title')} icon={<PieChart size={18} aria-hidden="true" />}>
      {!data ? (
        <SectionFailed />
      ) : data.slices.length === 0 ? (
        <p className="cost-tab__muted">{costText('distribution.empty')}</p>
      ) : (
        <DonutChart
          title={costText('distribution.chart')}
          total={{ label: costText('distribution.total'), amount: formatMoney(data.total) }}
          columns={{ item: costText('distribution.item'), amount: costText('distribution.amount'), percent: costText('distribution.share') }}
          slices={data.slices.map((slice, index) => ({
            id: slice.other ? 'other' : `${index}`,
            label: slice.other ? costText('distribution.other') : slice.item,
            amount: formatMoney(slice.amount),
            percent: slice.percent,
          }))}
        />
      )}
    </Panel>
  )
}
