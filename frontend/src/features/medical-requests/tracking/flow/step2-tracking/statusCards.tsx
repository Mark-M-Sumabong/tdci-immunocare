import { Activity, ChartPie, Route, TriangleAlert } from 'lucide-react'
import { DonutChart } from '../../../../../components/data/DonutChart.tsx'
import { StatusBadge } from '../../../../../components/feedback/StatusBadge.tsx'
import { HorizontalWorkflowTracker } from '../../../../../components/navigation/HorizontalWorkflowTracker.tsx'
import { Panel } from '../../../../../components/Panel.tsx'
import { formatCount } from '../../../../../utils/format.ts'
import { statusTone } from '../../../statusConfig.ts'
import { hubStatusLabel, issueLabel } from '../../hub/hubText.ts'
import type { RequestTracking } from '../../types.ts'
import { ft, statusDescription, stepOutcome, stepStateText, trackingSteps } from '../flowText.ts'

/** Every step of the request's own process, with when it happened or its plan; the current one is highlighted. */
export function ProgressTimelineCard({ view }: { view: RequestTracking }) {
  return (
    <Panel title={ft('view.timeline')} icon={<Route size={18} aria-hidden="true" />}>
      <HorizontalWorkflowTracker label={ft('view.timeline')} steps={trackingSteps(view)} stateText={stepStateText()} variant="numbered" />
    </Panel>
  )
}

/** The status in a sentence that never hints at the outcome, and what needs attention, as the hub's list says it. */
export function CurrentStatusCard({ view }: { view: RequestTracking }) {
  const { status, key } = view.currentStatus
  const text = statusDescription(key)
  return (
    <Panel title={ft('view.status')} icon={<Activity size={18} aria-hidden="true" />}>
      <div className="track__stack">
        {/* A draft isn't tracked, so its status never arrives here. */}
        {status === 'Draft' ? null : <StatusBadge label={hubStatusLabel(status)} tone={statusTone(status)} />}
        {text ? <p className="hub__note">{text}</p> : null}
        {view.issues.length > 0 ? (
          <p className="hub__issues track__issues">
            <TriangleAlert size={13} aria-hidden="true" />
            {ft('view.issues')} {view.issues.map(issueLabel).join(', ')}
          </p>
        ) : null}
      </div>
    </Panel>
  )
}

/** How much of the process is done, as the server counts it, and each step with its date or how it stands. */
export function ProgressDonutCard({ view: { progress, steps } }: { view: RequestTracking }) {
  return (
    <Panel title={ft('view.progress')} icon={<ChartPie size={18} aria-hidden="true" />} className="track__progress">
      {progress && steps ? (
        <>
          <DonutChart
            title={ft('view.progressTitle')}
            slices={[
              {
                id: 'completed',
                label: ft('view.progressDone'),
                amount: formatCount(progress.completed),
                percent: progress.percent.toFixed(1),
              },
              {
                id: 'remaining',
                label: ft('view.progressLeft'),
                amount: formatCount(progress.total - progress.completed),
                percent: (100 - progress.percent).toFixed(1),
              },
            ]}
            total={{ label: ft('view.progressComplete'), amount: `${progress.percent}%` }}
            columns={{ item: ft('view.columnItem'), amount: ft('view.columnAmount'), percent: ft('view.columnPercent') }}
          />
          <ul className="track__steps-list">
            {steps.map((step) => (
              <li key={step.key}>
                <span>{step.name}</span>
                <span className="hub__muted">{stepOutcome(step)}</span>
              </li>
            ))}
          </ul>
        </>
      ) : (
        <p className="hub__note">{ft('view.stepsMissing')}</p>
      )}
    </Panel>
  )
}
