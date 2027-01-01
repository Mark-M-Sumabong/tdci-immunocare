import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { hasText } from '../../../i18n/i18n.ts'
import { NewRequestDialog } from './NewRequestDialog.tsx'
import { ReassignDialog } from './ReassignDialog.tsx'
import { hasFilters, isUnchanged, listParameters, readReassignForm, readRequestQuery, reassignForm, showView, writeRequestQuery } from './requestQuery.ts'
import { RequestsFilters } from './RequestsFilters.tsx'
import { RequestsTable } from './RequestsTable.tsx'
import { REQUEST_TONES, whatText } from './requestText.ts'
import { RequestTiles } from './RequestTiles.tsx'
import type { RecordRequestOptions, RecordRequestRow } from './types.ts'

// The API client reads the address when it loads.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const nothing = () => undefined
const TODAY = '2027-01-02'
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/&amp;/g, '&').replace(/\s+/g, ' ')

const request: RecordRequestRow = {
  kind: 'request', id: 4, crewId: 8, employeeNumber: 'CRW-00008', crewName: 'Aquino, Ana', crewActive: true, vesselName: 'MV Sample', reasonName: 'Certificate is expiring',
  status: 'open', overdue: true, dueOn: '2026-12-30', requestedByName: 'Carla Clerk', requestedAt: '2026-12-20T02:00:00Z', assignee: { id: 3, name: 'Omar Officer' },
  closedByName: null, closedAt: null, version: 7, canStart: true, canOpen: false, canComplete: true, canCancel: true, canReassign: true,
}
const draft: RecordRequestRow = {
  ...request, kind: 'update', id: 4, status: 'draft', overdue: false, dueOn: null, assignee: undefined, about: 'certificate', changeType: 'add', priority: 'urgent',
  canStart: false, canOpen: true, canComplete: false, canCancel: false, canReassign: false,
}
const options: RecordRequestOptions = {
  counts: { mine: 2, open: 1200, overdue: 1 }, waitingForMyApproval: 0, kinds: ['request', 'update'], reasons: [{ code: 'other', name: 'Other' }],
  assignees: [{ id: 3, name: 'Omar Officer' }], assignable: [], vessels: [{ id: 5, name: 'MV Sample' }],
}

const table = (items: RecordRequestRow[], closed = false, markedId: number | null = null) =>
  renderToStaticMarkup(
    <RequestsTable list={{ items, total: items.length, page: 1, pageSize: 20 }} busy={false} closed={closed} markedId={markedId} onPage={nothing} onAction={nothing} empty={<p>Nothing</p>} />,
  )

describe('the address', () => {
  it('keeps the view and filters, and drops what it doesn’t know', () => {
    const search = 'view=open&kind=update&reason=certificate-expiring&assignee=3&vessel=none&overdue=true&q=aquino&page=2&request=4'
    const query = readRequestQuery(search)
    expect(writeRequestQuery(query)).toBe(search)
    expect(listParameters(query)).toMatchObject({ view: 'open', kind: 'update', assignee: 3, vessel: 'none', overdue: 'true', q: 'aquino', page: 2, pageSize: 20 })
    expect(listParameters(query)).not.toHaveProperty('request')
    expect(writeRequestQuery(readRequestQuery('view=all&kind=x&reason=<b>&assignee=-1&vessel=abc&overdue=1&q=a&page=0&request=x'))).toBe('')
    expect([hasFilters(showView('closed')), hasFilters(showView('open', true))]).toEqual([false, true])
  })
})

describe('the tiles', () => {
  it('show the counts, and mark only the one whose list is shown', () => {
    const tiles = (search: string) => renderToStaticMarkup(<RequestTiles counts={options.counts} busy={false} query={readRequestQuery(search)} onShow={nothing} />)
    expect(words(tiles(''))).toContain('2 For Me')
    expect(words(tiles(''))).toContain('1,200 Open')
    const pressed = (search: string) => [...tiles(search).matchAll(/aria-pressed="(true|false)"/g)].map((match) => match[1] === 'true')
    expect(pressed('page=3')).toEqual([true, false, false])
    expect(pressed('view=open&overdue=true')).toEqual([false, false, true])
    expect(pressed('view=open&q=aquino')).toEqual([false, false, false])
  })
})

