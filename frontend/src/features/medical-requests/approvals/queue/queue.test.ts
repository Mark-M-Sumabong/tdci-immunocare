import { createElement } from 'react'
import { renderToStaticMarkup } from 'react-dom/server'
import { describe, expect, it, vi } from 'vitest'
import { ApiProblem } from '../../services/http.ts'
import type { ProcessTrackingRow } from '../../detail/tabs/processTracking/types.ts'
import { alreadyDecided } from '../../detail/detailText.ts'
import { mockApprovalsServices, sampleApprovals, sampleInfo, sampleSummary } from '../services/approvalsMocks.ts'
import type { ApprovalItem, ApprovalTimeLeft } from '../types.ts'
import { ApprovalActionBar } from './ApprovalActionBar.tsx'
import { ApprovalInsightCard } from './ApprovalInsightCard.tsx'
import { ApprovalsTable } from './ApprovalsTable.tsx'
import { BulkResultDialog } from './BulkResultDialog.tsx'
import { classifyBulkProblem } from './bulkProblems.ts'
import { barState } from './itemActions.ts'
import { hasQueueFilters, listQueryOf, NO_FILTERS, QUEUE_TILES, readQueueQuery, switchTab, tileActive, tileQuery, writeQueueQuery } from './queueQuery.ts'
import { chooseItems, NOTHING_CHOSEN } from './queueSelection.ts'
import { approvalFlow, checkDetail, durationText, resultReason, timeText, trendOf } from './queueText.ts'

// The API client reads the page's address when it loads; these tests run without a browser.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const TODAY = '2026-12-28'
const [critical, , noClinic, change, approved, rejected] = sampleApprovals

describe('the address', () => {
  it('opens Pending, urgent first, without a date limit', () => {
    const query = readQueueQuery('')
    expect(query).toMatchObject({ tab: 'pending', sort: 'priority', range: 'any', page: 1 })
    const sent = listQueryOf(query, TODAY)
    expect([sent.tab, sent.q, sent.from, sent.to]).toEqual(['pending', undefined, undefined, undefined])
    expect(writeQueueQuery(query)).toBe('')
  })

  it('reads back what it wrote', () => {
    const search = 'tab=approved&q=ana&department=5&service=1&clinic=3&priority=urgent&range=custom&from=2026-12-01&to=2026-12-09&sort=priority&page=3'
    expect(writeQueueQuery(readQueueQuery(`?${search}`))).toBe(search)
  })

  it('drops what it does not know', () => {
    const query = readQueueQuery('?tab=mine&priority=high&clinic=-1&range=custom&from=2026-12-09&to=2026-12-01&sort=due&page=0')
    expect(query).toMatchObject({ tab: 'pending', priority: '', clinicId: null, range: 'any', from: '', sort: 'due', page: 1 })
    // Due first is Pending's own order.
    expect(readQueueQuery('?tab=approved&sort=due').sort).toBe('decided')
  })

  it('keeps the filters, not the page, on another tab', () => {
    const next = switchTab({ ...readQueueQuery('?q=ana&sort=due&page=4') }, 'rejected')
    expect(next).toMatchObject({ tab: 'rejected', q: 'ana', sort: 'decided', page: 1 })
    expect(hasQueueFilters(next)).toBe(true)
    expect(hasQueueFilters(NO_FILTERS)).toBe(false)
  })

  it('counts today as one of the last 7 days', () => {
    expect(listQueryOf(readQueueQuery('?range=7d'), TODAY)).toMatchObject({ from: '2026-12-22', to: TODAY })
  })
})

describe('the tiles', () => {
  it('each marks only its own list as open', () => {
    for (const tile of QUEUE_TILES) {
      const query = tileQuery(tile, TODAY)
      expect(QUEUE_TILES.filter((other) => tileActive(other, query, TODAY))).toEqual([tile])
      // And its address opens the same list.
      expect(readQueueQuery(writeQueueQuery(query))).toEqual(query)
    }
  })

  it('says how a figure moved, or nothing without an earlier one', () => {
    expect(trendOf(5, 2, 'dayStart')).toMatchObject({ direction: 'up', text: '3 more than at the start of today' })
    expect(trendOf(150, 180, 'previousWeek', { minutesPerDay: 480 })).toMatchObject({ direction: 'down', text: '30m shorter than the 7 days before' })
    expect(trendOf(2, 2, 'dayStart')?.direction).toBe('flat')
    expect(trendOf(2, null, 'dayStart')).toBeUndefined()
  })
})

