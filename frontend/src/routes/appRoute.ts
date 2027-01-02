import { useEffect, useState } from 'react'
import type { RequestTabId } from '../features/medical-requests/types/requestDetail.ts'
import { hasLeaveGuard, requestLeave } from './leaveGuard.ts'

/**
 * Approvals' views (medical-request-actions.md): `changes` holds the changes waiting for the user (section 16),
 * `clarifications` the questions asked about new requests (Part 3), `crew-records` the updates of crew medical records
 * (crew-medical-records.md, C-9).
 */
export const APPROVAL_VIEWS = ['approvals', 'changes', 'clarifications', 'crew-records'] as const

export type ApprovalView = (typeof APPROVAL_VIEWS)[number]

/**
 * The list a request was opened from, when it isn't My Requests (medical-request-approvals.md, A6). Carried on the
 * detail address as `?from=`, so the breadcrumb and Back to List lead back to it, also after a reload. `team` is the
 * Team Requests hub (medical-request-tracking.md, T-8).
 */
export const REQUEST_ORIGINS = ['approvals', 'changes', 'clarifications', 'team'] as const

export type RequestOrigin = (typeof REQUEST_ORIGINS)[number]

/** The actions with a page of their own (medical-request-actions.md, Part 2), by their address segment. */
export const REQUEST_ACTION_PAGES = ['edit', 'reschedule', 'escalate', 'cancel'] as const

export type RequestActionPageId = (typeof REQUEST_ACTION_PAGES)[number]

/** The tabs of PEME & Certificates: which certificates to renew, where each PEME waits, the rules. */
export type PemeTab = 'certificates' | 'requests' | 'rules'

/** The tabs of one clinic (clinic-management.md, section 5.2). Overview has the clinic's own address. */
export const CLINIC_TABS = ['overview', 'schedule', 'appointments', 'prices', 'contracts'] as const

export type ClinicTab = (typeof CLINIC_TABS)[number]

/** The tracking flow's steps for one request (medical-request-tracking.md, section 4.5). */
export type TrackStep = 'tracking' | 'details' | 'actions'

/**
 * The few pages that have their own address (section 14.15). There is no router package: everything else is still
 * chosen by menu key at `/` (with `?draft=` for a draft).
 */
