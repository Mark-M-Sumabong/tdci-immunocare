import { apiCertificatesService, type CertificatesService } from './certificates.ts'
import { apiRecordDraftsService, type RecordDraftsService } from './recordDrafts.ts'
import { apiRecordPreviewService, type RecordPreviewService } from './recordPreview.ts'
import { apiRecordsService, type RecordsService } from './records.ts'
import { apiRecordsDashboardService, type RecordsDashboardService } from './recordsDashboard.ts'
import { apiRecordsExportService, type RecordsExportService } from './recordsExport.ts'
import { apiRecordUpdateRequestService, type RecordUpdateRequestService } from './recordUpdateRequests.ts'
import { apiRecordValidationService, type RecordValidationService } from './recordValidation.ts'

/** Everything the hub loads, so a test or a demo can swap the API for mocks in one place. */
export type CrewRecordServices = {
  records: RecordsService
  dashboard: RecordsDashboardService
  preview: RecordPreviewService
  updates: RecordUpdateRequestService
  exports: RecordsExportService
}

export const apiCrewRecordServices: CrewRecordServices = {
  records: apiRecordsService,
  dashboard: apiRecordsDashboardService,
  preview: apiRecordPreviewService,
  updates: apiRecordUpdateRequestService,
  exports: apiRecordsExportService,
}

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
