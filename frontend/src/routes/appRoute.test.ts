import { describe, expect, it } from 'vitest'
import { appPaths, readRoute, REQUEST_ACTION_PAGES } from './appRoute.ts'

describe('readRoute', () => {
  it('reads each page that has its own address', () => {
    expect(readRoute('/medical-requests/42/submitted', '')).toEqual({ kind: 'submitted', id: 42 })
    expect(readRoute('/medical-requests/42', '')).toEqual({ kind: 'request', id: 42, tab: null, from: null })
    expect(readRoute('/medical-requests/42/sla', '')).toEqual({ kind: 'request', id: 42, tab: 'sla', from: null })
    expect(readRoute('/medical-requests/mine', '')).toEqual({ kind: 'my-requests' })
    expect(readRoute('/medical-requests/approvals', '')).toEqual({ kind: 'approvals' })
    expect(readRoute('/medical-requests/approvals/changes', '')).toEqual({ kind: 'approval-changes' })
    expect(readRoute(appPaths.teamRequests, '?tab=my')).toEqual({ kind: 'team-requests' })
    expect(readRoute('/crew-medical-records', '?crew=8')).toEqual({ kind: 'crew-records' })
    expect(readRoute('/crew-medical-records/compliance', '?shared=4')).toEqual({ kind: 'crew-compliance' })
    expect(readRoute('/crew-medical-records/requests', '?request=4')).toEqual({ kind: 'crew-requests' })
    expect(readRoute(appPaths.crewRecord(8), '')).toEqual({ kind: 'crew-record', crewId: 8 })
    expect(readRoute('/crew-medical-records/new', '?draft=8')).toEqual({ kind: 'crew-record-new', draft: true, upload: null })
    expect(readRoute('/crew-medical-records/new', '?crew=8')).toEqual({ kind: 'crew-record-new', draft: false, upload: null })
    expect(readRoute('/crew-medical-records/new', '?mode=certificates&crew=8')).toMatchObject({ upload: { crewId: 8 } })
    expect(readRoute('/crew-medical-records/new', '?mode=certificates&crew=x')).toMatchObject({ upload: { crewId: null } })
    expect(readRoute('/crew-medical-records/new', '?mode=certificates&draft=8')).toMatchObject({ draft: true, upload: null })
    expect(readRoute('/crew-medical-records/newer', '')).toEqual({ kind: 'menu' })
    expect(readRoute(appPaths.track, '?by=crewId&value=CRW')).toEqual({ kind: 'track' })
    expect(readRoute(appPaths.request(7).concat('/'), '?from=team')).toMatchObject({ id: 7, from: 'team' })
  })

  it('reads the tracking flow’s steps, with the tab or action chosen in them', () => {
    const step = (path: string) => readRoute(path, '')
    expect(step(appPaths.trackRequest(7))).toEqual({ kind: 'track-request', id: 7, step: 'tracking', part: null })
    expect(step(appPaths.trackRequest(7, 'details'))).toEqual({ kind: 'track-request', id: 7, step: 'details', part: null })
    expect(step(appPaths.trackRequest(7, 'details', 'sla'))).toEqual({ kind: 'track-request', id: 7, step: 'details', part: 'sla' })
    expect(step(`${appPaths.trackRequest(7, 'actions', 'remind-crew')}/`)).toEqual({ kind: 'track-request', id: 7, step: 'actions', part: 'remind-crew' })
    for (const path of ['/medical-requests/track/0', '/medical-requests/track/abc', '/medical-requests/track/7/other']) {
      expect(step(path)).toEqual({ kind: 'menu' })
    }
  })

  it('reads the four action pages, never as a tab', () => {
    for (const action of REQUEST_ACTION_PAGES) {
      expect(readRoute(`/medical-requests/42/${action}`, '')).toEqual({ kind: 'request-action', id: 42, action, from: null })
      expect(readRoute(`/medical-requests/42/${action}/`, '?from=approvals')).toEqual({ kind: 'request-action', id: 42, action, from: 'approvals' })
    }
    expect(readRoute('/medical-requests/42/editing', '')).toMatchObject({ kind: 'request', tab: 'editing' })
  })

  it('accepts a trailing slash', () => {
    expect(readRoute('/medical-requests/42/', '')).toMatchObject({ kind: 'request', id: 42 })
    expect(readRoute('/medical-requests/mine/', '')).toEqual({ kind: 'my-requests' })
  })

  it('keeps the list the request was opened from, and only a known one', () => {
    expect(readRoute('/medical-requests/42/documents', '?from=approvals')).toMatchObject({ tab: 'documents', from: 'approvals' })
    expect(readRoute('/medical-requests/42/cancel', '?from=changes')).toMatchObject({ action: 'cancel', from: 'changes' })
    expect(readRoute('/medical-requests/42', '?from=elsewhere')).toMatchObject({ from: null })
  })

  it('leaves the page to the menu for any other address', () => {
    for (const path of ['/', '/medical-requests', '/medical-requests/0', '/medical-requests/abc', '/medical-requests/42/Bad', '/users']) {
      expect(readRoute(path, '')).toEqual({ kind: 'menu' })
    }
  })

  it('refuses ids longer than nine digits', () => {
    expect(readRoute('/medical-requests/123456789', '')).toMatchObject({ kind: 'request', id: 123456789 })
    expect(readRoute('/medical-requests/1234567890', '')).toEqual({ kind: 'menu' })
  })
})

