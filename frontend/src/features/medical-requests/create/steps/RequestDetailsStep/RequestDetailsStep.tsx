import { StepSection } from '../StepSection.tsx'

/**
 * Step 1: who the request is for, what it is for, and by when. The fields (fields/) and their validation arrive in
 * Module 6; until then the step shows its frame only.
 */
export function RequestDetailsStep() {
  return (
    <StepSection
      title="Request Details"
      description="Choose the crew member, the type and purpose of the request, and when it should be completed."
    >
      <div className="wizard-step__placeholder">
        <p>The request details form arrives in the next module.</p>
      </div>
    </StepSection>
  )
}
