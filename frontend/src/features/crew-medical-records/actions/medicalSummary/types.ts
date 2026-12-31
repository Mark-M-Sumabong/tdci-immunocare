import type { ApiSchemas, Narrow } from '../../../../api/apiTypes.ts'
import type { CrewRecordRow } from '../../types.ts'

// Medical summaries (docs/architecture/crew-medical-records.md, E4). A saved summary keeps its codes as they were made.

export const SUMMARY_TYPES = ['full', 'deployment-readiness', 'certificates', 'medical-history'] as const
export const SUMMARY_SECTIONS = [
  'personal-info',
  'medical-history',
  'certificates',
  'examinations',
  'fit-to-work',
  'immunizations',
  'attachments',
  'compliance-notes',
  'insights',
] as const
export const SUMMARY_FORMATS = ['pdf', 'print', 'share'] as const

export type SummaryType = (typeof SUMMARY_TYPES)[number]
export type SummarySection = (typeof SUMMARY_SECTIONS)[number]
export type SummaryFormat = (typeof SUMMARY_FORMATS)[number]

export type SummaryContent = ApiSchemas['SummaryContent']
export type SummaryCertificate = ApiSchemas['SummaryCertificate']
export type SummaryInsight = ApiSchemas['SummaryInsight']
export type SummaryAssessment = ApiSchemas['SummaryAssessment']
export type SummaryAction = ApiSchemas['SummaryAction']
export type SummaryDue = ApiSchemas['SummaryDue']
export type SummaryExam = ApiSchemas['SummaryExam']
export type SummaryHistoryEntry = ApiSchemas['SummaryHistoryEntry']
export type SummaryAttachment = ApiSchemas['SummaryAttachment']

export type SummaryTypeOption = Narrow<ApiSchemas['SummaryTypeOption'], { code: SummaryType; sections: SummarySection[]; required: SummarySection[] }>
export type SummarySectionOption = Narrow<ApiSchemas['SummarySectionOption'], { code: SummarySection }>

/** `latestExam` is left out without clinical access. */
export type SummaryPreview = Omit<ApiSchemas['SummaryPreviewView'], 'crew' | 'types' | 'sections' | 'latestExam'> & {
  crew: CrewRecordRow
  latestExam?: string | null
  types: SummaryTypeOption[]
  sections: SummarySectionOption[]
}

/** What to make. The server checks all of it. */
export type SummaryValues = { type: SummaryType; from: string; to: string; sections: SummarySection[]; notes: string | null }
export type SummaryGenerated = ApiSchemas['SummaryGeneratedView']
/** `notes` and `sharedWith` are left out for who may not read them. */
export type MedicalSummary = Omit<ApiSchemas['MedicalSummaryView'], 'notes' | 'sharedWith'> & {
  notes?: string | null
  sharedWith?: ApiSchemas['SummaryShareView'][] | null
}
export type SummaryRecipient = ApiSchemas['SummaryRecipientView']

export type SummaryTemplate = Narrow<ApiSchemas['SummaryTemplateView'], { type: SummaryType; sections: SummarySection[]; format: SummaryFormat }>
export type SummaryTemplates = { items: SummaryTemplate[]; max: number }
export type SummaryTemplateValues = { name: string; type: SummaryType; sections: SummarySection[]; format: SummaryFormat }

export const MAX_NOTES = 500
export const MAX_TEMPLATE_NAME = 60
/** At most this many people at once. */
export const MAX_RECIPIENTS = 20
