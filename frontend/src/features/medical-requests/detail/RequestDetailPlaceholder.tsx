import { ArrowLeft, CircleAlert } from 'lucide-react'
import { Panel } from '../../../components/Panel.tsx'
import { StatusBadge } from '../../../components/feedback/StatusBadge.tsx'
import { t } from '../../../i18n/i18n.ts'
import { appPaths, navigate } from '../../../routes/appRoute.ts'
import { NextStepsTimeline } from '../create/steps/SubmitStep/NextStepsTimeline.tsx'
import type { MedicalRequestServices } from '../services/index.ts'
import { statusLabel, statusTone } from '../statusConfig.ts'
import { useConfirmation } from '../submitted/useConfirmation.ts'
import '../create/CreateMedicalRequestPage.css'
import '../create/steps/ReviewAttachStep/ReviewAttachStep.css'
import '../create/steps/SubmitStep/SubmitStep.css'

/**
 * `/medical-requests/{id}`: the target of View Request & Tracking. A placeholder until request tracking is built
 * (out of scope for Step 5): the request's number, status and timeline, from the confirmation endpoint (the caller's
 * own submitted requests only).
 */
export function RequestDetailPlaceholder({ id, services }: { id: number; services?: MedicalRequestServices }) {
  const { state, retry } = useConfirmation(id, services)
  const text = (key: string, options?: Record<string, string>) => t(`medicalRequests.create.submit.detail.${key}`, options)

  return (
    <div className="create-request">
      <div className="page-header">
        <div>
          <h1 className="page-header__title">
            {state.kind === 'loaded' ? text('title', { number: state.request.requestNumber }) : text('titleFallback')}
          </h1>
          <p className="page-header__subtitle">{text('placeholder')}</p>
        </div>
      </div>
      <Panel title={t('medicalRequests.create.submit.card.status')}>
        {state.kind === 'loaded' ? (
          <div className="submission-confirmation">
            <StatusBadge label={statusLabel(state.request.status)} tone={statusTone(state.request.status)} prefix={t('medicalRequests.create.submit.card.statusPrefix')} />
            <NextStepsTimeline timeline={state.request.timeline} />
            <div>
              <button type="button" className="button" onClick={() => navigate(appPaths.submitted(id))}>
                <ArrowLeft size={16} aria-hidden="true" />
                {text('back')}
              </button>
            </div>
          </div>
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
                {t('medicalRequests.create.submit.confirmation.retry')}
              </button>
            ) : null}
          </div>
        )}
      </Panel>
    </div>
  )
}
