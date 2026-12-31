import { useState } from 'react'
import { Permission, hasPermission } from '../../../auth/permissions.ts'
import { useSession } from '../../../auth/sessionContext.ts'
import { t } from '../../../i18n/i18n.ts'
import type { MedicalRequestServices } from '../services/index.ts'
import { DiscardDraft } from './DiscardDraft.tsx'
import { readDraftIdFromUrl } from './draftUrl.ts'
import { RequestSummaryPanel } from './panels/RequestSummaryPanel.tsx'
import { RenewalNotice } from './RenewalNotice.tsx'
import { readWizardStart } from './renewalUrl.ts'
import { MedicalRequestFormProvider } from './wizard/MedicalRequestFormProvider.tsx'
import { MedicalRequestWizard } from './wizard/MedicalRequestWizard.tsx'
import { useMedicalRequestWizard } from './wizard/useMedicalRequestWizard.ts'
import { wizardSteps } from './wizard/wizardConfig.ts'
import './CreateMedicalRequestPage.css'

type CreateMedicalRequestPageProps = {
  /** Leaves the wizard (Cancel). */
  onCancel: () => void
  /** Defaults to the real API; tests pass mockServices(). */
  services?: MedicalRequestServices
}

/**
 * Medical Requests → Create Request (permission medical-requests.create). Composition only: the page header, the
 * wizard, and the right rail (the Request Summary and the current step's panel), all sharing one form. With
 * `?draft=<id>` in the address it reopens that draft.
 */
export function CreateMedicalRequestPage({ onCancel, services }: CreateMedicalRequestPageProps) {
  const { user } = useSession()
  const [initialDraftId] = useState(readDraftIdFromUrl)
  const [start] = useState(() => readWizardStart())
  const canSave = hasPermission(user.permissions, Permission.MedicalRequestsCreate)
  const canSubmit = hasPermission(user.permissions, Permission.MedicalRequestsSubmit)
  const wizard = useMedicalRequestWizard(wizardSteps.length)
  const RailPanel = wizardSteps[wizard.currentIndex].railPanel
  const goToStep = (stepId: string) => wizard.goTo(wizardSteps.findIndex((step) => step.id === stepId))

  return (
    <MedicalRequestFormProvider services={services}>
      <div className="create-request">
        <div className="page-header">
          <div>
            <h1 className="page-header__title">{t('medicalRequests.create.title')}</h1>
            <p className="page-header__subtitle">{t('medicalRequests.create.subtitle')}</p>
          </div>
          {canSave ? (
            <div className="page-header__tools">
              <DiscardDraft onDiscarded={onCancel} />
            </div>
          ) : null}
        </div>
        {start ? <RenewalNotice from={start} /> : null}
        <div className="create-request__layout">
          <MedicalRequestWizard wizard={wizard} onCancel={onCancel} initialDraftId={initialDraftId} canSave={canSave} canSubmit={canSubmit} />
          <aside className="create-request__rail" aria-label={t('medicalRequests.create.railLabel')}>
            <RequestSummaryPanel />
            <RailPanel goToStep={goToStep} currentStepId={wizardSteps[wizard.currentIndex].id} />
          </aside>
        </div>
      </div>
    </MedicalRequestFormProvider>
  )
}
