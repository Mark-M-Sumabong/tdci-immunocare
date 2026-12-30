/**
 * The Create Medical Request API, exactly as docs/architecture/medical-request-draft.md defines it (section 4 for
 * Step 1, section 11.5 for Step 2, section 12.9 for Step 3, section 13.10 for Step 4).
 * JSON is camelCase, enums are strings, dates are "yyyy-MM-dd" and instants ISO 8601 with an offset.
 */

/** Backend: MedicalRequestKind (the "Request Type" cards). */
export type MedicalRequestKind = 'MedicalService' | 'FollowUp' | 'AdditionalTest' | 'Other'

export const MEDICAL_REQUEST_KINDS: readonly MedicalRequestKind[] = ['MedicalService', 'FollowUp', 'AdditionalTest', 'Other']

/** Backend: MedicalRequestPriority. The form starts on Standard. */
export type MedicalRequestPriority = 'Standard' | 'Urgent' | 'Critical'

export const MEDICAL_REQUEST_PRIORITIES: readonly MedicalRequestPriority[] = ['Standard', 'Urgent', 'Critical']

/**
 * Backend: MedicalRequestStage. The wizard creates Draft; submitting makes it PendingApproval (medical-request-detail.md,
 * decision 1). Approved, Rejected and Cancelled come from the approval workflow (later).
 */
export type MedicalRequestStatus =
  | 'Draft'
  | 'PendingApproval'
  | 'Approved'
  | 'Rejected'
  | 'Scheduled'
  | 'InProgress'
  | 'ForReview'
  | 'Completed'
  | 'Cancelled'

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
  /** POST only: the medical record this request renews (Request Renewal). */
  renewsRecordId?: number | null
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
  /** `employeeNumber` was added for Step 4 (section 13.10). */
  crewMember: { id: number; displayName: string; employeeNumber: string | null }
  purpose: NamedReference
  deployment: { id: number; vesselName: string; joiningDate: IsoDate; status: DeploymentStatus; label: string } | null
  priority: MedicalRequestPriority
  requestingUnit: NamedReference
  targetCompletionDate: IsoDate
  remarks: string | null
  createdAt: string
  modifiedAt: string | null
  /** The cancelled request it was copied from by a reopening. */
  reopenedFromNumber: string | null
  // Step 2 (section 11.5).
  services: SelectedService[]
  otherServiceText: string | null
  package: NamedReference | null
  coverageType: CoverageType | null
  companySharePercent: number | null
  /** Set by the server: the coverage differs from the client's policy default. */
  coverageOverriddenFromPolicy: boolean
  /** Step 2 passes the advance rules: a reopened draft marks Step 2 as done. */
  serviceCoverageComplete: boolean
  // Step 3 (section 12.9). The clinic's name shows even if it was deactivated since.
  clinic: ClinicReference | null
  appointmentDate: IsoDate | null
  /** "HH:mm" on the clinic's clock. */
  appointmentStartTime: string | null
  appointmentTimeZoneId: string | null
  scheduleWarningsAcknowledged: boolean
  /** The saved schedule's warnings, worked out when the draft is read. */
  scheduleWarnings: ScheduleWarning[]
  /** Step 3 passes the advance rules except slot capacity: a reopened draft marks Step 3 as reached. */
  clinicScheduleComplete: boolean
  // Step 4 (section 13.10).
  attachments: AttachmentView[]
  requiredDocuments: RequiredDocuments
  /** Every readiness rule passes: a reopened draft marks Step 4 as done. */
  reviewAttachComplete: boolean
}

/** Backend: CoverageType (the "Coverage & Entitlement" cards). */
export type CoverageType = 'CompanyCovered' | 'PartiallyCovered' | 'SelfPay'

export const COVERAGE_TYPES: readonly CoverageType[] = ['CompanyCovered', 'PartiallyCovered', 'SelfPay']

/** A selected service as GET .../drafts/{id} shows it. */
export type SelectedService = { serviceTypeId: number; code: string; name: string }

/** GET .../lookups/service-types: one card of "Select Medical Service(s)". */
export type ServiceTypeOption = {
  id: number
  /** Equals the code of the purpose it is preselected for (PEME → PEME). */
  code: string
  name: string
  description: string | null
  /** "Other Medical": selecting it asks for a description. */
  requiresOtherText: boolean
}

