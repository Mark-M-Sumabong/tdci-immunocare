import type { ReactNode } from 'react'
import { CircleAlert } from 'lucide-react'
import { dt } from '../../detailText.ts'
import type { LoadState } from '../../useRequestDetail.ts'
import { ptText } from './processTrackingText.ts'
import { CurrentStepDetailsSection } from './sections/CurrentStepDetailsSection.tsx'
import { KeyMilestonesSection } from './sections/KeyMilestonesSection.tsx'
import { ProcessTrackingDetailsSection } from './sections/ProcessTrackingDetailsSection.tsx'
import { WorkflowProgressSection } from './sections/WorkflowProgressSection.tsx'
import type { ProcessTrackingSection, ProcessTrackingSectionType, ProcessTrackingTabData } from './types.ts'
import './ProcessTrackingTab.css'

/** The section types this screen draws. */
const SECTION_TYPES: readonly ProcessTrackingSectionType[] = ['workflowProgress', 'processTrackingDetails', 'currentStepDetails', 'keyMilestones']

/** The layouts: which sections go in the main and the side column (section 15.3; one layout, `default`, so far). */
const LAYOUTS: Record<ProcessTrackingTabData['layout'], { main: ProcessTrackingSectionType[]; side: ProcessTrackingSectionType[] }> = {
  default: { main: ['workflowProgress', 'processTrackingDetails'], side: ['currentStepDetails', 'keyMilestones'] },
}

/** A section's component; a failed section gets `null` and says so itself. */
function render(section: ProcessTrackingSection): ReactNode {
  switch (section.type) {
    case 'workflowProgress':
      return <WorkflowProgressSection key={section.type} data={section.error ? null : section.data} />
    case 'processTrackingDetails':
      return <ProcessTrackingDetailsSection key={section.type} data={section.error ? null : section.data} />
    case 'currentStepDetails':
      return <CurrentStepDetailsSection key={section.type} data={section.error ? null : section.data} />
    case 'keyMilestones':
      return <KeyMilestonesSection key={section.type} data={section.error ? null : section.data} />
  }
}

type ProcessTrackingTabProps = {
  state: LoadState<ProcessTrackingTabData>
  onRetry: () => void
}

/**
 * The Process Tracking tab (medical-request-process-tracking.md): Workflow Progress and Process Tracking Details in the
 * main column, Current Step Details and Key Milestones & Targets beside them. The server decides every status, owner,
 * target and remark; this screen only shows them. Sections render in the server's order within their column, and a
 * section type this screen doesn't know is left out.
 */
export function ProcessTrackingTab({ state, onRetry }: ProcessTrackingTabProps) {
  if (state.kind === 'loading') {
    return (
      <p className="request-detail__status" role="status">
        {ptText('loading')}
      </p>
    )
  }
  if (state.kind !== 'loaded') {
    const message =
      state.kind === 'not-found'
        ? dt('problems.notFound')
        : state.kind === 'forbidden'
          ? dt('problems.forbidden')
          : ptText('loadFailed', { message: state.message })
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
  const known = state.value.sections.filter((section) => SECTION_TYPES.includes(section.type))
  const column = (types: ProcessTrackingSectionType[]) => known.filter((section) => types.includes(section.type)).map(render)
  return (
    <div className="request-details process-tracking" role="group" aria-label={ptText('columnsLabel')}>
      <div className="request-details__main">{column(layout.main)}</div>
      <div className="request-details__side">{column(layout.side)}</div>
    </div>
  )
}
