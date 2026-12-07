import { useMemo } from 'react'
import { ArrowRight, CircleAlert, FilePlus, RotateCcw } from 'lucide-react'
import { Stepper } from '../../../components/wizard/Stepper.tsx'
import { WizardFooter } from '../../../components/wizard/WizardFooter.tsx'
import { WizardProgress } from '../../../components/wizard/WizardProgress.tsx'
import type { WizardStep } from '../../../components/wizard/wizardTypes.ts'
import { t } from '../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../routes/appRoute.ts'
import { RequestInsightsPanel } from '../create/panels/RequestInsightsPanel.tsx'
import { WhatsNextPanel } from '../create/panels/WhatsNextPanel.tsx'
import { StepSection } from '../create/steps/StepSection.tsx'
import { SubmissionConfirmation } from '../create/steps/SubmitStep/SubmissionConfirmation.tsx'
import { wizardSteps } from '../create/wizard/wizardConfig.ts'
import type { MedicalRequestServices } from '../services/index.ts'
import { useConfirmation } from './useConfirmation.ts'
import '../create/CreateMedicalRequestPage.css'

type SubmittedPageProps = {
  id: number
  /** Starts a new, empty Create Medical Request. */
  onCreateAnother: () => void
  /** Defaults to the real API; tests and previews pass mockServices(). */
  services?: MedicalRequestServices
}

/**
 * `/medical-requests/{id}/submitted` (section 14.15): Step 5's confirmation for a submitted request, loaded from the
 * API, so a refresh shows it again. Every step shows as completed; the footer offers only View Request & Tracking and
 * Create Another Request, because the request can't be edited any more.
 */
export function SubmittedPage({ id, onCreateAnother, services }: SubmittedPageProps) {
  const { state, retry } = useConfirmation(id, services)
  const steps = useMemo<WizardStep[]>(
    () =>
      wizardSteps.map((step) => ({
        id: step.id,
        label: t(`medicalRequests.create.steps.${step.textKey}.label`),
        description: t(`medicalRequests.create.steps.${step.textKey}.description`),
      })),
    [],
  )
  const last = steps.length - 1

  return (
    <div className="create-request">
      <div className="page-header">
        <div>
          <h1 className="page-header__title">{t('medicalRequests.create.title')}</h1>
          <p className="page-header__subtitle">{t('medicalRequests.create.submit.confirmation.pageTitle')}</p>
        </div>
      </div>
      <div className="create-request__layout">
        <div className="create-request__card" aria-busy={state.kind === 'loading' || undefined}>
          {/* Past the last step: every step is completed and none is current. */}
          <Stepper
            steps={steps}
            currentIndex={steps.length}
            reachedIndex={last}
            label={t('medicalRequests.create.progressLabel')}
            stateText={(stepState) => t(`medicalRequests.create.stepState.${stepState}`)}
          />
          <WizardProgress
            current={steps.length}
            total={steps.length}
            format={(current, total) => t('medicalRequests.create.stepOf', { current, total })}
            detail={steps[last].label}
          />
          <div className="create-request__step">
            <StepSection title={t('medicalRequests.create.submit.confirmation.sectionTitle')}>
              {state.kind === 'loaded' ? (
                <SubmissionConfirmation request={state.request} />
              ) : state.kind === 'loading' ? (
                <p className="ai-assist__empty" role="status">
                  {t('medicalRequests.create.submit.confirmation.loading')}
                </p>
              ) : (
                <div className="create-request__problem" role="alert">
                  <CircleAlert size={18} aria-hidden="true" />
                  <p>
                    {state.kind === 'not-found'
                      ? t('medicalRequests.create.submit.confirmation.notFound')
                      : t('medicalRequests.create.submit.confirmation.loadFailed', { message: state.message })}
                  </p>
                  {state.kind === 'error' ? (
                    <button type="button" className="button button--small" onClick={retry}>
                      <RotateCcw size={14} aria-hidden="true" />
                      {t('medicalRequests.create.submit.confirmation.retry')}
                    </button>
                  ) : null}
                </div>
              )}
            </StepSection>
          </div>
          <WizardFooter
            secondary={{
              label: t('medicalRequests.create.submit.confirmation.createAnother'),
              onClick: onCreateAnother,
              icon: <FilePlus size={16} aria-hidden="true" />,
            }}
            primary={
              state.kind === 'loaded'
                ? {
                    label: t('medicalRequests.create.submit.confirmation.viewRequest'),
                    onClick: () => navigate(appPaths.request(id)),
                    icon: <ArrowRight size={16} aria-hidden="true" />,
                  }
                : undefined
            }
          />
        </div>
        <aside className="create-request__rail" aria-label={t('medicalRequests.create.railLabel')}>
          {state.kind === 'loaded' ? (
            <>
              <RequestInsightsPanel snapshot={state.request.readiness} />
              <WhatsNextPanel items={state.request.whatsNext} />
            </>
          ) : null}
        </aside>
      </div>
    </div>
  )
}