export type AppRoute =
  /** `/medical-requests/{id}/submitted`: a request's confirmation after submitting. */
  | { kind: 'submitted'; id: number }
  /**
   * `/medical-requests/{id}` and `/medical-requests/{id}/{tab}`: the request's detail page. `tab` is the address's
   * segment as written (null for the Overview address); the page checks it against the viewer's tabs.
   */
  | { kind: 'request'; id: number; tab: string | null; from: RequestOrigin | null }
  /** `/medical-requests/{id}/edit`, `/reschedule`, `/escalate` and `/cancel`: an action's own page. */
  | { kind: 'request-action'; id: number; action: RequestActionPageId; from: RequestOrigin | null }
  /** `/medical-requests/mine`: My Requests. */
  | { kind: 'my-requests' }
  /** `/medical-requests/approvals`: the requests waiting for the user's approval. */
  | { kind: 'approvals' }
  /** `/medical-requests/approvals/changes`: the changes and escalations waiting for the user. */
  | { kind: 'approval-changes' }
  /** `/medical-requests/approvals/clarifications`: questions about new requests, and their answers. */
  | { kind: 'clarifications' }
  /** `/medical-requests/team`: the Team Requests hub (medical-request-tracking.md). */
  | { kind: 'team-requests' }
  /** `/medical-requests/track`: Track Another Request, step 1. */
  | { kind: 'track' }
  /**
   * `/medical-requests/track/{id}`, `/track/{id}/details/{tab?}` and `/track/{id}/actions/{action?}`: its steps 2 to 4.
   * `part` is the tab or action as written; the step checks it.
   */
  | { kind: 'track-request'; id: number; step: TrackStep; part: string | null }
  /** `/crew-medical-records`: the records hub (crew-medical-records.md); `?crew=` opens a preview. */
  | { kind: 'crew-records' }
  /** `/crew-medical-records/compliance`: the Compliance Report; its query holds the filters, or `?shared=` a shared report. */
  | { kind: 'crew-compliance' }
  /** `/crew-medical-records/requests`: Record Requests (record-requests.md); `?request=` marks the one a notice is about. */
  | { kind: 'crew-requests' }
  /**
   * `/crew-medical-records/new`: the Create Medical Record wizard; its query says for whom, or which draft. `upload`:
   * with `?mode=certificates` it is the Upload Certificate dialog, for the crew member or for one to choose.
   */
  | { kind: 'crew-record-new'; draft: boolean; upload: { crewId: number | null } | null }
  /** `/crew-medical-records/updates/{id}`: a record update. `id` is null for `updates/new`, whose query says for whom. */
  | { kind: 'crew-record-update'; id: number | null }
  /** `/medical-requests/approvals/crew-records`: the record updates that wait for the user. */
  | { kind: 'crew-record-approvals' }
  /** `/crew-medical-records/{crewId}/summary/new`: what a medical summary should contain. */
  | { kind: 'crew-summary-new'; crewId: number }
  /** `/crew-medical-records/summaries/{id}`: a saved medical summary. */
  | { kind: 'crew-summary'; id: number }
  /** `/crew-medical-records/{crewId}/clearance/new`: a new deployment clearance. */
  | { kind: 'crew-clearance-new'; crewId: number }
  /** `/crew-medical-records/clearances/{id}`: a deployment clearance, from draft to revoked. */
  | { kind: 'crew-clearance'; id: number }
  /** `/crew-medical-records/verify`: checks a document's number and code; `?clearance=` is a notice's clearance. */
  | { kind: 'crew-verify'; clearanceId: number | null }
  /** `/crew-medical-records/{crewId}`: one crew member's full record; `?tab=` opens a section. */
  | { kind: 'crew-record'; crewId: number }
  /** `/workforce-readiness`: who can join, who can't, and why (workforce-readiness.md). */
  | { kind: 'workforce' }
  /** `/peme-certificates`, `/peme-certificates/peme` and `/peme-certificates/rules` (peme-certificates.md, section 5). */
  | { kind: 'peme'; tab: PemeTab }
  /** `/clinics`: the clinic directory (clinic-management.md, section 5.1); `?clinic=` opens a clinic's panel. */
  | { kind: 'clinics' }
  /** `/reports`: totals over time, never one person (reports-analytics.md). */
  | { kind: 'reports' }
  /** `/clinics/{id}` and its tabs' addresses, e.g. `/clinics/{id}/schedule`: one clinic. `?affected=true` is for the appointments that don't fit. */
  | { kind: 'clinic'; id: number; tab: ClinicTab; affected: boolean }
  /** Any other address: the menu decides the page. */
  | { kind: 'menu' }

const fromQuery = (from: RequestOrigin | null | undefined) => (from ? `?from=${from}` : '')

