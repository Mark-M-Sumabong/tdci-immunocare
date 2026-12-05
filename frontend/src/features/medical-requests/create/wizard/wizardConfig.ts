import type { ComponentType } from 'react'
import { ClinicScheduleStep } from '../steps/ClinicScheduleStep/ClinicScheduleStep.tsx'
import { RequestDetailsStep } from '../steps/RequestDetailsStep/RequestDetailsStep.tsx'
import { ReviewAttachStep } from '../steps/ReviewAttachStep/ReviewAttachStep.tsx'
import { ServiceCoverageStep } from '../steps/ServiceCoverageStep/ServiceCoverageStep.tsx'
import { SubmitStep } from '../steps/SubmitStep/SubmitStep.tsx'

/** A wizard step: its texts (i18n keys under medicalRequests.create.steps), its component, and how Next behaves. */
export type MedicalRequestStepConfig = {
  id: string
  /** Key of { label, description } under medicalRequests.create.steps. */
  textKey: string
  component: ComponentType
  /** Next saves the draft first (and stays on the step if that fails). Save as Draft is offered on these steps. */
  savesDraft: boolean
}

/**
 * The Create Medical Request steps, in order. **Adding, removing or reordering a step means editing only this
 * list** (plus the step's texts in i18n/en.ts): the stepper, the progress line, the footer and the page all read it.
 */
export const wizardSteps: readonly MedicalRequestStepConfig[] = [
  { id: 'request-details', textKey: 'requestDetails', component: RequestDetailsStep, savesDraft: true },
  { id: 'service-coverage', textKey: 'serviceCoverage', component: ServiceCoverageStep, savesDraft: false },
  { id: 'clinic-schedule', textKey: 'clinicSchedule', component: ClinicScheduleStep, savesDraft: false },
  { id: 'review-attach', textKey: 'reviewAttach', component: ReviewAttachStep, savesDraft: false },
  { id: 'submit', textKey: 'submit', component: SubmitStep, savesDraft: false },
]
