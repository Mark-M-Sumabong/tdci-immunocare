import type { ReactNode } from 'react'
import { CircleAlert, Wallet } from 'lucide-react'
import { Panel } from '../../../../../components/Panel.tsx'
import { dt } from '../../detailText.ts'
import type { LoadState } from '../../useRequestDetail.ts'
import { CostBreakdownSection } from './sections/CostBreakdownSection.tsx'
import { CostDistributionSection } from './sections/CostDistributionSection.tsx'
import { CostInsightsSection } from './sections/CostInsightsSection.tsx'
import { CostOverviewSection } from './sections/CostOverviewSection.tsx'
import { CostSettlementTrackerSection } from './sections/CostSettlementTrackerSection.tsx'
import { CoverageDetailsSection } from './sections/CoverageDetailsSection.tsx'
import { costText, hasNoEstimate } from './costText.ts'
import type { CostSection, CostSectionType, CostTabData } from './types.ts'
import './CostTab.css'

/** The layouts: which sections go in the main and the side column (C8; one layout, `default`). */
const LAYOUTS: Record<CostTabData['layout'], { main: CostSectionType[]; side: CostSectionType[] }> = {
  default: {
    main: ['costOverview', 'coverageDetails', 'costBreakdown', 'costDistribution'],
    side: ['costSettlementTracker', 'costInsights'],
  },
}

/** A section's component; a failed section gets `null` and says so itself. */
function render(section: CostSection, currency: string): ReactNode {
  switch (section.type) {
    case 'costOverview':
      return <CostOverviewSection key={section.type} data={section.data ?? null} />
    case 'coverageDetails':
      return <CoverageDetailsSection key={section.type} data={section.data ?? null} />
    case 'costBreakdown':
      return <CostBreakdownSection key={section.type} data={section.data ?? null} />
    case 'costDistribution':
      return <CostDistributionSection key={section.type} data={section.data ?? null} />
    case 'costSettlementTracker':
      return <CostSettlementTrackerSection key={section.type} data={section.data ?? null} />
    case 'costInsights':
      return <CostInsightsSection key={section.type} data={section.data ?? null} currency={currency} />
    default:
      return null
  }
}

type CostTabProps = {
  state: LoadState<CostTabData>
  onRetry: () => void
}

/**
 * The Cost & Coverage tab (medical-request-cost-tab.md): Cost Overview, Coverage Details, Cost Breakdown and Cost
 * Distribution in the main column; the settlement tracker and Cost Insights beside them. The server decides every
 * amount, share, status and insight; this screen only formats and shows them. Only viewers with
 * `medical-requests.view-cost` get the tab at all. A section type this screen doesn't know is left out.
 */
export function CostTab({ state, onRetry }: CostTabProps) {
  if (state.kind === 'loading') {
    return (
      <p className="request-detail__status" role="status">
        {costText('loading')}
      </p>
    )
  }
  if (state.kind !== 'loaded') {
    const message =
      state.kind === 'not-found'
        ? dt('problems.notFound')
        : state.kind === 'forbidden'
          ? dt('problems.forbidden')
          : costText('loadFailed', { message: state.message })
    return (
      <div className="request-detail__problem" role="alert">
        <CircleAlert size={18} aria-hidden="true" />
        <p>{message}</p>
        {state.kind === 'error' ? (
          <button type="button" className="button button--small" onClick={onRetry}>
            {dt('problems.retry')}
          </button>
        ) : null}
      </div>
    )
  }

  if (hasNoEstimate(state.value)) {
    return (
      <Panel title={costText('title')} icon={<Wallet size={18} aria-hidden="true" />}>
        <p className="cost-tab__subtitle">{costText('subtitle')}</p>
        <p className="cost-tab__muted">{costText('empty')}</p>
      </Panel>
    )
  }

  const layout = LAYOUTS[state.value.layout] ?? LAYOUTS.default
  const column = (types: CostSectionType[]) =>
    state.value.sections.filter((section) => types.includes(section.type)).map((section) => render(section, state.value.currency))
  return (
    <div className="request-details cost-tab" role="group" aria-label={costText('columnsLabel')}>
      <div className="request-details__main">{column(layout.main)}</div>
      <div className="request-details__side">{column(layout.side)}</div>
    </div>
  )
}
