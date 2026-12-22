import { ShieldCheck } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { MetricList, type Metric } from '../../../../../../components/data/MetricList.tsx'
import { MoneyText } from '../../../../../../components/data/MoneyText.tsx'
import { StatusBadge } from '../../../../../../components/feedback/StatusBadge.tsx'
import { coverageLabel } from '../../../detailText.ts'
import { costText, coverageStatusBadge } from '../costText.ts'
import type { CoverageDetailsData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Coverage Details: the coverage chosen in Step 2, the policy as it was when the estimate was taken (its name, version
 * and limit), what is left of the limit, and the Coverage Status the server worked out (C4).
 */
export function CoverageDetailsSection({ data }: { data: CoverageDetailsData | null }) {
  return (
    <Panel title={costText('coverage.title')} icon={<ShieldCheck size={18} aria-hidden="true" />}>
      {data ? (
        <>
          <MetricList columns={3} metrics={coverageMetrics(data)} />
          {data.changedFromPolicy ? <p className="cost-tab__note">{costText('coverage.changedFromPolicy')}</p> : null}
        </>
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}

function coverageMetrics(data: CoverageDetailsData): Metric[] {
  const none = costText('none')
  const status = coverageStatusBadge(data.status)
  const share = data.companySharePercent
  return [
    {
      id: 'type',
      label: costText('coverage.type'),
      value: data.coverageType ? coverageLabel({ type: data.coverageType, companySharePercent: null }) : none,
    },
    {
      id: 'share',
      label: costText('coverage.share'),
      value: data.coverageType === 'PartiallyCovered' && share !== null ? `${share}%` : data.coverageType === 'CompanyCovered' ? '100%' : data.coverageType === 'SelfPay' ? '0%' : none,
    },
    { id: 'status', label: costText('coverage.status'), value: <StatusBadge label={status.label} tone={status.tone} /> },
    {
      id: 'policy',
      label: costText('coverage.policy'),
      value: data.policy
        ? data.policy.version !== null
          ? costText('coverage.policyVersion', { name: data.policy.name, version: data.policy.version })
          : data.policy.name
        : costText('coverage.noPolicy'),
    },
    {
      id: 'limit',
      label: costText('coverage.limit'),
      value: data.limitPerRequest ? <MoneyText money={data.limitPerRequest} /> : costText('coverage.noLimit'),
    },
    {
      id: 'remaining',
      label: costText('coverage.remaining'),
      value: data.remainingLimit ? <MoneyText money={data.remainingLimit} /> : none,
    },
  ]
}
