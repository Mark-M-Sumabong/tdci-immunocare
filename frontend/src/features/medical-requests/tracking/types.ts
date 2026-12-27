import type { ApiSchemas } from '../../../api/apiTypes.ts'
import type { ProcessTrackingDetailsData, ProcessTrackingRow } from '../detail/tabs/processTracking/types.ts'
import type { AuditEvent } from '../detail/tabs/audit/types.ts'
import type { SlaInsight, SlaSection } from '../detail/tabs/sla/types.ts'
import type {
  DocumentBadge,
  DocumentsTabSection,
  DocumentStage,
  ExaminationResults,
  FinalDetails,
  MissingPendingRow,
  NextAction,
  OverviewSection,
  OverviewTimelineItem,
  RequestDetail,
  RequestDetailsTab,
  ResultsClearanceDetails,
  SlaTurnaround,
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
  /** A Quick Track preset, not together with `status`. */
  preset?: string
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

// ---- The tracking flow (Part C) ----

/** Step 1's Search By (section 4.1), in its order. */
export const SEARCH_BY = ['requestId', 'crewId', 'crewName', 'clinicRef'] as const

export type SearchBy = (typeof SEARCH_BY)[number]

/** `by` and `value` go together; without them at least one filter is needed. */
export type TrackingSearchQuery = {
  by?: SearchBy
  value?: string
  /** "Include My Requests Only". */
  mine?: boolean
  crewId?: number | null
  serviceType?: number | null
  clinicId?: number | null
  status?: string
  from?: string
  to?: string
  page?: number
}

/** The list's shape; with exactly one request found, `match` holds its preview. */
export type TrackingSearchResult = Api['TrackingSearchView']
export type TrackingMatch = Api['TrackingMatchView']
export type QuickTrack = Api['QuickTrackView']

export type TrackingFlowStep = Api['TrackingFlowStepView']
export type TrackingLink = Api['TrackingLinkView']

/** GET /{id}/tracking: Step 2. The parts the detail page also shows have its types, for its cards. */
export type RequestTracking = Omit<Api['RequestTrackingView'], 'frame' | 'sla' | 'nextAction' | 'activity' | 'documents'> & {
  frame: RequestDetail
  sla: SlaTurnaround
  nextAction: NextAction
  /** `events` with view-audit-trail, otherwise `steps`; never both. */
  activity: { events: AuditEvent[] | null; steps: ProcessTrackingRow[] | null; hasMore: boolean }
  documents: { documents: DocumentStatus[]; results: { status: string; releasedAt: string | null } }
}

/** Step 3's tabs (decision 6). The last one is the request page's own tab, with its own endpoints. */
export const TRACKING_TABS = ['request-details', 'medical-procedures', 'documents-results', 'sla-performance', 'activity-history', 'notes-communication'] as const

export type TrackingTab = (typeof TRACKING_TABS)[number]

/** A sentence of the analysis: one of the SLA tab's insights, or one about the request. */
export type RequestAnalysisItem = Omit<SlaInsight, 'params'> & { source: string; params: Record<string, string> }

type CardSectionData = Pick<PreviewSectionData, 'requestInformation' | 'documentStatusList' | 'activityLog' | 'processTrackingDetails'> &
  Pick<
    { [S in OverviewSection as S['type']]: S['data'] },
    | 'requestTimeline'
    | 'requestedSchedule'
    | 'clinicScheduleDetails'
    | 'scheduledProcedures'
    | 'examinationProgress'
    | 'examinationResults'
    | 'examinationSummary'
    | 'resultsClearanceDetails'
  > & {
    trackingInsight: { items: RequestAnalysisItem[] }
    linkedRequests: { links: TrackingLink[] }
    assignmentHistory: Api['AssignmentHistorySection']
  }

/** A section drawn as one card, or `error: true` when the server couldn't build it. */
export type TrackingCardSection = {
  [T in keyof CardSectionData]: { type: T; data: CardSectionData[T]; error?: false } | { type: T; data?: undefined; error: true }
}[keyof CardSectionData]

/** GET /{id}/tabs/{tab}?context=tracking: Step 3. The sections are the request page's own, by tab and status. */
export type TrackingTabContent = Omit<Api['TrackingTabView'], 'tab' | 'sections' | 'allowedActions' | 'restricted'> & {
  tab: TrackingTab
  sections: (TrackingCardSection | DocumentsTabSection | SlaSection)[]
  /** The documents tab's own. */
  allowedActions?: 'upload'[]
  restricted: 'outcome' | 'audit-trail' | null
}

/** GET /{id}/tracking/actions: Step 4. */
export type RelatedActions = Omit<Api['RelatedActionsView'], 'history'> & { history: RequestTracking['activity'] }
export type RelatedAction = Api['RelatedActionView']
export type Recommendation = Api['RecommendationView']

export type AssignableUsers = Api['AssignableUsersView']
export type AssignableUser = Api['AssignableUserView']
export type AssignInput = Api['AssignInput']
export type CrewReminderInput = Api['CrewReminderInput']
export type TrackingChange = Api['TrackingChange']

/** What this request is to the other one. All but the first need the same crew member. */
export const LINK_TYPES = ['Related', 'FollowUp', 'Duplicate', 'Replaces'] as const

export type LinkType = (typeof LINK_TYPES)[number]

/** The most characters of an assignment's or a reminder's note. */
export const TRACKING_NOTE_MAX = 500
