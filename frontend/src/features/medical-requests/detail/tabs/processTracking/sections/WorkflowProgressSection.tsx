import { Activity } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { ProgressMeter } from '../../../../../../components/feedback/ProgressMeter.tsx'
import { HorizontalWorkflowTracker } from '../../../../../../components/navigation/HorizontalWorkflowTracker.tsx'
import { dt } from '../../../detailText.ts'
import { ptText } from '../processTrackingText.ts'
import type { WorkflowProgressData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/** The tab's heading, its subtitle, and Workflow Progress: the count with a bar, and the six steps, numbered (C3). */
export function WorkflowProgressSection({ data }: { data: WorkflowProgressData | null }) {
  return (
    <Panel title={ptText('title')} icon={<Activity size={18} aria-hidden="true" />} className="process-tracking__progress">
      <p className="process-tracking__subtitle">{ptText('subtitle')}</p>
      <h3 className="process-tracking__subheading">{ptText('progress.title')}</h3>
      {data ? (
        <>
          <ProgressMeter
            value={data.completed}
            max={data.total}
            label={ptText('progress.label')}
            text={ptText('progress.summary', { completed: data.completed, total: data.total, percent: data.percent })}
          />
          <HorizontalWorkflowTracker
            variant="numbered"
            className="process-tracking__tracker"
            label={ptText('progress.trackerLabel')}
            steps={data.steps.map((step) => ({ id: step.key, label: step.name, state: step.state }))}
            stateText={{
              completed: dt('tracker.state.completed'),
              current: dt('tracker.state.current'),
              upcoming: dt('tracker.state.upcoming'),
              stopped: dt('tracker.state.stopped'),
            }}
          />
        </>
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}