export const appPaths = {
  submitted: (id: number) => `/medical-requests/${id}/submitted`,
  /** The detail page; `from` when it was opened from a list other than My Requests. */
  request: (id: number, from?: RequestOrigin | null) => `/medical-requests/${id}${fromQuery(from)}`,
  /** A tab of the detail page; Overview has the request's own address. */
  requestTab: (id: number, tab: RequestTabId, from?: RequestOrigin | null) =>
    `${tab === 'overview' ? `/medical-requests/${id}` : `/medical-requests/${id}/${tab}`}${fromQuery(from)}`,
  /** An action's page (Edit, Reschedule, Escalate, Cancel). */
  requestAction: (id: number, action: RequestActionPageId, from?: RequestOrigin | null) => `/medical-requests/${id}/${action}${fromQuery(from)}`,
  myRequests: '/medical-requests/mine',
  approvals: '/medical-requests/approvals',
  approvalChanges: '/medical-requests/approvals/changes',
  clarifications: '/medical-requests/approvals/clarifications',
  teamRequests: '/medical-requests/team',
  track: '/medical-requests/track',
  /** A step of the tracking flow for one request, and the tab or action chosen in it. */
  trackRequest: (id: number, step: TrackStep = 'tracking', part?: string) =>
    `/medical-requests/track/${id}${step === 'tracking' ? '' : `/${step}${part ? `/${part}` : ''}`}`,
  crewRecords: '/crew-medical-records',
  crewCompliance: '/crew-medical-records/compliance',
  crewRequests: '/crew-medical-records/requests',
  /** The view that holds an update request, showing only its crew member, with the request marked. */
  crewRequest: (id: number, view: 'mine' | 'open' | 'closed', employeeNumber: string) =>
    `/crew-medical-records/requests?${new URLSearchParams({ ...(view === 'mine' ? {} : { view }), q: employeeNumber, request: String(id) }).toString()}`,
  /** One crew member's open requests. */
  crewRequestsOf: (employeeNumber: string) => `/crew-medical-records/requests?${new URLSearchParams({ view: 'open', q: employeeNumber }).toString()}`,
  /** The report with the filters somebody shared. */
  crewComplianceShared: (id: number) => `/crew-medical-records/compliance?shared=${id}`,
  /** The hub with a crew member's preview open. */
  crewRecordPreview: (crewId: number) => `/crew-medical-records?crew=${crewId}`,
  /** The hub showing one crew member: only their row, by Crew ID, with the preview open. */
  crewRecordInList: (crewId: number, employeeNumber: string) => `/crew-medical-records?${new URLSearchParams({ q: employeeNumber, crew: String(crewId) }).toString()}`,
  /** The wizard: a saved draft, or a new one. Without a crew member it asks for one. */
  crewRecordNew: (start: { draftId: number } | { mode?: 'create' | 'update' | 'certificates'; crewId?: number; entryId?: number | null } = {}) => {
    const params = new URLSearchParams()
    if ('draftId' in start) {
      params.set('draft', String(start.draftId))
    } else {
      if (start.mode && start.mode !== 'create') params.set('mode', start.mode)
      if (start.crewId) params.set('crew', String(start.crewId))
      if (start.entryId) params.set('entry', String(start.entryId))
    }
    return `/crew-medical-records/new${params.size > 0 ? `?${params.toString()}` : ''}`
  },
  crewRecordUpdate: (id: number) => `/crew-medical-records/updates/${id}`,
  /** A new update for a crew member; with `fromId` it starts from their rejected or withdrawn one. */
  crewRecordUpdateNew: (start: { crewId: number; fromId?: number }) =>
    `/crew-medical-records/updates/new?crew=${start.crewId}${start.fromId ? `&from=${start.fromId}` : ''}`,
  crewRecordApprovals: '/medical-requests/approvals/crew-records',
  crewSummaryNew: (crewId: number) => `/crew-medical-records/${crewId}/summary/new`,
  /** `made`: it was just generated, and this output was asked for. */
  crewSummary: (id: number, made?: 'pdf' | 'print' | 'share') => `/crew-medical-records/summaries/${id}${made ? `?made=${made}` : ''}`,
  /** `replacesId`: the issued clearance it takes the place of. */
  crewClearanceNew: (crewId: number, replacesId?: number) => `/crew-medical-records/${crewId}/clearance/new${replacesId ? `?replaces=${replacesId}` : ''}`,
  crewClearance: (id: number) => `/crew-medical-records/clearances/${id}`,
  crewVerify: (clearanceId?: number) => `/crew-medical-records/verify${clearanceId ? `?clearance=${clearanceId}` : ''}`,
  crewRecord: (crewId: number) => `/crew-medical-records/${crewId}`,
  workforce: '/workforce-readiness',
  peme: '/peme-certificates',
  pemeRequests: '/peme-certificates/peme',
  pemeRules: '/peme-certificates/rules',
  clinics: '/clinics',
  reports: '/reports',
  clinic: (id: number, tab: ClinicTab = 'overview', affected = false) => `/clinics/${id}${tab === 'overview' ? '' : `/${tab}`}${affected ? '?affected=true' : ''}`,
  home: '/',
} as const

