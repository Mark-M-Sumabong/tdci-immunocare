import type { ComponentType } from 'react'
import { AiAssistPanel } from '../panels/AiAssistPanel.tsx'
import { PackageRecommendationPanel } from '../panels/PackageRecommendationPanel.tsx'
import { ScheduleRecommendationPanel } from '../panels/ScheduleRecommendationPanel.tsx'
import { ClinicScheduleStep } from '../steps/ClinicScheduleStep/ClinicScheduleStep.tsx'
import { clinicScheduleSummary } from '../steps/ClinicScheduleStep/clinicScheduleSummary.ts'
import { SubmissionReadinessPanel } from '../panels/SubmissionReadinessPanel.tsx'
import { RequestDetailsStep } from '../steps/RequestDetailsStep/RequestDetailsStep.tsx'
import { requestDetailsSummary } from '../steps/RequestDetailsStep/requestDetailsSummary.ts'
import { ReviewAttachStep } from '../steps/ReviewAttachStep/ReviewAttachStep.tsx'
import { reviewAttachSummary } from '../steps/ReviewAttachStep/reviewAttachSummary.ts'
import { prefillServiceCoverage } from '../steps/ServiceCoverageStep/prefillServiceCoverage.ts'
import { ServiceCoverageStep } from '../steps/ServiceCoverageStep/ServiceCoverageStep.tsx'
import { serviceCoverageSummary } from '../steps/ServiceCoverageStep/serviceCoverageSummary.ts'
import { SubmitStep } from '../steps/SubmitStep/SubmitStep.tsx'
import type { FormPart } from './formModel.ts'
import type { MedicalRequestForm } from './MedicalRequestFormContext.ts'

/** One line of the Request Summary: a translated label and the value to show. `key` names rows Step 4 reuses. */
export type SummaryRow = { label: string; value: string; key?: string }

/**
 * What a step and its rail panel may use besides the form: opening another step that was reached already (Step 4's
 * Edit links, section 13.4). Steps that don't need it take no props.
 */
export type StepProps = {
  goToStep: (stepId: string) => void
  /** The step being shown (rail panels use it, e.g. to offer an Edit link to Step 4 from Step 5). */
  currentStepId: string
}

/**
 * Which footer buttons a step shows (section 14.16). Defaults: Cancel always, Previous except on the first step, Save as
 * Draft on a step that saves a part of the draft, and the primary button (Next, or Submit Request on the last step).
 */
export type StepFooterConfig = {
  cancel?: boolean
  back?: boolean
  /** The part Save as Draft saves; defaults to the step's draftPart. Null hides the button. */
  saveDraftPart?: FormPart | null
}

/** The footer buttons a step shows, with the defaults filled in. */
export type StepFooter = { cancel: boolean; back: boolean; saveDraftPart: FormPart | null }

export function stepFooter(step: MedicalRequestStepConfig, isFirst: boolean): StepFooter {
  return {
    cancel: step.footer?.cancel ?? true,
    back: !isFirst && (step.footer?.back ?? true),
    saveDraftPart: step.footer?.saveDraftPart === undefined ? step.draftPart : step.footer.saveDraftPart,
  }
}

/** A wizard step: its texts (i18n keys under medicalRequests.create.steps), its component, and how Next behaves. */
export type MedicalRequestStepConfig = {
  id: string
  /** Key of { label, description } under medicalRequests.create.steps. */
  textKey: string
  component: ComponentType<StepProps>
  /**
   * The part of the draft this step saves, or null. On such a step Save as Draft is offered, and Next saves first
   * (checked as complete) and stays on the step if that fails.
   */
  draftPart: FormPart | null
  /** The panel under the Request Summary in the right rail while this step is shown. */
  railPanel: ComponentType<StepProps>
  /** Runs when Next moves on to this step, before it shows (e.g. to prefill it). */
  prepare?: (form: MedicalRequestForm) => Promise<void>
  /** This step's rows in the Request Summary, shown after the request number and status in step order. */
  summaryRows?: (form: MedicalRequestForm) => SummaryRow[]
  /** Which footer buttons show; see {@link StepFooterConfig}. */
  footer?: StepFooterConfig
}

/**
 * The Create Medical Request steps, in order. **Adding, removing or reordering a step means editing only this
 * list** (plus the step's texts in i18n/en.ts): the stepper, the progress line, the footer, the rail, the Request
 * Summary and the page all read it.
 */
export const wizardSteps: readonly MedicalRequestStepConfig[] = [
  {
    id: 'request-details',
    textKey: 'requestDetails',
    component: RequestDetailsStep,
    draftPart: 'requestDetails',
    railPanel: AiAssistPanel,
    summaryRows: requestDetailsSummary,
  },
  {
    id: 'service-coverage',
    textKey: 'serviceCoverage',
    component: ServiceCoverageStep,
    draftPart: 'serviceCoverage',
    railPanel: PackageRecommendationPanel,
    prepare: prefillServiceCoverage,
    summaryRows: serviceCoverageSummary,
  },
  {
    id: 'clinic-schedule',
    textKey: 'clinicSchedule',
    component: ClinicScheduleStep,
    draftPart: 'clinicSchedule',
    railPanel: ScheduleRecommendationPanel,
    summaryRows: clinicScheduleSummary,
  },
  {
    id: 'review-attach',
    textKey: 'reviewAttach',
    component: ReviewAttachStep,
    draftPart: 'reviewAttach',
    railPanel: SubmissionReadinessPanel,
    summaryRows: reviewAttachSummary,
  },
  {
    id: 'submit',
    textKey: 'submit',
    component: SubmitStep,
    draftPart: null,
    // The live readiness, as on Step 4 (section 14.2): Submit Request waits for it.
    railPanel: SubmissionReadinessPanel,
    // Nothing on Step 5 is saved in the draft (the attestation goes with the submission), but Save as Draft stays
    // as on Steps 1–4 (section 14.2): it saves Step 4's part, so the user can leave with the draft saved.
    footer: { saveDraftPart: 'reviewAttach' },
  },
]
