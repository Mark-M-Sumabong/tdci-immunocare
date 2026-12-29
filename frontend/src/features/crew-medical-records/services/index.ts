import { apiRecordPreviewService, type RecordPreviewService } from './recordPreview.ts'
import { apiRecordsService, type RecordsService } from './records.ts'
import { apiRecordsDashboardService, type RecordsDashboardService } from './recordsDashboard.ts'
import { apiRecordsExportService, type RecordsExportService } from './recordsExport.ts'
import { apiRecordUpdateRequestService, type RecordUpdateRequestService } from './recordUpdateRequests.ts'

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
