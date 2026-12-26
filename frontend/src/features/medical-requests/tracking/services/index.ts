import { apiTrackingDashboardService, type TrackingDashboardService } from './dashboard.ts'
import { apiTrackingExportService, type TrackingExportService } from './export.ts'
import { apiRequestPreviewService, type RequestPreviewService } from './preview.ts'
import { apiTrackingListService, type TrackingListService } from './requestList.ts'

/** Everything the hub loads, so a test or a demo can swap the API for mocks in one place. */
export type TrackingServices = {
  requests: TrackingListService
  dashboard: TrackingDashboardService
  preview: RequestPreviewService
  exports: TrackingExportService
}

export const apiTrackingServices: TrackingServices = {
  requests: apiTrackingListService,
  dashboard: apiTrackingDashboardService,
  preview: apiRequestPreviewService,
  exports: apiTrackingExportService,
}
