import { Wallet } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { MetricList, type Metric } from '../../../../../../components/data/MetricList.tsx'
import { MoneyText } from '../../../../../../components/data/MoneyText.tsx'
import { formatPercentText } from '../../../../../../utils/money.ts'
import { formatDate } from '../../../../create/format.ts'
import { costText } from '../costText.ts'
import type { CostOverviewData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * The tab's heading, its subtitle, and Cost Overview: the estimate, the actual cost (Part B; pending until clinic
 * billing), and the company's and the crew's shares with their percentages, all as the server sent them.
 */
export function CostOverviewSection({ data }: { data: CostOverviewData | null }) {
  return (
    <Panel title={costText('title')} icon={<Wallet size={18} aria-hidden="true" />}>
      <p className="cost-tab__subtitle">{costText('subtitle')}</p>
      <h3 className="cost-tab__subheading">{costText('overview.title')}</h3>
      {data ? <MetricList columns={2} metrics={overviewMetrics(data)} /> : <SectionFailed />}
    </Panel>
  )
}

function overviewMetrics(data: CostOverviewData): Metric[] {
  return [
    { id: 'estimated', label: costText('overview.estimated'), value: <MoneyText money={data.estimated} /> },
    data.actual
      ? {
          id: 'actual',
          label: costText('overview.actual'),
          value: <MoneyText money={data.actual} />,
          hint: data.actualAsOf ? costText('overview.actualAsOf', { date: formatDate(data.actualAsOf) }) : undefined,
        }
      : { id: 'actual', label: costText('overview.actual'), value: null, pending: true, hint: costText('actualPending') },
    {
      id: 'company',
      label: costText('overview.company'),
      value: <MoneyText money={data.company} />,
      hint: costText('overview.ofTotal', { percent: formatPercentText(data.companyPercent) }),
    },
    {
      id: 'crew',
      label: costText('overview.crew'),
      value: <MoneyText money={data.crew} />,
      hint: costText('overview.ofTotal', { percent: formatPercentText(data.crewPercent) }),
    },
  ]
}