/** GET .../lookups/packages?serviceTypeIds=&purposeId=: one valid package. */
export type PackageOption = {
  id: number
  code: string
  name: string
  /** The services the package covers; all of them must be selected. */
  serviceTypeIds: number[]
}

/** One line of "Package Inclusions"; `conditional` is "if required". */
export type PackageInclusion = { name: string; conditional: boolean }

/** GET .../lookups/packages/{id}. */
export type PackageDetails = PackageOption & {
  description: string | null
  purposeId: number | null
  inclusions: PackageInclusion[]
}

/** GET .../coverage-default?crewMemberId=&purposeId=: every field null when no policy applies. */
export type CoverageDefault = {
  coverageType: CoverageType | null
  companySharePercent: number | null
  source: 'purpose' | 'client' | null
}

/** GET .../recommendations/package (TODO(recommendations): fixed rules). `package` null is the panel's empty state. */
export type PackageRecommendation = {
  package: NamedReference | null
  /** The services "Apply recommendation" selects. */
  serviceTypeIds: number[]
  explanation: string | null
  highlights: RecommendationItem[]
}

/** `draft` (Save as Draft: may be incomplete) or `advance` (Next: must be complete). */
export type ServiceCoverageMode = 'draft' | 'advance'

/** PUT .../drafts/{id}/service-coverage body, without `version` and `mode`. */
export type ServiceCoverageInput = {
  serviceTypeIds: number[]
  otherServiceText: string | null
  packageId: number | null
  coverageType: CoverageType | null
  companySharePercent: number | null
}

/**
 * Field keys of 400 errors (sections 5 and 11.6): the JSON names of DraftInput and ServiceCoverageInput, `version`,
 * `mode`, and the crew search parameters. The form puts each server error on the field with the same key.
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
  // Step 2 (section 11.6).
  Mode: 'mode',
  ServiceTypeIds: 'serviceTypeIds',
  OtherServiceText: 'otherServiceText',
  PackageId: 'packageId',
  CoverageType: 'coverageType',
  CompanySharePercent: 'companySharePercent',
  Search: 'search',
  Page: 'page',
  PageSize: 'pageSize',
  // Step 3 (section 12.10).
  ClinicId: 'clinicId',
  AppointmentDate: 'appointmentDate',
  AppointmentStartTime: 'appointmentStartTime',
  ScheduleWarningsAcknowledged: 'scheduleWarningsAcknowledged',
  // Step 4 (section 13.10).
  File: 'file',
  DocumentTypeId: 'documentTypeId',
  Readiness: 'readiness',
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
  OtherServiceText: 200,
  MinCompanySharePercent: 1,
  MaxCompanySharePercent: 99,
} as const

/** Step 4's upload limits, as the API checks them (section 13.3). */
export const AttachmentLimits = {
  MaxFileBytes: 10 * 1024 * 1024,
  MaxFiles: 10,
  /** The file picker's filter; the API decides by the file's content, not its name. */
  Accept: '.pdf,.jpg,.jpeg,.png,application/pdf,image/jpeg,image/png',
} as const

/** The `code` of a 409 problem (section 4.6). */
export type ConflictCode = 'stale-version' | 'not-a-draft' | 'slot-taken' | 'duplicate-request'

/** The other open requests for the crew member and purpose, on a 409 duplicate-request (section 14.24). */
export type OpenRequests = {
  requests: {
    id: number
    requestNumber: string
    status: MedicalRequestStatus
    clinicName: string | null
    appointmentDate: string | null
    appointmentStartTime: string | null
  }[]
  /** How many more the user may not open. */
  hidden: number
}

// Step 3: Clinic & Schedule (section 12.9).

/** A clinic as the draft and the Request Summary show it. */
export type ClinicReference = { id: number; name: string; city: string }

/** An accreditation tag, e.g. DOH or MARINA. */
export type ClinicTag = { code: string; name: string }

/** A service type a clinic offers. */
export type ClinicServiceView = { id: number; code: string; name: string }

/**
 * GET .../lookups/clinics: one card. No rating, reviews or photo: there is no data for them (TODO(clinic-metrics),
 * TODO(clinic-media), section 12.6).
 */
