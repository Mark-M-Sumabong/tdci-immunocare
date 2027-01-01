import { apiCertificatesService, type CertificatesService } from './certificates.ts'
import { apiComplianceService, type ComplianceService } from './compliance.ts'
import { apiComplianceExportService, type ComplianceExportService } from './complianceExport.ts'
import { apiRecordDraftsService, type RecordDraftsService } from './recordDrafts.ts'
import { apiRecordRequestsService, type RecordRequestsService } from './recordRequests.ts'
import { apiRecordPreviewService, type RecordPreviewService } from './recordPreview.ts'
import { apiRecordsService, type RecordsService } from './records.ts'
import { apiRecordsDashboardService, type RecordsDashboardService } from './recordsDashboard.ts'
import { apiRecordsExportService, type RecordsExportService } from './recordsExport.ts'
import { apiRecordUpdateRequestService, type RecordUpdateRequestService } from './recordUpdateRequests.ts'
import { apiRecordUpdatesService, type RecordUpdatesService } from './recordUpdates.ts'
import { apiRecordValidationService, type RecordValidationService } from './recordValidation.ts'
import { apiReviewTasksService, type ReviewTasksService } from './reviewTasks.ts'
import { apiSummariesService, type SummariesService } from './summaries.ts'
import { apiSummaryTemplatesService, type SummaryTemplatesService } from './summaryTemplates.ts'

/** Everything the hub loads, so a test or a demo can swap the API for mocks in one place. */
export type CrewRecordServices = {
  records: RecordsService
  dashboard: RecordsDashboardService
  preview: RecordPreviewService
  updates: RecordUpdateRequestService
  exports: RecordsExportService
  reviews: Pick<RecordUpdatesService, 'setNextReview'>
}

export const apiCrewRecordServices: CrewRecordServices = {
  records: apiRecordsService,
  dashboard: apiRecordsDashboardService,
  preview: apiRecordPreviewService,
  updates: apiRecordUpdateRequestService,
  exports: apiRecordsExportService,
  reviews: apiRecordUpdatesService,
}

/** Everything Record Requests loads and saves; closing and asking are the hub's. */
export type RecordRequestServices = { requests: RecordRequestsService } & Pick<CrewRecordServices, 'records' | 'updates'>

export const apiRecordRequestServices: RecordRequestServices = { requests: apiRecordRequestsService, records: apiRecordsService, updates: apiRecordUpdateRequestService }

/** Everything the wizard loads and saves. */
export type RecordWizardServices = {
  drafts: RecordDraftsService
  certificates: CertificatesService
  validation: RecordValidationService
  /** For what is on file already: the certificates a crew member needs, and the files of the ones held. */
  preview: RecordPreviewService
}

export const apiRecordWizardServices: RecordWizardServices = {
  drafts: apiRecordDraftsService,
  certificates: apiCertificatesService,
  validation: apiRecordValidationService,
  preview: apiRecordPreviewService,
}

/** Everything the record update pages load and save. */
export type RecordUpdateServices = {
  updates: RecordUpdatesService
  /** For the crew member's medical status before there is a draft. */
  preview: RecordPreviewService
}

export const apiRecordUpdateServices: RecordUpdateServices = { updates: apiRecordUpdatesService, preview: apiRecordPreviewService }

/** Everything the medical summary pages load and save. */
export type MedicalSummaryServices = { summaries: SummariesService; templates: SummaryTemplatesService }

export const apiMedicalSummaryServices: MedicalSummaryServices = { summaries: apiSummariesService, templates: apiSummaryTemplatesService }

/** Everything the Compliance Report loads and saves. */
export type ComplianceServices = { compliance: ComplianceService; reviews: ReviewTasksService; exports: ComplianceExportService }

export const apiComplianceServices: ComplianceServices = { compliance: apiComplianceService, reviews: apiReviewTasksService, exports: apiComplianceExportService }
