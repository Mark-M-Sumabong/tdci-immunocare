import { InfoCallout } from '../../../../components/feedback/InfoCallout.tsx'
import { StepSection } from '../../../medical-requests/create/steps/StepSection.tsx'
import { rt } from '../../hub/recordsText.ts'
import { clt, officerText } from './clearanceText.ts'
import { ReadinessResult } from './ReviewReadinessStep.tsx'
import type { Clearance } from './types.ts'
import { ApprovalProgress } from './ValidateApproveStep.tsx'

/** Step 4: approved, and waiting for its number and document. The button is the page's. */
export function GenerateDocumentStep({ clearance }: { clearance: Clearance }) {
  const { approval, actions, readiness, replacesId } = clearance
  return (
    <StepSection title={clt('steps.document')} description={clt('document.description')}>
      <InfoCallout tone="success" title={clt('document.ready', { name: officerText(approval?.officerName, approval?.officerTitle) })}>
        <p>{actions.issue ? clt('document.text') : clt('document.waiting', { by: clearance.createdByName ?? rt('none') })}</p>
        {replacesId ? <p>{clt('complete.replacesNow')}</p> : null}
      </InfoCallout>
      {readiness ? <ReadinessResult readiness={readiness} stopped /> : null}
      <ApprovalProgress clearance={clearance} />
    </StepSection>
  )
}
