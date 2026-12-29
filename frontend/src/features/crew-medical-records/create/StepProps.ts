import type { Kept } from '../../medical-requests/tracking/hub/useKept.ts'
import type { RecordWizardServices } from '../services/index.ts'
import type { CertificateValues, RecordValues } from './recordForm.ts'
import type { RecordDraft, RecordValidation, WizardOptions } from './types.ts'
import type { RecordWizard } from './useRecordWizard.ts'

/** The certificate form. It is kept by the wizard, so moving between steps doesn't lose it. */
export type OpenCertificate = {
  /** The draft certificate being changed; null for a new one. */
  editing: { id: number; version: number; fileName: string | null } | null
  values: CertificateValues
}

/** What every step after choosing the crew member gets. */
export type StepProps = {
  wizard: RecordWizard
  draft: RecordDraft
  values: RecordValues
  options: WizardOptions
  services: RecordWizardServices
  today: string
}

/** The server's checks; loaded for steps 4 and 5. */
export type KeptValidation = Kept<RecordValidation | null>