const ID = '([1-9][0-9]{0,8})'
const SUBMITTED = new RegExp(`^/medical-requests/${ID}/submitted/?$`)
const REQUEST = new RegExp(`^/medical-requests/${ID}(?:/([a-z][a-z-]{0,39}))?/?$`)
const MY_REQUESTS = /^\/medical-requests\/mine\/?$/
const APPROVALS = /^\/medical-requests\/approvals\/?$/
const APPROVAL_CHANGES = /^\/medical-requests\/approvals\/changes\/?$/
const CLARIFICATIONS = /^\/medical-requests\/approvals\/clarifications\/?$/
const TEAM_REQUESTS = /^\/medical-requests\/team\/?$/
const TRACK = /^\/medical-requests\/track\/?$/
const TRACK_REQUEST = new RegExp(`^/medical-requests/track/${ID}(?:/(details|actions)(?:/([a-z][a-z-]{0,39}))?)?/?$`)
const CREW_RECORDS = /^\/crew-medical-records\/?$/
const CREW_COMPLIANCE = /^\/crew-medical-records\/compliance\/?$/
const CREW_REQUESTS = /^\/crew-medical-records\/requests\/?$/
const CREW_RECORD_NEW = /^\/crew-medical-records\/new\/?$/
const CREW_RECORD = new RegExp(`^/crew-medical-records/${ID}/?$`)
const CREW_SUMMARY_NEW = new RegExp(`^/crew-medical-records/${ID}/summary/new/?$`)
const CREW_SUMMARY = new RegExp(`^/crew-medical-records/summaries/${ID}/?$`)
const CREW_CLEARANCE_NEW = new RegExp(`^/crew-medical-records/${ID}/clearance/new/?$`)
const CREW_CLEARANCE = new RegExp(`^/crew-medical-records/clearances/${ID}/?$`)
const CREW_VERIFY = /^\/crew-medical-records\/verify\/?$/
const CREW_RECORD_UPDATE = new RegExp(`^/crew-medical-records/updates/(?:new|${ID})/?$`)
const CREW_RECORD_APPROVALS = /^\/medical-requests\/approvals\/crew-records\/?$/
const WORKFORCE = /^\/workforce-readiness\/?$/
const REPORTS = /^\/reports\/?$/
const CLINICS = /^\/clinics\/?$/
const CLINIC = new RegExp(`^/clinics/${ID}(?:/(schedule|appointments|prices|contracts))?/?$`)
const PEME = /^\/peme-certificates(?:\/(peme|rules))?\/?$/