export type ClinicOption = ClinicReference & {
  accredited: boolean
  accreditations: ClinicTag[]
  serviceTypes: ClinicServiceView[]
}

/** GET .../lookups/clinics?search=&city=&accreditation=&serviceTypeIds=&packageId=&page=&pageSize= */
export type ClinicPage = {
  items: ClinicOption[]
  page: number
  pageSize: number
  hasMore: boolean
  /** The cities and accreditations of every clinic that offers the services, for the filters. */
  filters: { cities: string[]; accreditations: ClinicTag[] }
}

/** The clinic list's query. */
export type ClinicQuery = {
  search: string
  city: string | null
  accreditation: string | null
  serviceTypeIds: readonly number[]
  packageId: number | null
  page: number
}

/** One opening interval: dayOfWeek 0 = Sunday … 6 = Saturday; times "HH:mm" on the clinic's clock. */
export type OpeningHours = { dayOfWeek: number; opensAt: string; closesAt: string }

/** GET .../lookups/clinics/{id}. */
export type ClinicDetails = ClinicReference & {
  address: string | null
  phone: string | null
  email: string | null
  accredited: boolean
  active: boolean
  timeZoneId: string
  slotLengthMinutes: number
  accreditations: ClinicTag[]
  serviceTypes: ClinicServiceView[]
  hours: OpeningHours[]
}

export type DayStatus = 'available' | 'full' | 'closed' | 'past' | 'unavailable'

/** GET .../lookups/clinics/{id}/availability?month=&draftId=: every day of the month. */
export type MonthAvailability = { month: string; days: { date: IsoDate; status: DayStatus }[] }

export type SlotStatus = 'available' | 'full' | 'past'

/** GET .../lookups/clinics/{id}/slots?date=&draftId=: empty when the clinic is closed that day. */
export type DaySlots = { date: IsoDate; slots: { startTime: string; status: SlotStatus }[] }

export type ScheduleWarningCode = 'turnaround-after-target' | 'close-to-joining'

/** A concern about the chosen schedule; Next needs it acknowledged (section 12.7). */
export type ScheduleWarning = {
  code: ScheduleWarningCode
  /** English text from the API with the figures filled in. */
  message: string
  /** The projected completion date, or the joining date. */
  date: IsoDate
}

/** PUT .../drafts/{id}/clinic-schedule body, without `version` and `mode`. */
export type ClinicScheduleInput = {
  clinicId: number | null
  appointmentDate: IsoDate | null
  appointmentStartTime: string | null
  scheduleWarningsAcknowledged: boolean
}

/** 200 from PUT .../drafts/{id}/clinic-schedule: the saved draft and the schedule's warnings. */
export type ClinicScheduleSaved = DraftSaved & { warnings: ScheduleWarning[] }

/** One line of the AI Assist – Schedule Optimization checklist. */
export type ScheduleCheck = { code: 'shortest-wait' | 'accredited-for-services' | 'within-target'; ok: boolean; text: string }

/** GET .../recommendations/schedule?draftId= (TODO(recommendations): fixed rules). */
export type ScheduleRecommendation = {
  optimal: boolean
  /** Empty while the draft has no schedule. */
  checks: ScheduleCheck[]
  /** The earliest suitable slot; null when the schedule is optimal or nothing qualifies. */
  suggestion: { clinic: ClinicReference; date: IsoDate; startTime: string; explanation: string } | null
}

// Step 4: Review & Attach (section 13.10).

/** GET .../lookups/document-types: one active document type. */
export type DocumentTypeOption = { id: number; code: string; name: string }

/** The code of the "Other" document type: new files fall back to it when nothing required is missing. */
export const OTHER_DOCUMENT_TYPE = 'OTHER'

/** The types the API detects (by the file's content, never its name). */
export type AttachmentContentType = 'application/pdf' | 'image/jpeg' | 'image/png'

/** An attachment as GET .../drafts/{id}/attachments lists it: never a storage key or a URL. */
export type AttachmentView = {
  id: number
  /** Cleaned by the API, with the detected type's extension. */
  fileName: string
  contentType: AttachmentContentType
  sizeBytes: number
  documentType: DocumentTypeOption
  includeInRequest: boolean
  /** ISO 8601 instant. */
  uploadedAt: string
  /** This attachment's own concurrency token (not the request's): send it back with PATCH. */
  version: number
}