describe('the time left', () => {
  const time: ApprovalTimeLeft = { dueAt: null, minutes: 240, targetMinutes: 1440, minutesPerDay: 480, overdue: false, paused: false, percent: 50 }

  it('is written in working days and hours', () => {
    expect(timeText(time)).toBe('4h left')
    expect(timeText({ ...time, minutes: 120, overdue: true })).toBe('Overdue by 2h')
    expect(timeText({ ...time, paused: true })).toBe('Paused')
    expect(durationText(720, 480)).toBe('1d 4h')
    expect(durationText(150, 480)).toBe('2h 30m')
    expect(durationText(0, 480)).toBe('under 1m')
  })
})

describe('the action bar', () => {
  it('has each button on only when every item allows it', () => {
    expect(barState([], true)).toMatchObject({ approve: false, reject: false, escalate: false, details: false, hint: 'none' })
    expect(barState([critical], false)).toEqual({ approve: true, reject: true, clarify: false, escalate: true, details: true, change: false, hint: null })
    expect(barState([critical, noClinic], true)).toMatchObject({ approve: true, reject: true, escalate: false, details: false, hint: 'several' })
    expect(barState([critical, approved], true)).toMatchObject({ approve: false, reject: false, hint: 'notAllowed' })
  })

  it('needs bulk-approve for more than one, and never takes a change along', () => {
    expect(barState([critical, noClinic], false)).toMatchObject({ approve: false, reject: false, hint: 'bulk' })
    expect(barState([critical, change], true)).toMatchObject({ approve: false, hint: 'changes' })
    expect(barState([change], true)).toMatchObject({ approve: false, change: true, escalate: true, details: true })
  })

  it('asks for clarification about one new request at a time, one that has no open question', () => {
    const can = (items: Parameters<typeof barState>[0], canClarify = true) => barState(items, true, canClarify).clarify
    expect(can([critical])).toBe(true)
    expect(can([{ ...critical, status: 'Revised' }])).toBe(true)
    expect(can([{ ...critical, status: 'ClarificationRequested' }])).toBe(false)
    expect(can([critical, noClinic])).toBe(false)
    expect(can([change])).toBe(false)
    expect(can([critical], false)).toBe(false)
  })

  it('shows Request Clarification only to someone who may read the conversation', () => {
    const bar = (canClarify: boolean) => renderToStaticMarkup(createElement(ApprovalActionBar, { items: [critical], canBulk: true, canClarify, onDecide: () => undefined }))
    expect(bar(true)).toContain('Request Clarification')
    expect(bar(true)).not.toContain('disabled')
    expect(bar(false)).not.toContain('Request Clarification')
  })

  it('offers a decided request only its details', () => {
    const html = renderToStaticMarkup(createElement(ApprovalActionBar, { items: [approved], canBulk: false, compact: true, onDecide: () => undefined }))
    expect(html).toContain('View Full Details')
    expect(html).not.toContain('Approve Request')
    expect(html).not.toContain('Escalate')
  })
})

describe('the selection', () => {
  const many = Array.from({ length: 30 }, (_, index): ApprovalItem => ({ ...critical, itemKey: `request-${index}`, requestId: index }))

  it('stops at 25 and says so', () => {
    const { selection, full } = chooseItems(NOTHING_CHOSEN, many, true)
    expect([selection.size, full]).toEqual([25, true])
    expect(chooseItems(selection, many.slice(0, 5), false).selection.size).toBe(20)
  })
})

describe('the table', () => {
  const list = { items: [critical, change, rejected], counts: { pending: 2, approved: 0, rejected: 1, escalated: 0, all: 3 }, total: 36, page: 1, pageSize: 10 }
  const html = renderToStaticMarkup(createElement(ApprovalsTable, { list, busy: false, onPage: () => undefined, openKey: null, onOpen: () => undefined, empty: null }))

  it('shows priority, status and time left, and which change a step is', () => {
    expect(html).toContain('4h left')
    expect(html).toContain('Critical')
    expect(html).toContain('Pending Approval')
    expect(html).toContain('Dana Cruz')
    expect(html).toContain('level 1')
    expect(html).toContain('of 36 requests.')
  })
})

