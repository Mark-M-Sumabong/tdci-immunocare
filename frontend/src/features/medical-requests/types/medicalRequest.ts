/**
 * The Create Medical Request API, exactly as docs/architecture/medical-request-draft.md (section 4) defines it.
 * JSON is camelCase, enums are strings, dates are "yyyy-MM-dd" and instants ISO 8601 with an offset.
 */

/** Backend: MedicalRequestKind (the "Request Type" cards). */
export type MedicalRequestKind = 'MedicalService' | 'FollowUp' | 'AdditionalTest' | 'Other'

export const MEDICAL_REQUEST_KINDS: readonly MedicalRequestKind[] = ['MedicalService', 'FollowUp', 'AdditionalTest', 'Other']

/** Backend: MedicalRequestPriority. The form starts on Standard. */
export type MedicalRequestPriority = 'Standard' | 'Urgent' | 'Critical'

export const MEDICAL_REQUEST_PRIORITIES: readonly MedicalRequestPriority[] = ['Standard', 'Urgent', 'Critical']

/** Backend: MedicalRequestStage. Only Draft is created by this wizard so far. */
export type MedicalRequestStatus = 'Draft' | 'Requested' | 'Scheduled' | 'InProgress' | 'ForReview' | 'Completed'

/** Backend: DeploymentStatus. The deployment lookup returns Planned and Onboard only. */
export type DeploymentStatus = 'Planned' | 'Onboard' | 'Completed' | 'Cancelled'

/** A date as the API sends it: "2026-12-20". */
export type IsoDate = string

/** GET /api/medical-requests/lookups/crew: one crew member. */
export type CrewOption = {
  id: number
  employeeNumber: string
  familyName: string
  givenName: string
  position: string
  /** "Santos, Jhiron (Crew ID: CRW-01458)". */
  displayName: string
}

/** GET /api/medical-requests/lookups/crew: one page. `hasMore` replaces a total count. */
export type CrewPage = {
  items: CrewOption[]
  page: number
  pageSize: number
  hasMore: boolean
}

/** GET .../lookups/purposes and .../lookups/requesting-units. */
export type LookupOption = {
  id: number
  code: string
  name: string
}

/** GET .../lookups/deployments?crewMemberId=. */
export type DeploymentOption = {
  id: number
  vesselName: string
  position: string
  joiningDate: IsoDate
  status: DeploymentStatus
  /** English fallback, e.g. "MV Ocean Star / Joining – Mar 15, 2026"; the screen formats its own. */
  label: string
}

/** GET .../recommendations: one line of the AI Assist panel. `text` is the English fallback for `code`. */
export type RecommendationItem = {
  code: string
  text: string
}

/** GET .../recommendations?crewMemberId=&purposeId= (TODO(recommendations): fixed rules for now). */
export type Recommendation = {
  basis: string
  /** Empty when there are no rules for the purpose (the panel's empty state). */
  items: RecommendationItem[]
  /** False until Step 2 exists: "View Recommended Package" stays disabled. */
  packageAvailable: boolean
}

/** POST .../drafts body; PUT .../drafts/{id} adds `version`. */
export type DraftInput = {
  requestType: MedicalRequestKind | null
  requestTypeOtherText: string | null
  crewMemberId: number | null
  purposeId: number | null
  deploymentId: number | null
  priority: MedicalRequestPriority | null
  requestingUnitId: number | null
  targetCompletionDate: IsoDate | null
  remarks: string | null
}

/** 201 from POST and 200 from PUT .../drafts. */
export type DraftSaved = {
  id: number
  requestNumber: string
  status: MedicalRequestStatus
  /** The concurrency token: send it back with the next PUT. */
  version: number
}

export type NamedReference = { id: number; name: string }

/** GET .../drafts/{id}: the stored values plus the labels the Request Summary panel shows. */
export type DraftView = DraftSaved & {
  requestType: MedicalRequestKind
  requestTypeOtherText: string | null
  crewMember: { id: number; displayName: string }
  purpose: NamedReference
  deployment: { id: number; vesselName: string; joiningDate: IsoDate; status: DeploymentStatus; label: string } | null
  priority: MedicalRequestPriority
  requestingUnit: NamedReference
  targetCompletionDate: IsoDate
  remarks: string | null
  createdAt: string
  modifiedAt: string | null
}

/**
 * Field keys of 400 errors (section 5): the JSON names of DraftInput, `version`, and the crew search parameters.
 * The Step 1 form puts each server error on the field with the same key.
 */
export const FieldKey = {
  RequestType: 'requestType',
  RequestTypeOtherText: 'requestTypeOtherText',
  CrewMemberId: 'crewMemberId',
  PurposeId: 'purposeId',
  DeploymentId: 'deploymentId',
  Priority: 'priority',
  RequestingUnitId: 'requestingUnitId',
  TargetCompletionDate: 'targetCompletionDate',
  Remarks: 'remarks',
  Version: 'version',
  Search: 'search',
  Page: 'page',
  PageSize: 'pageSize',
} as const

export type FieldKeyName = (typeof FieldKey)[keyof typeof FieldKey]

/** Field errors as the API returns them: key → messages. */
export type FieldErrors = Partial<Record<string, string[]>>

/** Limits shared with the backend (MedicalRequest.cs, CrewSearch). */
export const Limits = {
  RequestTypeOtherText: 200,
  Remarks: 500,
  CrewSearchText: 100,
  CrewPageSize: 20,
} as const

/** The `code` of a 409 problem (section 4.6). */
export type ConflictCode = 'stale-version' | 'not-a-draft'