describe('the list', () => {
  it('says what each row is, and offers only what the server allows', () => {
    const said = words(table([request]))
    expect(said).toContain('Aquino, Ana CRW-00008 · MV Sample')
    expect(said).toContain('Update request Certificate is expiring Open Overdue Dec 30, 2026 Omar Officer Carla Clerk')
    expect(said).toContain('Start Update More Change Assignee or Date Mark as Done Cancel Request')
    expect(table([request])).toContain('href="/crew-medical-records/updates/new?crew=8"')

    const own = words(table([draft]))
    expect(own).toContain('Add new record Certificate not chosen yet Certificate is expiring Urgent Draft')
    expect(own).toContain('Continue')
    expect(own).not.toContain('More')
    expect(table([draft])).toContain('href="/crew-medical-records/updates/4"')
    expect(words(table([{ ...request, canStart: false, canComplete: false, canCancel: false, canReassign: false }]))).not.toMatch(/Start Update|More/)
  })

  it('marks a notice’s request, not a record update with the same id', () => {
    expect(table([request, draft], false, 4).match(/From your notice/g)).toHaveLength(1)
    expect(table([draft], false, 4)).not.toContain('From your notice')
  })

  it('doesn’t link to somebody who has left, and shows who closed it', () => {
    const left = table([{ ...request, crewActive: false, canStart: false, status: 'done', overdue: false, closedByName: 'Omar Officer', closedAt: '2027-01-01T02:00:00Z' }], true)
    expect(left).not.toContain('<a ')
    expect(words(left)).toContain('CRW-00008 · No longer with the company')
    expect(words(left)).toMatch(/Done .*2027.* Omar Officer/)
    expect(words(left)).not.toContain('Dec 30, 2026')
  })

  it('has a text for every status, and for what an update is about', () => {
    for (const status of Object.keys(REQUEST_TONES)) expect(hasText(`crewMedicalRecords.requests.status.${status}`)).toBe(true)
    expect(whatText({ ...draft, about: 'examination', changeType: 'correct', number: 'MRU-2027-000001' })).toEqual({ title: 'Correct details', about: 'Examination · MRU-2027-000001' })
    expect(whatText({ ...draft, subject: 'Medical Certificate' }).about).toBe('Medical Certificate')
  })
})

it('the filters offer no kind when there is only one, and no overdue among the closed', () => {
  const filters = (search: string, kinds: string[]) =>
    words(renderToStaticMarkup(<RequestsFilters query={readRequestQuery(search)} options={{ ...options, kinds }} onChange={nothing} onReset={nothing} />))
  expect(filters('', ['request', 'update'])).toContain('All kinds Update request Record update')
  expect(filters('', ['request'])).not.toContain('All kinds')
  expect(filters('', ['request'])).toContain('Overdue only')
  expect(filters('view=closed', ['request'])).not.toContain('Overdue only')
})

it('New Request asks who prepares the update, but only a user who can', () => {
  vi.stubGlobal('document', { activeElement: null })
  const dialog = (preparesUpdates: boolean) =>
    renderToStaticMarkup(<NewRequestDialog records={{ list: vi.fn() } as never} preparesUpdates={preparesUpdates} onClose={nothing} onChosen={nothing} />)
  expect(words(dialog(true))).toContain('Who prepares the update? Prepare it myself Ask a colleague')
  expect(dialog(true)).toMatch(/<input[^>]*checked=""[^>]*value="self"|<input[^>]*value="self"[^>]*checked=""/)
  expect(words(dialog(false))).not.toContain('Who prepares the update?')
})

describe('changing the assignee or date', () => {
  it('lets a date that has passed stay, but not be chosen', () => {
    const form = reassignForm(request)
    expect(form).toEqual({ assigneeUserId: '3', dueDate: '2026-12-30' })
    expect(isUnchanged(form, request)).toBe(true)
    expect(readReassignForm({ ...form, assigneeUserId: '5' }, request, TODAY)).toEqual({ input: { assigneeUserId: 5, dueDate: '2026-12-30', version: 7 } })
    expect(readReassignForm({ ...form, dueDate: '' }, request, TODAY)).toEqual({ input: { assigneeUserId: 3, dueDate: null, version: 7 } })
    expect(readReassignForm({ ...form, dueDate: TODAY }, request, TODAY)).toHaveProperty('input')
    expect(readReassignForm({ assigneeUserId: '', dueDate: '2027-01-01' }, request, TODAY)).toEqual({ errors: { assigneeUserId: 'missing', dueDate: 'passed' } })
  })

  it('keeps today’s assignee in the choices, and waits for a change', () => {
    vi.stubGlobal('document', { activeElement: null })
    const html = renderToStaticMarkup(
      <ReassignDialog row={request} assignable={[{ id: 5, name: 'Ana Officer' }]} today={TODAY} service={{ list: vi.fn(), options: vi.fn(), reassign: vi.fn() }} onClose={nothing} onDone={nothing} />,
    )
    expect(words(html)).toContain('Omar Officer Ana Officer')
    expect(words(html)).toContain('Nothing is changed yet.')
    expect(html).toMatch(/<button type="submit"[^>]*disabled/)
  })
})