describe('the preview', () => {
  const step = (key: string, name: string, status: ProcessTrackingRow['status']): ProcessTrackingRow =>
    ({ kind: 'step', key, name, status, at: null, owner: null }) as unknown as ProcessTrackingRow
  const rows = [step('created', 'Request Created', 'Completed'), step('approved', 'Approved', 'InProgress')]

  it('puts the approval between creation and the later steps', () => {
    expect(approvalFlow(sampleInfo(critical), rows).map((entry) => [entry.id, entry.state])).toEqual([
      ['created', 'completed'],
      ['submitted', 'completed'],
      ['review', 'current'],
      ['decision', 'upcoming'],
      ['clinic-scheduled', 'upcoming'],
      ['medical-examination', 'upcoming'],
      ['results-clearance', 'upcoming'],
      ['fit-to-work', 'upcoming'],
    ])
    // The API sends the steps with a time only; the rest still show, by name.
    expect(approvalFlow(sampleInfo(critical), rows).every((entry) => !entry.label.includes('.'))).toBe(true)
    const scheduled = approvalFlow(sampleInfo(approved), [...rows, step('clinic-scheduled', 'Clinic Scheduling', 'Completed')])
    expect(scheduled[4]).toMatchObject({ label: 'Clinic Scheduling', state: 'completed' })
    expect(approvalFlow(sampleInfo(rejected), rows)[3]).toMatchObject({ label: 'Rejected', state: 'stopped', description: 'by Dana Cruz' })
  })

  it('writes the reasons out', () => {
    expect(checkDetail({ reason: 'incomplete', params: { missing: 'services,vessel' } })).toBe('Missing: services, vessel')
    expect(checkDetail({ reason: 'medical-ends-soon', params: { last: '2025-01-10', validUntil: '2027-01-10' } })).toContain('Jan 10, 2027')
    expect(checkDetail({ reason: 'coverage-set', params: { type: 'CompanyPaid', percent: '80' } })).toContain('80%')
    expect(checkDetail({ reason: 'duplicate-request', params: { requests: 'IMC-REQ-2026-000007', hidden: '1' } })).toBe(
      'Same crew member and purpose: IMC-REQ-2026-000007, 1 you don’t have access to',
    )
    expect(checkDetail({ reason: 'duplicate-request', params: { requests: 'A-1', hidden: '0', reason: 'The first will be cancelled.' } })).toBe(
      'Same crew member and purpose: A-1. Requester’s reason: “The first will be cancelled.”',
    )
    expect(checkDetail({ reason: 'a-newer-rule', params: {} })).toBe('Open the request to check this')
  })

  it('labels the insight as suggested, with its reasons', () => {
    const html = renderToStaticMarkup(createElement(ApprovalInsightCard, { summary: sampleSummary(noClinic) }))
    expect(html).toContain('Suggested: Review')
    expect(html).toContain('Medium risk')
    expect(html).toContain('No clinic is chosen')
    expect(html).toContain('the decision is yours')
  })
})

describe('bulk decisions', () => {
  const inputOf = (items: readonly ApprovalItem[]) => items.map(({ requestId, version }) => ({ requestId, version }))

  it('decides each on its own, skips two with a reason, and never decides one twice', async () => {
    const services = mockApprovalsServices({ decidedElsewhere: [8] })
    const items = sampleApprovals.slice(0, 3)
    const input = { action: 'approve' as const, items: inputOf(items), reason: null }
    const result = await services.bulk.decide(input, 'key-1')
    expect(result.counts).toEqual({ decided: 1, skipped: 2, failed: 0 })
    expect(result.results.map(resultReason)).toEqual([null, 'Already decided by Dana Cruz.', expect.stringContaining('checklist')])
    expect(await services.bulk.decide(input, 'key-1')).toEqual(result)
    expect((await services.queue.list({ tab: 'approved' })).total).toBe(2)

    const html = renderToStaticMarkup(createElement(BulkResultDialog, { action: 'approve', items, result, onClose: () => undefined }))
    expect(html).toContain('1 decided, 2 skipped, 0 failed')
    expect(html).toContain(items[1].requestNumber)
  })

  it('keeps the key only while there is no answer', () => {
    expect(classifyBulkProblem(new TypeError('offline'))).toMatchObject({ keepKey: true, changed: true })
    expect(classifyBulkProblem(new ApiProblem('forbidden', 403, 'No.', {  }))).toMatchObject({ keepKey: false, changed: false })
    expect(classifyBulkProblem(new ApiProblem('validation', 400, 'Check it.', { fieldErrors: { reason: ['Too long.'] } }), ['reason']).fieldErrors).toEqual({ reason: 'Too long.' })
  })
})

describe('one decision', () => {
  it('names whoever decided first', () => {
    expect(alreadyDecided({ by: 'Dana Cruz', at: '2026-12-28T01:30:00Z' })).toMatch(/^Already decided by Dana Cruz on Dec 28, 2026/)
    expect(alreadyDecided({ by: null, at: '2026-12-28T01:30:00Z' })).toContain('by someone else')
  })
})
