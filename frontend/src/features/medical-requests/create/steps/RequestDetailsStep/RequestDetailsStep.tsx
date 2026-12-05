import { t } from '../../../../../i18n/i18n.ts'
import { StepSection } from '../StepSection.tsx'
import { CrewMemberField } from './fields/CrewMemberField.tsx'
import { DeploymentField } from './fields/DeploymentField.tsx'
import { PriorityField } from './fields/PriorityField.tsx'
import { PurposeField } from './fields/PurposeField.tsx'
import { RemarksField } from './fields/RemarksField.tsx'
import { RequestingUnitField } from './fields/RequestingUnitField.tsx'
import { RequestTypeField } from './fields/RequestTypeField.tsx'
import { TargetDateField } from './fields/TargetDateField.tsx'
import './RequestDetailsStep.css'

/**
 * Step 1: who the request is for, what it is for, and by when. Each field reads and writes the shared form and shows
 * its own error, whether the browser's check or the API's found it.
 */
export function RequestDetailsStep() {
  return (
    <StepSection title={t('medicalRequests.create.details.title')} description={t('medicalRequests.create.details.description')}>
      <div className="request-details">
        <div className="request-details__full">
          <RequestTypeField />
        </div>
        <div className="request-details__full">
          <CrewMemberField />
        </div>
        <PurposeField />
        <DeploymentField />
        <div className="request-details__full">
          <PriorityField />
        </div>
        <RequestingUnitField />
        <TargetDateField />
        <div className="request-details__full">
          <RemarksField />
        </div>
      </div>
    </StepSection>
  )
}