describe('appPaths', () => {
  it('builds addresses that read back as the same route', () => {
    expect(readRoute(appPaths.submitted(7), '')).toEqual({ kind: 'submitted', id: 7 })
    expect(readRoute(appPaths.requestAction(7, 'cancel'), '')).toMatchObject({ kind: 'request-action', id: 7, action: 'cancel' })
    expect(appPaths.requestAction(7, 'edit', 'approvals')).toBe('/medical-requests/7/edit?from=approvals')
    expect(readRoute(appPaths.myRequests, '')).toEqual({ kind: 'my-requests' })
    expect(readRoute(appPaths.approvals, '')).toEqual({ kind: 'approvals' })
    expect(readRoute(appPaths.approvalChanges, '')).toEqual({ kind: 'approval-changes' })
    expect(readRoute(appPaths.clarifications, '')).toEqual({ kind: 'clarifications' })
    expect(readRoute(appPaths.crewRecordApprovals, '')).toEqual({ kind: 'crew-record-approvals' })
    expect(readRoute(appPaths.crewRecordUpdate(9), '')).toEqual({ kind: 'crew-record-update', id: 9 })
    expect(readRoute('/crew-medical-records/updates/new', '?crew=8')).toEqual({ kind: 'crew-record-update', id: null })
    expect(appPaths.crewRecordUpdateNew({ crewId: 8, fromId: 9 })).toBe('/crew-medical-records/updates/new?crew=8&from=9')
    expect(readRoute(appPaths.crewSummaryNew(8), '')).toEqual({ kind: 'crew-summary-new', crewId: 8 })
    expect(readRoute(appPaths.crewSummary(9), '')).toEqual({ kind: 'crew-summary', id: 9 })
    expect(appPaths.crewSummary(9, 'pdf')).toBe('/crew-medical-records/summaries/9?made=pdf')
    expect(readRoute(appPaths.crewClearanceNew(8), '')).toEqual({ kind: 'crew-clearance-new', crewId: 8 })
    expect(appPaths.crewClearanceNew(8, 9)).toBe('/crew-medical-records/8/clearance/new?replaces=9')
    expect(readRoute(appPaths.crewClearance(9), '')).toEqual({ kind: 'crew-clearance', id: 9 })
    expect(readRoute(appPaths.crewVerify(), '')).toEqual({ kind: 'crew-verify', clearanceId: null })
    expect(readRoute('/crew-medical-records/verify', '?clearance=9')).toEqual({ kind: 'crew-verify', clearanceId: 9 })
    expect(readRoute('/crew-medical-records/verify', '?clearance=x')).toEqual({ kind: 'crew-verify', clearanceId: null })
    // Only a request's own page remembers a list; record updates have their own address.
    expect(readRoute('/medical-requests/7', '?from=crew-records')).toMatchObject({ from: null })
    expect(readRoute(appPaths.workforce, '')).toEqual({ kind: 'workforce' })
    expect(readRoute(appPaths.reports, '?period=last-3')).toEqual({ kind: 'reports' })
    expect(readRoute(appPaths.peme, '')).toEqual({ kind: 'peme', tab: 'certificates' })
    expect(readRoute(appPaths.pemeRequests, '')).toEqual({ kind: 'peme', tab: 'requests' })
    expect(readRoute(appPaths.clinics, '?preset=active')).toEqual({ kind: 'clinics' })
    expect(readRoute(appPaths.clinic(5), '?affected=true')).toEqual({ kind: 'clinic', id: 5, tab: 'overview', affected: false })
    expect(readRoute(appPaths.clinic(5, 'schedule'), '')).toEqual({ kind: 'clinic', id: 5, tab: 'schedule', affected: false })
    expect(appPaths.clinic(5, 'appointments', true)).toBe('/clinics/5/appointments?affected=true')
    expect(readRoute('/clinics/5/appointments', '?affected=true')).toEqual({ kind: 'clinic', id: 5, tab: 'appointments', affected: true })
    expect(readRoute(appPaths.clinic(5, 'prices'), '')).toEqual({ kind: 'clinic', id: 5, tab: 'prices', affected: false })
    expect(readRoute('/clinics/5/other', '')).toEqual({ kind: 'menu' })
    expect(readRoute(appPaths.pemeRules, '')).toEqual({ kind: 'peme', tab: 'rules' })
    expect(readRoute('/medical-requests/7', '?from=clarifications')).toMatchObject({ from: 'clarifications' })

    const [path, query = ''] = appPaths.requestTab(7, 'sla', 'approvals').split('?')
    expect(readRoute(path, `?${query}`)).toEqual({ kind: 'request', id: 7, tab: 'sla', from: 'approvals' })
  })

  it('gives the Overview the request’s own address', () => {
    expect(appPaths.requestTab(7, 'overview')).toBe('/medical-requests/7')
    expect(appPaths.request(7)).toBe('/medical-requests/7')
    expect(appPaths.request(7, 'approvals')).toBe('/medical-requests/7?from=approvals')
  })
})