/** The route of an address (its path, and `?from=` on a request's). */
export function readRoute(pathname: string = window.location.pathname, search: string = window.location.search): AppRoute {
  const submitted = SUBMITTED.exec(pathname)
  if (submitted) {
    return { kind: 'submitted', id: Number(submitted[1]) }
  }
  const request = REQUEST.exec(pathname)
  if (request) {
    const origin = new URLSearchParams(search).get('from')
    const from = REQUEST_ORIGINS.find((known) => known === origin) ?? null
    const action = REQUEST_ACTION_PAGES.find((page) => page === request[2])
    return action
      ? { kind: 'request-action', id: Number(request[1]), action, from }
      : { kind: 'request', id: Number(request[1]), tab: request[2] ?? null, from }
  }
  if (MY_REQUESTS.test(pathname)) {
    return { kind: 'my-requests' }
  }
  if (APPROVALS.test(pathname)) {
    return { kind: 'approvals' }
  }
  if (APPROVAL_CHANGES.test(pathname)) {
    return { kind: 'approval-changes' }
  }
  if (CLARIFICATIONS.test(pathname)) {
    return { kind: 'clarifications' }
  }
  if (TEAM_REQUESTS.test(pathname)) {
    return { kind: 'team-requests' }
  }
  if (TRACK.test(pathname)) {
    return { kind: 'track' }
  }
  const tracked = TRACK_REQUEST.exec(pathname)
  if (tracked) {
    return { kind: 'track-request', id: Number(tracked[1]), step: (tracked[2] as 'details' | 'actions' | undefined) ?? 'tracking', part: tracked[3] ?? null }
  }
  if (CREW_RECORDS.test(pathname)) {
    return { kind: 'crew-records' }
  }
  if (CREW_COMPLIANCE.test(pathname)) {
    return { kind: 'crew-compliance' }
  }
  if (CREW_REQUESTS.test(pathname)) {
    return { kind: 'crew-requests' }
  }
  if (CREW_RECORD_NEW.test(pathname)) {
    const query = new URLSearchParams(search)
    const [draft, crewId] = [query.has('draft'), Number(query.get('crew'))]
    const upload = !draft && query.get('mode') === 'certificates' ? { crewId: Number.isInteger(crewId) && crewId > 0 ? crewId : null } : null
    return { kind: 'crew-record-new', draft, upload }
  }
  const update = CREW_RECORD_UPDATE.exec(pathname)
  if (update) {
    return { kind: 'crew-record-update', id: update[1] ? Number(update[1]) : null }
  }
  if (CREW_RECORD_APPROVALS.test(pathname)) {
    return { kind: 'crew-record-approvals' }
  }
  const summaryFor = CREW_SUMMARY_NEW.exec(pathname)
  if (summaryFor) {
    return { kind: 'crew-summary-new', crewId: Number(summaryFor[1]) }
  }
  const summary = CREW_SUMMARY.exec(pathname)
  if (summary) {
    return { kind: 'crew-summary', id: Number(summary[1]) }
  }
  const clearanceFor = CREW_CLEARANCE_NEW.exec(pathname)
  if (clearanceFor) {
    return { kind: 'crew-clearance-new', crewId: Number(clearanceFor[1]) }
  }
  const clearance = CREW_CLEARANCE.exec(pathname)
  if (clearance) {
    return { kind: 'crew-clearance', id: Number(clearance[1]) }
  }
  if (CREW_VERIFY.test(pathname)) {
    const id = Number(new URLSearchParams(search).get('clearance'))
    return { kind: 'crew-verify', clearanceId: Number.isInteger(id) && id > 0 ? id : null }
  }
  const record = CREW_RECORD.exec(pathname)
  if (record) {
    return { kind: 'crew-record', crewId: Number(record[1]) }
  }
  if (WORKFORCE.test(pathname)) {
    return { kind: 'workforce' }
  }
  const peme = PEME.exec(pathname)
  if (peme) {
    return { kind: 'peme', tab: peme[1] === 'peme' ? 'requests' : peme[1] === 'rules' ? 'rules' : 'certificates' }
  }
  if (REPORTS.test(pathname)) {
    return { kind: 'reports' }
  }
  if (CLINICS.test(pathname)) {
    return { kind: 'clinics' }
  }
  const clinic = CLINIC.exec(pathname)
  if (clinic) {
    const tab = (clinic[2] as ClinicTab | undefined) ?? 'overview'
    return { kind: 'clinic', id: Number(clinic[1]), tab, affected: tab === 'appointments' && new URLSearchParams(search).get('affected') === 'true' }
  }
  return { kind: 'menu' }
}

/** Fired after navigate() changes the address (pushState and replaceState don't fire popstate). */
const CHANGED = 'app-route-changed'

/**
 * Opens an address in the app. `replace` swaps the current history entry instead of adding one, e.g. after a
 * submission, so Back never returns to the editable wizard. A page with unsaved changes asks first (leaveGuard.ts).
 */
export function navigate(path: string, options: { replace?: boolean } = {}): void {
  requestLeave(() => {
    if (options.replace) {
      window.history.replaceState(null, '', path)
    } else {
      window.history.pushState(null, '', path)
    }
    window.dispatchEvent(new Event(CHANGED))
  })
}

/** Calls back after navigate(), Back or Forward, for a page that reads its own query (e.g. a link to it from the bell). */
export function onAddressChange(changed: () => void): () => void {
  window.addEventListener('popstate', changed)
  window.addEventListener(CHANGED, changed)
  return () => {
    window.removeEventListener('popstate', changed)
    window.removeEventListener(CHANGED, changed)
  }
}

/** The current route, kept up to date with navigate() and the browser's Back and Forward. */
export function useAppRoute(): AppRoute {
  const [route, setRoute] = useState(readRoute)
  useEffect(() => {
    // Where the page is, to return to when Back or Forward is stopped by unsaved changes.
    let here = window.location.href
    const update = () => {
      here = window.location.href
      setRoute(readRoute())
    }
    const onPop = () => {
      if (!hasLeaveGuard()) {
        update()
        return
      }
      // The browser has already moved: put the page's address back, then ask. Going back from it is where they were going.
      window.history.pushState(null, '', here)
      requestLeave(() => window.history.back())
    }
    window.addEventListener('popstate', onPop)
    window.addEventListener(CHANGED, update)
    return () => {
      window.removeEventListener('popstate', onPop)
      window.removeEventListener(CHANGED, update)
    }
  }, [])
  return route
}
