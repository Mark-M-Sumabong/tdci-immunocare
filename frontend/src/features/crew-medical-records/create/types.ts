import type { ApiSchemas, Narrow } from '../../../api/apiTypes.ts'

// The Create Medical Record wizard's API (docs/architecture/crew-medical-records.md, section 4).

export const WIZARD_MODES = ['create', 'update', 'certificates'] as const
/** `certificates` is Upload Certificate: steps 3 to 5 for one crew member. */
export type WizardMode = (typeof WIZARD_MODES)[number]

export const RECORD_PURPOSES = ['Peme', 'Renewal', 'Periodic', 'PostIllness', 'Other'] as const
export const RECORD_OUTCOMES = ['FitToWork', 'FitWithRestrictions', 'Unfit', 'Pending'] as const
export const DRAFT_CERTIFICATE_STATUSES = ['valid', 'expiring', 'expired', 'problem'] as const
export const WITHDRAWAL_REASONS = ['entered-in-error', 'revoked-by-issuer', 'not-applicable'] as const
export const CHECK_LEVELS = ['pass', 'warn', 'fail'] as const
export const READINESS_CODES = ['ready-for-onboarding', 'ready-with-restrictions', 'not-ready', 'expired'] as const

export type RecordPurpose = (typeof RECORD_PURPOSES)[number]
export type RecordOutcome = (typeof RECORD_OUTCOMES)[number]

export type RecordDraft = Narrow<ApiSchemas['RecordDraftView'], { mode: WizardMode }>
export type DraftCertificate = ApiSchemas['DraftCertificateView']
export type HeldCertificate = ApiSchemas['HeldCertificateView']
export type DraftAttachment = ApiSchemas['DraftAttachmentView']
export type WizardOptions = ApiSchemas['RecordWizardOptionsView']
export type WizardCertificateType = ApiSchemas['WizardCertificateTypeView']
export type WizardCrew = ApiSchemas['CrewOption']
export type LinkableRequest = ApiSchemas['LinkableRequestView']
export type RecordCreated = ApiSchemas['RecordCreatedView']
export type RecordValidation = ApiSchemas['RecordValidationView']
export type RecordCheck = ApiSchemas['RecordCheckView']
export type StepValues = ApiSchemas['RecordDraftValues']

/** The steps that save the draft; `review` has nothing to save. */
export const SAVED_STEPS = ['crew', 'details', 'certificates', 'attachments'] as const
export type SavedStep = (typeof SAVED_STEPS)[number]
export type WizardStepId = SavedStep | 'review'

/** The same limits as the API's (MedicalRecordEntry, CrewCertificate). */
export const RecordLimits = { Other: 100, Provider: 150, Physician: 150, License: 40, Restrictions: 500, Notes: 1000, Issuer: 150, Number: 60 } as const
