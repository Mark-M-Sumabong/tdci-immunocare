import { Route } from 'lucide-react'
import { Panel } from '../../../../../../components/Panel.tsx'
import { HorizontalWorkflowTracker } from '../../../../../../components/navigation/HorizontalWorkflowTracker.tsx'
import { formatMoment } from '../../../../create/format.ts'
import { dt } from '../../../detailText.ts'
import { costText } from '../costText.ts'
import type { CostSettlementTrackerData } from '../types.ts'
import { SectionFailed } from './SectionFailed.tsx'

/**
 * Cost & Settlement: Cost Estimated (at submission), Coverage Confirmed (at approval), then Final Cost and Settlement,
 * which Part B records. States and times are the server's.
 */
export function CostSettlementTrackerSection({ data }: { data: CostSettlementTrackerData | null }) {
  return (
    <Panel title={costText('tracker.title')} icon={<Route size={18} aria-hidden="true" />}>
      {data ? (
        <>
          <HorizontalWorkflowTracker
            variant="numbered"
            className="cost-tab__tracker"
            label={costText('tracker.label')}
            steps={data.steps.map((step) => ({
              id: step.id,
              label: costText(`tracker.steps.${step.id}`),
              state: step.state,
              detail: step.at ? formatMoment(step.at) : undefined,
            }))}
            stateText={{
              completed: dt('tracker.state.completed'),
              current: dt('tracker.state.current'),
              upcoming: dt('tracker.state.upcoming'),
              stopped: dt('tracker.state.stopped'),
            }}
          />
          <p className="cost-tab__note">{costText('tracker.note')}</p>
        </>
      ) : (
        <SectionFailed />
      )}
    </Panel>
  )
}
