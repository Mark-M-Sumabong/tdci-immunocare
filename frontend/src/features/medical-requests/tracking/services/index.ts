import { apiTrackingDashboardService, type TrackingDashboardService } from './dashboard.ts'
import { apiTrackingExportService, type TrackingExportService } from './export.ts'
import { apiRequestPreviewService, type RequestPreviewService } from './preview.ts'
import { apiQuickTrackService, type QuickTrackService } from './quickTrack.ts'
import { apiTrackingListService, type TrackingListService } from './requestList.ts'
import { apiRequestSearchService, type RequestSearchService } from './search.ts'
import { apiRequestTrackingService, type RequestTrackingService } from './tracking.ts'

/** Everything the hub and the tracking flow load, so a test or a demo can swap the API for mocks in one place. */
export type TrackingServices = {
  requests: TrackingListService
  dashboard: TrackingDashboardService
  preview: RequestPreviewService
  exports: TrackingExportService
  search: RequestSearchService
  quickTrack: QuickTrackService
  tracking: RequestTrackingService
}

export const apiTrackingServices: TrackingServices = {
  requests: apiTrackingListService,
  dashboard: apiTrackingDashboardService,
  preview: apiRequestPreviewService,
  exports: apiTrackingExportService,
  search: apiRequestSearchService,
  quickTrack: apiQuickTrackService,
  tracking: apiRequestTrackingService,
}
