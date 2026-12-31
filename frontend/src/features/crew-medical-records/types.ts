import type { ApiSchemas, Narrow } from '../../api/apiTypes.ts'

// The Crew Medical Records API (docs/architecture/crew-medical-records.md, section 4). Codes arrive as strings.

export const MEDICAL_STATUSES = ['fit-to-work', 'fit-with-restrictions', 'unfit', 'pending-update', 'no-record'] as const
export const COMPLIANCE_RESULTS = ['compliant', 'action-required', 'non-compliant'] as const
export const CERTIFICATE_STATUSES = ['valid', 'expiring', 'expired', 'missing'] as const
export const EXPIRY_CHOICES = ['expired', '30', '60', '90'] as const
/** The tiles that filter the table, and the reviews that are due. */
export const RECORD_PRESETS = ['valid-clearances', 'expiring-soon', 'pending-updates', 'fit-to-work', 'review-due'] as const

export type MedicalStatus = (typeof MEDICAL_STATUSES)[number]
export type ComplianceResult = (typeof COMPLIANCE_RESULTS)[number]
export type CertificateStatus = (typeof CERTIFICATE_STATUSES)[number]
export type ExpiryChoice = (typeof EXPIRY_CHOICES)[number]
export type RecordPreset = (typeof RECORD_PRESETS)[number]

export type CrewRecordRow = Narrow<ApiSchemas['CrewRecordRowView'], { medicalStatus: MedicalStatus; compliance: ComplianceResult }>
export type CrewRecordList = Omit<ApiSchemas['CrewRecordListView'], 'items'> & { items: CrewRecordRow[] }
export type RecordFilterOptions = ApiSchemas['CrewRecordFilterOptionsView']

export type RecordsDashboard = ApiSchemas['CrewRecordDashboardView']
export type DashboardTile = ApiSchemas['CrewTileView']
export type CertificateBar = ApiSchemas['CertificateBarView']
export type RecordInsight = ApiSchemas['CrewInsightView']

export type CertificateLine = Omit<ApiSchemas['CertificateLineView'], 'status' | 'clinical'> & {
  status: CertificateStatus
  /** Left out without clinical access. */
  clinical?: ApiSchemas['CertificateClinicalView'] | null
}

/** A clinical tab: `{ "restricted": true }` and nothing else without clinical access. */
export type ClinicalTab<Item> = { restricted: boolean; items?: Item[] | null }

export type RecordHistoryItem = ApiSchemas['RecordHistoryItemView']
export type RecordExamination = ApiSchemas['RecordExaminationView']
export type RecordFile = ApiSchemas['RecordFileView']
export type OpenRecordUpdate = ApiSchemas['OpenRecordUpdateView']

export const PREVIEW_TABS = ['certificates', 'history', 'examinations', 'attachments'] as const
export type RecordPreviewTab = (typeof PREVIEW_TABS)[number]

/** One tab at a time: only the asked tab's data is there. */
export type RecordPreview = {
  crew: CrewRecordRow
  clinical: boolean
  updateRequest: OpenRecordUpdate | null
  nextReview: ApiSchemas['NextReviewView'] | null
  certificates?: CertificateLine[]
  history?: ClinicalTab<RecordHistoryItem>
  examinations?: ClinicalTab<RecordExamination>
  attachments?: ClinicalTab<RecordFile>
}

export type MedicalSummary = {
  generatedAt: string
  crew: CrewRecordRow
  clinical: boolean
  certificates: CertificateLine[]
  history: ClinicalTab<RecordHistoryItem>
  examinations: ClinicalTab<RecordExamination>
}

export type RecordUpdateOptions = ApiSchemas['RecordUpdateOptionsView']
export type RecordUpdateInput = { reasonCode: string; dueDate: string | null; assigneeUserId: number }
export type RecordUpdateChange = ApiSchemas['RecordUpdateChange']

/** What narrows the table; the export uses the same. */
export type RecordFilters = {
  q?: string
  status?: MedicalStatus
  vessel?: number
  certificateType?: string
  expiryWithin?: ExpiryChoice
  compliance?: ComplianceResult
  preset?: RecordPreset
}

/** An export takes at most this many selected crew members. */
export const MAX_SELECTED = 200
