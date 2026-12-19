import type { ReactNode } from 'react'
import { CircleAlert } from 'lucide-react'
import { dt } from '../../detailText.ts'
import type { LoadState } from '../../useRequestDetail.ts'
import { PerformanceMetricsYtdSection } from './sections/PerformanceMetricsYtdSection.tsx'
import { RelatedPerformanceSection } from './sections/RelatedPerformanceSection.tsx'
import { SlaCountdownSection } from './sections/SlaCountdownSection.tsx'
import { SlaInsightsSection } from './sections/SlaInsightsSection.tsx'
import { SlaProgressSection } from './sections/SlaProgressSection.tsx'
import { SlaRequestPerformanceSection } from './sections/SlaRequestPerformanceSection.tsx'
import { SlaSummarySection } from './sections/SlaSummarySection.tsx'
import { SlaTrendSection } from './sections/SlaTrendSection.tsx'
import { StepPerformanceSection } from './sections/StepPerformanceSection.tsx'
import { slaText } from './slaText.ts'
import type { SlaSection, SlaSectionType, SlaTabData } from './types.ts'
import './SlaTab.css'

/** The layouts: which sections go in the main and the side column (S6; one layout, `default`, so far). */
const LAYOUTS: Record<SlaTabData['layout'], { main: SlaSectionType[]; side: SlaSectionType[] }> = {
  default: {
    main: ['slaSummary', 'slaProgress', 'stepPerformance', 'slaInsights'],
    side: ['slaCountdown', 'slaRequestPerformance', 'slaTrend', 'performanceMetricsYtd', 'relatedPerformance'],
  },
}

/** A section's component; a failed section gets `null` and says so itself. */
function render(section: SlaSection): ReactNode {
  switch (section.type) {
    case 'slaSummary':
      return <SlaSummarySection key={section.type} data={section.error ? null : section.data} />
    case 'slaProgress':
      return <SlaProgressSection key={section.type} data={section.error ? null : section.data} />
    case 'stepPerformance':
      return <StepPerformanceSection key={section.type} data={section.error ? null : section.data} />
    case 'slaInsights':
      return <SlaInsightsSection key={section.type} data={section.error ? null : section.data} />
    case 'slaCountdown':
      return <SlaCountdownSection key={section.type} data={section.error ? null : section.data} />
    case 'slaRequestPerformance':
      return <SlaRequestPerformanceSection key={section.type} data={section.error ? null : section.data} />
    case 'slaTrend':
      return <SlaTrendSection key={section.type} data={section.error ? null : section.data} />
    case 'performanceMetricsYtd':
      return <PerformanceMetricsYtdSection key={section.type} data={section.error ? null : section.data} />
    case 'relatedPerformance':
      return <RelatedPerformanceSection key={section.type} data={section.error ? null : section.data} />
  }
}

type SlaTabProps = {
  state: LoadState<SlaTabData>
  onRetry: () => void
}

/**
 * The SLA & Performance tab (medical-request-sla-tab.md): SLA Summary, SLA Progress, Step Performance and SLA
 * Insights in the main column; the countdown, Request Performance and, with the analytics permission, the company's
 * figures beside them. The server decides every status, figure and insight; this screen only shows them. A section
 * type this screen doesn't know is left out, and Section B is shown only when the server sent it (S9).
 */
export function SlaTab({ state, onRetry }: SlaTabProps) {
  if (state.kind === 'loading') {
    return (
      <p className="request-detail__status" role="status">
        {slaText('loading')}
      </p>
    )
  }
  if (state.kind !== 'loaded') {
    const message =
      state.kind === 'not-found'
        ? dt('problems.notFound')
        : state.kind === 'forbidden'
          ? dt('problems.forbidden')
          : slaText('loadFailed', { message: state.message })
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

  const layout = LAYOUTS[state.value.layout] ?? LAYOUTS.default
  const column = (types: SlaSectionType[]) => state.value.sections.filter((section) => types.includes(section.type)).map(render)
  return (
    <div className="request-details sla-tab" role="group" aria-label={slaText('columnsLabel')}>
      <div className="request-details__main">{column(layout.main)}</div>
      <div className="request-details__side">{column(layout.side)}</div>
    </div>
  )
}
