import type { ApiSchemas } from '../../../api/apiTypes.ts'
import type { ProcessTrackingDetailsData } from '../detail/tabs/processTracking/types.ts'
import type { AuditEvent } from '../detail/tabs/audit/types.ts'
import type {
  DocumentBadge,
  DocumentStage,
  ExaminationResults,
  FinalDetails,
  MissingPendingRow,
  OverviewTimelineItem,
  RequestDetailsTab,
  ResultsClearanceDetails,
} from '../types/requestDetail.ts'

// Team Requests' payloads (docs/architecture/medical-request-tracking.md, section 4), from the generated API types.

type Api = ApiSchemas

/** Whose requests (decision 1). `accessible` is everything the user can open. */
export type TrackingScope = 'my' | 'team' | 'all' | 'accessible'

export type TrackingItem = Api['TrackingItemView']
export type TrackingGroup = Api['TrackingGroupView']
export type TrackingList = Api['TrackingListView']
export type TrackingFilterOptions = Api['TrackingFilterOptionsView']
export type RequestDashboard = Api['RequestDashboardView']

/** What a list, its export and its printed copy have in common. Empty values are left out of the address. */
export type TrackingFilters = {
  scope: TrackingScope
  /** At least 2 characters. */
  q?: string
  serviceType?: number | null
  clinicId?: number | null
  crewId?: number | null
  /** A status, or `in-progress`, `with-issues` or `closed`. */
  status?: string
  from?: string
  to?: string
}

export type TrackingListQuery = TrackingFilters & {
  groupBy?: 'crew' | 'clinic' | null
  /** Not with `groupBy`: groups are listed by name. */
  sort?: string
  page?: number
  pageSize?: number
}

/** The API's largest page. */
export const TRACKING_MAX_PAGE_SIZE = 50

/** An export takes at most this many selected rows; the whole list can be longer. */
export const MAX_SELECTED = 200

export const PREVIEW_TABS = ['tracking', 'details', 'documents', 'results', 'history'] as const

export type PreviewTab = (typeof PREVIEW_TABS)[number]

/** One current document: where it belongs and how its review stands. A restricted one has no type and no time. */
export type DocumentStatus = {
  stage: DocumentStage
  status: DocumentBadge
  documentType?: string
  uploadedAt?: string
  restricted?: boolean
}

/** The preview's sections: the full page's own, shorter, and two lists only the preview has. */
export type PreviewSectionData = {
  processTrackingDetails: ProcessTrackingDetailsData
  requestInformation: RequestDetailsTab['profile']
  schedulingPreference: RequestDetailsTab['scheduling']
  documentStatusList: { documents: DocumentStatus[] }
  missingPendingDocuments: { rows: MissingPendingRow[] }
  resultsClearanceDetails: ResultsClearanceDetails
  examinationResults: ExaminationResults
  finalDetails: FinalDetails
  examinationSummary: ExaminationResults
  activityLog: { items: AuditEvent[]; hasMore: boolean }
  requestTimeline: { items: OverviewTimelineItem[] }
}

/** A section with its data, or `error: true` when the server couldn't build it (the others still render). */
export type PreviewSection = {
  [T in keyof PreviewSectionData]: { type: T; data: PreviewSectionData[T]; error?: false } | { type: T; data?: undefined; error: true }
}[keyof PreviewSectionData]

export type RequestPreview = {
  header: Api['RequestPreviewHeaderView']
  tab: PreviewTab
  sections: PreviewSection[]
  /** What the viewer's permissions leave out of the tab. */
  restricted: 'outcome' | 'audit-trail' | null
}
