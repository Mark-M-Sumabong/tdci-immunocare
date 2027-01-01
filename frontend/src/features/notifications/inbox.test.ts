import { describe, expect, it } from 'vitest'
import { appendInbox, inboxNumber, inboxPath, inboxText, markInbox, refreshInbox, type Inbox, type InboxItem } from './inbox.ts'

const item = (id: number, changes: Partial<InboxItem> = {}): InboxItem => ({
  id,
  kind: 'ApprovalRequested',
  requestId: 7,
  requestNumber: 'IMC-REQ-2026-000007',
  changeKind: 'Cancellation',
  changeStatus: 'PendingApproval',
  awaitsYou: true,
  byName: null,
  createdAt: '2026-12-24T01:00:00Z',
  read: false,
  ...changes,
})
const REQUEST_EVENTS = [
  'RequestSubmitted', 'RequestApproved', 'RequestRejected', 'RequestScheduled', 'RequestRescheduled', 'RequestCancelled', 'RequestEdited',
  'RequestResultsUpdated', 'RequestCompleted',
] as const
const inbox = (ids: number[], nextBefore: number | null, unread = ids.length): Inbox => ({ unread, items: ids.map((id) => item(id)), nextBefore })
const ids = (value: Inbox) => value.items.map((i) => i.id)

const recordUpdate = (status: 'Open' | 'Fulfilled' | 'Cancelled', forYou = true) =>
  item(1, { kind: 'RecordUpdateRequested', requestId: null, requestNumber: null, changeKind: null, changeStatus: null, awaitsYou: false, crewRecord: { crewId: 8, employeeNumber: 'CRW-00815', status, updateRequestId: 12, forYou } })

describe('a crew record notice', () => {
  it('says whether the update still needs the user, and leads to the request where it is now', () => {
    expect(inboxText(recordUpdate('Open'))).toBe('You were asked to update a medical record')
    expect(inboxText(recordUpdate('Fulfilled'))).toBe('A medical record update no longer needs you')
    expect(inboxText(recordUpdate('Cancelled'))).toBe('A medical record update no longer needs you')
    expect(inboxText(recordUpdate('Open', false))).toBe('A medical record update no longer needs you')
    expect(inboxPath(recordUpdate('Open'))).toBe('/crew-medical-records/requests?q=CRW-00815&request=12')
    expect(inboxPath(recordUpdate('Open', false))).toBe('/crew-medical-records/requests?view=open&q=CRW-00815&request=12')
    expect(inboxPath(recordUpdate('Fulfilled'))).toBe('/crew-medical-records/requests?view=closed&q=CRW-00815&request=12')
    expect(inboxPath(item(1, { requestId: null }))).toBeNull()
  })
})

it('a shared medical summary says who shared it, never about whom, and leads to it', () => {
  const shared = item(1, {
    kind: 'MedicalSummaryShared', requestId: null, requestNumber: null, changeKind: null, changeStatus: null, awaitsYou: false, byName: 'Sam Sample',
    summary: { id: 4, number: 'MSU-2026-000004', employeeNumber: 'CRW-00815' },
  })
  expect(inboxText(shared)).toBe('Sam Sample shared a medical summary with you')
  expect(inboxPath(shared)).toBe('/crew-medical-records/summaries/4')
})

it('an appointment that no longer fits its clinic leads to the request, where it can be rescheduled', () => {
  const affected = item(1, { kind: 'AppointmentAffected', changeKind: null, changeStatus: null, awaitsYou: false })
  expect(inboxText(affected)).toBe('An appointment no longer fits the clinic’s calendar or services')
  expect(inboxPath(affected)).toBe('/medical-requests/7')
  expect(inboxNumber(affected)).toBe('IMC-REQ-2026-000007')
})

