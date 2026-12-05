import type { ComponentType } from 'react'
import type { WizardStep } from '../../../../components/wizard/wizardTypes.ts'
import { ClinicScheduleStep } from '../steps/ClinicScheduleStep/ClinicScheduleStep.tsx'
import { RequestDetailsStep } from '../steps/RequestDetailsStep/RequestDetailsStep.tsx'
import { ReviewAttachStep } from '../steps/ReviewAttachStep/ReviewAttachStep.tsx'
import { ServiceCoverageStep } from '../steps/ServiceCoverageStep/ServiceCoverageStep.tsx'
import { SubmitStep } from '../steps/SubmitStep/SubmitStep.tsx'

/** A wizard step: what the stepper shows, and the component that renders it. */
export type MedicalRequestStepConfig = WizardStep & {
  component: ComponentType
  /** False while the step is a placeholder: the wizard can show it, but its work can't be done yet. */
  built: boolean
}

/**
 * The Create Medical Request steps, in order. **Adding, removing or reordering a step means editing only this
 * list**: the stepper, the progress line, the footer and the page all read it.
 */
export const wizardSteps: readonly MedicalRequestStepConfig[] = [
  { id: 'request-details', label: 'Request Details', description: 'Crew & purpose', component: RequestDetailsStep, built: false },
  { id: 'service-coverage', label: 'Service & Coverage', description: 'Tests & entitlement', component: ServiceCoverageStep, built: false },
  { id: 'clinic-schedule', label: 'Clinic & Schedule', description: 'Where & when', component: ClinicScheduleStep, built: false },
  { id: 'review-attach', label: 'Review & Attach', description: 'Check & documents', component: ReviewAttachStep, built: false },
  { id: 'submit', label: 'Submit', description: 'Send for processing', component: SubmitStep, built: false },
]
