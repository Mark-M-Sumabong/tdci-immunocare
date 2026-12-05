import { AiAssistPanel } from './panels/AiAssistPanel.tsx'
import { RequestSummaryPanel } from './panels/RequestSummaryPanel.tsx'
import { MedicalRequestFormProvider } from './wizard/MedicalRequestFormProvider.tsx'
import { MedicalRequestWizard } from './wizard/MedicalRequestWizard.tsx'
import type { MedicalRequestServices } from '../services/index.ts'
import './CreateMedicalRequestPage.css'

type CreateMedicalRequestPageProps = {
  /** Leaves the wizard (Cancel). */
  onCancel: () => void
  /** Defaults to the real API; tests pass mockServices(). */
  services?: MedicalRequestServices
}

/**
 * Medical Requests → Create Request (permission medical-requests.create). Composition only: the page header, the
 * wizard, and the right rail, all sharing one form.
 */
export function CreateMedicalRequestPage({ onCancel, services }: CreateMedicalRequestPageProps) {
  return (
    <MedicalRequestFormProvider services={services}>
      <div className="create-request">
        <div className="page-header">
          <div>
            <h1 className="page-header__title">Create Medical Request</h1>
            <p className="page-header__subtitle">Prepare a medical request for a crew member. You can save it as a draft and finish it later.</p>
          </div>
        </div>
        <div className="create-request__layout">
          <MedicalRequestWizard onCancel={onCancel} />
          <aside className="create-request__rail" aria-label="Request summary and recommendations">
            <RequestSummaryPanel />
            <AiAssistPanel />
          </aside>
        </div>
      </div>
    </MedicalRequestFormProvider>
  )
}