/** PATCH .../drafts/{id}/attachments/{attachmentId} body, without `version`; a field left out is unchanged. */
export type AttachmentChange = { documentTypeId?: number; includeInRequest?: boolean }

/** GET .../drafts/{id}/required-documents: the package's required types and whether an included file of each exists. */
export type RequiredDocuments = {
  required: { documentType: DocumentTypeOption; attached: boolean }[]
  missing: DocumentTypeOption[]
  attachedCount: number
  requiredCount: number
}

/** `disposition` of GET .../attachments/{attachmentId}/content: shown in the browser, or downloaded. */
export type ContentDisposition = 'inline' | 'attachment'

/** The keys of the readiness rules (section 13.9). */
export type ReadinessRuleKey =
  | 'request-details'
  | 'service-coverage'
  | 'clinic-schedule'
  | 'clinic-active'
  | 'slot-available'
  | 'required-documents'
  | 'company-requirements'
  | 'remarks-length'

/** Where a rule is fixed: the draft part of a wizard step. */
export type ReadinessStep = 'requestDetails' | 'serviceCoverage' | 'clinicSchedule' | 'reviewAttach'

/** One rule of GET .../drafts/{id}/readiness. `message` is English, from the API; null when the rule passed. */
export type ReadinessRule = {
  key: ReadinessRuleKey
  step: ReadinessStep
  passed: boolean
  message: string | null
  /** Required documents only. */
  attached?: number
  required?: number
  /** Required documents only: the codes of the missing types. */
  missing?: string[]
}

/** GET .../drafts/{id}/readiness: ready only when every rule passed. Worked out fresh on every call. */
export type Readiness = { ready: boolean; rules: ReadinessRule[] }

/** 200 from PUT .../drafts/{id}/review: the saved draft and its readiness now. */
export type ReviewSaved = DraftSaved & { readiness: Readiness }

// ---- Step 5: Submit Request & Confirmation (section 14.12) ----

/** A 409 not-a-draft for the caller's own submitted request carries it, so the wizard can open its submitted page. */
export type SubmittedRequestRef = { id: number; status: MedicalRequestStatus }

/** One rule as it stood at submission: keys and outcomes only, no messages (section 14.9). */
export type ReadinessSnapshotRule = {
  key: ReadinessRuleKey
  step: ReadinessStep
  passed: boolean
  attached?: number | null
  required?: number | null
}

/** The readiness taken at submission and stored with the request; never worked out again. */
export type ReadinessSnapshot = { schemaVersion: number; evaluatedAt: string; ready: boolean; rules: ReadinessSnapshotRule[] }

/** 200 from POST .../drafts/{id}/submit (and its replay). */
export type SubmissionResult = {
  id: number
  /** The final IMC-REQ number. */
  requestNumber: string
  /** The draft's MR number. */
  draftNumber: string
  status: MedicalRequestStatus
  submittedAt: string
  version: number
  readiness: ReadinessSnapshot | null
}

/** The six workflow milestones, shared with the request detail page (backend: RequestMilestones). */
export type MilestoneKey = 'created' | 'approved' | 'clinic-scheduled' | 'medical-examination' | 'results-clearance' | 'fit-to-work'

export type MilestoneState = 'completed' | 'current' | 'upcoming'

export type WhatsNextKey = 'approval' | 'clinic-schedule-confirmation' | 'results-and-evaluation' | 'fit-to-work-clearance'

/** GET .../{id}/confirmation: the submitted page's data (section 14.12). Texts for the keys are the browser's. */
export type SubmissionConfirmation = {
  id: number
  requestNumber: string
  draftNumber: string
  status: MedicalRequestStatus
  submittedAt: string | null
  crewMember: { id: number; displayName: string; employeeNumber: string | null }
  purpose: NamedReference
  services: NamedReference[]
  package: NamedReference | null
  clinic: ClinicReference | null
  /** `startTime` is "HH:mm" on the clinic's clock. */
  appointment: { date: IsoDate; startTime: string; timeZoneId: string } | null
  coverage: { type: CoverageType; companySharePercent: number | null } | null
  timeline: { key: MilestoneKey; state: MilestoneState; at: string | null }[]
  readiness: ReadinessSnapshot | null
  whatsNext: WhatsNextKey[]
}