describe('inboxText', () => {
  it('says whether an approval still waits for the user', () => {
    expect(inboxText(item(1))).toBe('Cancellation Request needs your decision')
    expect(inboxText(item(1, { awaitsYou: false }))).toBe('Cancellation Request no longer needs you')
  })

  it('tells the requester how it ended', () => {
    expect(inboxText(item(1, { kind: 'ApprovalDecided', changeKind: 'Edit', changeStatus: 'Applied' }))).toBe('Your Edit Request was approved and applied')
    expect(inboxText(item(1, { kind: 'ApprovalDecided', changeKind: 'Reopen', changeStatus: 'Rejected' }))).toBe('Your Reopen Request was rejected')
  })

  it('has a text for every kind and status, without a missing key', () => {
    for (const kind of ['Mention', 'ApproverNotified', 'Broadcast', 'ApprovalRequested', 'ApprovalDecided', 'EscalationRaised', 'EscalationUpdated', 'RequestAssigned', 'RequestUnassigned', 'ClarificationRequested', 'ClarificationAnswered', 'ClarificationWithdrawn', ...REQUEST_EVENTS] as const) {
      for (const changeStatus of ['PendingApproval', 'Applied', 'Rejected', 'Withdrawn', 'Open', 'InReview', 'Resolved', 'Closed', null] as const) {
        const said = inboxText(item(1, { kind, changeStatus }))
        expect(said).not.toMatch(/notifications\.|\{\{/)
      }
    }
    expect(inboxText(item(1, { kind: 'Mention', changeKind: null, changeStatus: null, byName: null }))).toBe('Someone mentioned you')
  })

  it('leads a clarification to its conversation', () => {
    const asked = item(1, { kind: 'ClarificationRequested', changeKind: null, changeStatus: null })
    expect(inboxText(asked)).toBe('A clarification was requested from you')
    expect(inboxPath(asked)).toMatch(/notes$/)
  })

  it.each(REQUEST_EVENTS)('%s says no outcome and no reason', (kind) => {
    const said = inboxText(item(1, { kind, changeKind: null, changeStatus: null }))
    expect(said).not.toMatch(/cleared|unfit|\bfit\b|restrict|correct|because|reason|positive|abnormal/i)
  })
})

describe('a notice about a record update or a clearance', () => {
  const about = (kind: InboxItem['kind'], changes: Partial<InboxItem>) => item(1, { kind, requestId: null, requestNumber: null, changeKind: null, changeStatus: null, awaitsYou: false, ...changes })
  const clearance = (status: NonNullable<InboxItem['clearance']>['status'], number: string | null = null) => ({ clearance: { id: 12, number, employeeNumber: 'CRW-00815', status } })
  const change = (status: NonNullable<InboxItem['recordChange']>['status']) => ({ recordChange: { id: 9, number: 'MRU-2026-000009', employeeNumber: 'CRW-00815', status } })

  it.each([
    ['a waiting update', about('RecordChangeSubmitted', { ...change('PendingApproval'), awaitsYou: true }), 'A crew record update needs your decision', '/crew-medical-records/updates/9', 'MRU-2026-000009'],
    ['a decided update', about('RecordChangeDecided', change('Rejected')), 'Your crew record update was rejected', '/crew-medical-records/updates/9', 'MRU-2026-000009'],
    ['a waiting clearance', about('ClearanceSubmitted', { ...clearance('PendingApproval'), awaitsYou: true }), 'A deployment clearance needs your decision', '/crew-medical-records/clearances/12', 'CRW-00815'],
    ['a clearance somebody withdrew', about('ClearanceSubmitted', clearance('Withdrawn')), 'A deployment clearance no longer needs you', '/crew-medical-records/clearances/12', 'CRW-00815'],
    ['an approved clearance', about('ClearanceDecided', clearance('Issued', 'DCL-2026-000012')), 'Your deployment clearance was approved', '/crew-medical-records/clearances/12', 'DCL-2026-000012'],
    ['an issued clearance', about('ClearanceIssued', clearance('Issued', 'DCL-2026-000012')), 'A deployment clearance was issued', '/crew-medical-records/verify?clearance=12', 'DCL-2026-000012'],
    ['an issued one that was revoked since', about('ClearanceIssued', clearance('Revoked', 'DCL-2026-000012')), 'A deployment clearance is not valid any more', '/crew-medical-records/verify?clearance=12', 'DCL-2026-000012'],
    ['a planned review', about('ComplianceReviewScheduled', { byName: 'Omar', reviewTask: { id: 3, dueOn: '2027-01-15', status: 'Open' } }), 'Omar asked you to review compliance by Jan 15, 2027', '/crew-medical-records/compliance', undefined],
    ['a closed review', about('ComplianceReviewScheduled', { reviewTask: { id: 3, dueOn: '2027-01-15', status: 'Done' } }), 'A compliance review you were asked for is closed', '/crew-medical-records/compliance', undefined],
    ['a shared report', about('ComplianceReportShared', { byName: 'Omar', complianceShareId: 4 }), 'Omar shared a compliance report with you', '/crew-medical-records/compliance?shared=4', undefined],
    ['a revoked clearance', about('ClearanceRevoked', clearance('Revoked', 'DCL-2026-000012')), 'A deployment clearance was revoked', '/crew-medical-records/verify?clearance=12', 'DCL-2026-000012'],
  ])('%s', (_, value, said, path, number) => {
    expect([inboxText(value), inboxPath(value), inboxNumber(value)]).toEqual([said, path, number])
  })
})

describe('inboxPath', () => {
  it.each([
    ['a waiting cancellation', item(1), '/medical-requests/7/cancel'],
    ['a reopening', item(1, { changeKind: 'Reopen', changeStatus: 'Applied' }), '/medical-requests/7/cancel'],
    ['an escalation', item(1, { kind: 'EscalationRaised', changeKind: 'Escalation', changeStatus: 'Open' }), '/medical-requests/7/escalate'],
    ['a rejected edit', item(1, { kind: 'ApprovalDecided', changeKind: 'Edit', changeStatus: 'Rejected' }), '/medical-requests/7/edit'],
    ['an applied reschedule', item(1, { kind: 'ApprovalDecided', changeKind: 'Reschedule', changeStatus: 'Applied' }), '/medical-requests/7'],
    ['a withdrawn cancellation', item(1, { changeStatus: 'Withdrawn' }), '/medical-requests/7'],
    ['an assignment', item(1, { kind: 'RequestAssigned', changeKind: null, changeStatus: null }), '/medical-requests/7'],
    ['a mention', item(1, { kind: 'Mention', changeKind: null, changeStatus: null }), '/medical-requests/7/notes'],
  ])('%s', (_, value, path) => {
    expect(inboxPath(value)).toBe(path)
  })

  it.each(REQUEST_EVENTS)('%s leads to the request', (kind) => {
    expect(inboxPath(item(1, { kind, changeKind: null, changeStatus: null }))).toBe('/medical-requests/7')
  })
})

describe('the loaded pages', () => {
  it('keeps older notices when the first page is read again', () => {
    const loaded = appendInbox(inbox([9, 8, 7], 7), inbox([6, 5], null))
    expect(ids(loaded)).toEqual([9, 8, 7, 6, 5])
    const again = refreshInbox(loaded, inbox([10, 9, 8], 8, 6))
    expect(ids(again)).toEqual([10, 9, 8, 7, 6, 5])
    expect([again.nextBefore, again.unread]).toEqual([null, 6])
  })

  it('takes the first page alone when nothing older was loaded, or it is the whole list', () => {
    expect(refreshInbox(null, inbox([2, 1], 1))).toEqual(inbox([2, 1], 1))
    expect(refreshInbox(inbox([3, 2], 2), inbox([4, 3, 2], 2))).toEqual(inbox([4, 3, 2], 2))
    // Too much is new to join the two without a gap.
    expect(refreshInbox(inbox([3, 2], 2), inbox([8, 7], 7))).toEqual(inbox([8, 7], 7))
    expect(ids(refreshInbox(inbox([3, 2, 1], null), inbox([3], null)))).toEqual([3])
  })

  it('marks one, or everything up to what was seen', () => {
    expect(markInbox(inbox([3, 2, 1], null), { id: 2 }, 2).items.map((i) => i.read)).toEqual([false, true, false])
    const all = markInbox(inbox([3, 2, 1], null), { upTo: 2 }, 1)
    expect([all.unread, ...all.items.map((i) => i.read)]).toEqual([1, false, true, true])
  })
})
