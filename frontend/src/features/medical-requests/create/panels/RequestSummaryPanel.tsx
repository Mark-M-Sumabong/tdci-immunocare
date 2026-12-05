import { FileText } from 'lucide-react'
import { Panel } from '../../../../components/Panel.tsx'
import { useMedicalRequestForm } from '../wizard/MedicalRequestFormContext.ts'

/**
 * The Request Summary on the right: the request number once saved, and the Step 1 choices as they are made.
 * Module 5 shows the frame and the draft's number; Module 6 adds the chosen values.
 */
export function RequestSummaryPanel() {
  const { draft, values } = useMedicalRequestForm()

  return (
    <Panel title="Request Summary" icon={<FileText size={16} aria-hidden="true" />} className="request-summary">
      <dl className="request-summary__list">
        <div className="request-summary__row">
          <dt>Request No.</dt>
          <dd>{draft ? draft.requestNumber : 'Assigned when saved'}</dd>
        </div>
        <div className="request-summary__row">
          <dt>Status</dt>
          <dd>{draft ? draft.status : 'New'}</dd>
        </div>
        <div className="request-summary__row">
          <dt>Crew</dt>
          <dd>{values.crewMember?.displayName ?? '—'}</dd>
        </div>
      </dl>
    </Panel>
  )
}
