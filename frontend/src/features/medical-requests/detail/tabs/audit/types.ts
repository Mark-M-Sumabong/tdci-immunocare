import type { ApiSchemas } from '../../../../../api/apiTypes.ts'

// The Audit Trail tab's payloads (medical-request-detail.md, section 18), from the generated API types
// (platform-hardening.md, 2.4): a change to the API's payloads fails to compile here instead of at run time.

type Api = ApiSchemas

/** The A2 categories, in the filter's order. The server says which of them this viewer may filter by. */
export const AUDIT_CATEGORIES = [
  'Request',
  'Approval',
  'Scheduling',
  'Examination',
  'Results',
  'Documents',
  'Cost',
  'Communication',
  'Actions',
  'Access',
  'System',
] as const

export type AuditCategory = (typeof AUDIT_CATEGORIES)[number]

/** Who did it: `kind` is `User` or `System`; `roles` are the roles held at the time. */
export type Performer = Api['PerformerView']

/** A message recorded for a clinic contact or crew member (Part B): `source` is Email, Phone or InPerson. */
export type OnBehalfOf = Api['OnBehalfOfView']

/**
 * One journal row, rendered for this viewer by the server: `labelKey` and `detailKey` name texts under
 * `medicalRequests.detail.audit.events.*`, and `params` holds only display values this viewer may read (empty, with a
 * `.generic` detail key, for clinical rows without clinical access).
 */
export type AuditEvent = Api['AuditEventView']

export type AuditPage = Api['AuditPageView']

export type RequestVersion = Api['VersionView']

export type VersionsData = Api['VersionsView']

/** One line of the access log: a user's actions of one kind on one day. */
export type AccessLogGroup = Api['AccessLogGroupView']

export type AccessLogData = Api['AccessLogView']

export type IntegrityView = Api['IntegrityView']

/** The list's filters, as the API takes them; empty values are left out of the address. */
export type AuditListQuery = {
  category: string
  from: string
  to: string
  search: string
  page: number
}

/** 25 rows a page: the API's default (section 18.1). */
export const AUDIT_PAGE_SIZE = 25

/** The rail shows the first page of the access log; "Show all" pages through the rest. 10 groups a page (section 18.1). */
export const ACCESS_LOG_PAGE_SIZE = 10
