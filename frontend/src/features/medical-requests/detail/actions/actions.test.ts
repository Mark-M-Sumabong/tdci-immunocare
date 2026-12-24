import { describe, expect, it, vi } from 'vitest'
import { ApiProblem } from '../../services/http.ts'
import { ACTION_KINDS, pageOf, pageOfKind } from './actionPages.ts'
import { classifyActionProblem } from './actionProblems.ts'
import {
  currentChangeRequest,
  impactBlocks,
  impactSummary,
  impactText,
  nextStep,
  sortImpact,
  stepBadge,
  stepTime,
  subEventItem,
  subEventParent,
} from './actionText.ts'
import type { ApprovalStep, ChangeRequestStatus, ChangeRequestSummary, ImpactCheck } from './types.ts'

// The API client reads the page's address when it loads; these tests run without a browser.
// sessionStorage too: without it the sign-in store falls back to localStorage, which Node 24 (CI) doesn't have.
vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const step = (changes: Partial<ApprovalStep> = {}): ApprovalStep => ({
  level: 1,
  kind: 'Approve',
  approverKind: 'Role',
  roleCode: 'crewing-manager',
  approverLabel: 'Crewing Manager',
  status: 'Pending',
  overdue: false,
  activatedAt: '2026-12-24T01:00:00Z',
  dueAt: '2026-12-26T01:00:00Z',
  decidedAt: null,
  decidedByName: null,
  reasonCode: null,
  note: null,
  source: null,
  canDecide: false,
  ...changes,
})

const summary = (id: number, status: ChangeRequestStatus) => ({ id, status }) as ChangeRequestSummary

const approval = (active: ApprovalStep) => ({ instanceId: 5, version: 1, status: 'Pending' as const, currentLevel: active.level, steps: [active] })

describe('header buttons', () => {
  it('opens a page or a dialog; Cancel by its status (X-9, decision 13)', () => {
    for (const action of ['edit', 'reschedule', 'escalate'] as const) {
      expect(pageOf(action, 'PendingApproval')).toBe(action)
    }
    for (const action of ['approve', 'finalize', 'reopen'] as const) {
      expect(pageOf(action, 'Approved')).toBeNull()
    }
    expect(pageOf('cancel', 'PendingApproval')).toBeNull()
    for (const status of ['Approved', 'Scheduled', 'InProgress'] as const) {
      expect(pageOf('cancel', status)).toBe('cancel')
    }
    expect(ACTION_KINDS.escalate).toBe('Escalation')
    expect(pageOfKind('Cancellation')).toBe('cancel')
    expect(pageOfKind('Reopen')).toBe('cancel')
  })
})

describe('approval steps', () => {
  it('reads Overdue only while pending', () => {
    expect(stepBadge(step())).toEqual({ label: 'Pending', tone: 'info' })
    expect(stepBadge(step({ overdue: true }))).toEqual({ label: 'Overdue', tone: 'danger' })
    expect(stepBadge(step({ status: 'Approved', overdue: true }))).toEqual({ label: 'Approved', tone: 'success' })
  })

  it('shows the action time, else the due time, else a dash', () => {
    expect(stepTime(step({ status: 'Approved', decidedAt: '2026-12-25T01:00:00Z' }))).toContain('Dec 25, 2026')
    expect(stepTime(step())).toMatch(/^Due .*Dec 26, 2026/)
    expect(stepTime(step({ status: 'Waiting', dueAt: null }))).toBe('—')
  })
})

describe('currentChangeRequest', () => {
  it('prefers the open one, then the newest finished one, never a draft', () => {
    expect(currentChangeRequest([summary(4, 'Draft'), summary(3, 'Rejected'), summary(2, 'PendingApproval')])?.id).toBe(2)
    expect(currentChangeRequest([summary(4, 'Draft'), summary(3, 'Rejected'), summary(2, 'Applied')])?.id).toBe(3)
    expect(currentChangeRequest([summary(4, 'Draft')])).toBeNull()
  })

  it('skips a draft that was discarded, but not a change that was withdrawn', () => {
    const discarded = { ...summary(4, 'Withdrawn'), submittedAt: null }
    expect(currentChangeRequest([discarded, summary(3, 'Resolved')])?.id).toBe(3)
    expect(currentChangeRequest([{ ...discarded, submittedAt: '2026-12-24T01:00:00Z' }, summary(3, 'Resolved')])?.id).toBe(4)
  })
})

describe('nextStep', () => {
  it('asks the approver to decide, and tells others who it waits for', () => {
    expect(nextStep({ kind: 'Edit', status: 'PendingApproval', approval: approval(step({ canDecide: true })) }).heading).toBe('Your decision is needed')
    expect(nextStep({ kind: 'Edit', status: 'PendingApproval', approval: approval(step()) }).heading).toBe('Waiting for Crewing Manager')
    expect(nextStep({ kind: 'Reschedule', status: 'PendingApproval', approval: approval(step({ kind: 'Acknowledge', canDecide: true })) }).heading).toBe(
      'Your acknowledgement is needed',
    )
    expect(nextStep({ kind: 'Edit', status: 'Rejected', approval: null })).toMatchObject({ heading: 'Change rejected', tone: 'danger' })
  })
})

describe('the timeline sub-event', () => {
  it('names the change and where it stands', () => {
    const item = subEventItem({ id: 9, kind: 'Reschedule', status: 'PendingApproval', submittedAt: '2026-12-24T01:00:00Z' })
    expect(item).toMatchObject({ label: 'Reschedule Request (In Process)', state: 'current', sub: true })
    expect(subEventItem({ id: 9, kind: 'Edit', status: 'Withdrawn', submittedAt: null }).state).toBe('stopped')
  })

  it('sits under the milestone in progress when it was submitted', () => {
    const timeline = [
      { key: 'created', at: '2026-12-20T00:00:00Z' },
      { key: 'approved', at: '2026-12-22T00:00:00Z' },
      { key: 'clinic-scheduled', at: null },
    ] as Parameters<typeof subEventParent>[0]
    expect(subEventParent(timeline, '2026-12-21T00:00:00Z')).toBe('approved')
    expect(subEventParent(timeline, '2026-12-23T00:00:00Z')).toBe('clinic-scheduled')
    expect(subEventParent(timeline.slice(0, 2), '2026-12-23T00:00:00Z')).toBeNull()
  })
})

describe('impact check', () => {
  const checks: ImpactCheck[] = [
    { key: 'a', status: 'pass' },
    { key: 'b', status: 'warn' },
    { key: 'c', status: 'fail' },
    { key: 'd', status: 'warn' },
  ]

  it('puts problems first and keeps the order within each', () => {
    expect(sortImpact(checks).map((check) => check.key)).toEqual(['c', 'b', 'd', 'a'])
    expect(impactSummary(checks)).toBe('1 problem, 2 warnings')
    expect(impactSummary([checks[0]])).toBe('All checks passed')
  })

  it('blocks on a problem only, and never hides an unknown one', () => {
    expect(impactBlocks(checks)).toBe(true)
    expect(impactBlocks(checks.slice(0, 2))).toBe(false)
    expect(impactText(checks[2])).toBe('A check failed, so this can’t be submitted.')
  })
})

describe('classifyActionProblem', () => {
  it('keeps the key only when no answer came back', () => {
    expect(classifyActionProblem(new Error('offline'), [])).toMatchObject({ keepKey: true, changed: false })
  })

  it('explains the refusals of the approval commands', () => {
    const conflict = new ApiProblem('conflict', 409, 'Server text', { code: 'step-not-active' })
    expect(classifyActionProblem(conflict, [])).toMatchObject({ changed: true, keepKey: false })
    expect(classifyActionProblem(conflict, []).message).toContain('already been decided')
    const own = new ApiProblem('forbidden', 403, 'Generic', { code: 'own-change-request' })
    expect(classifyActionProblem(own, []).message).toContain('someone else has to decide')
  })
})

describe('reschedule checks', () => {
  it('formats the dates the server sends', () => {
    expect(impactText({ key: 'joining-date', status: 'warn', params: { joining: '2027-03-01', days: '1' } })).toBe('This is close to the joining date, Mar 1, 2027.')
  })

  it('says why a time is not available, and still says so for a reason it does not know', () => {
    const slot = (reason: string): ImpactCheck => ({ key: 'slot-available', status: 'fail', params: { reason } })
    expect(impactText(slot('full'))).toBe('The time is fully booked. Choose another one.')
    expect(impactText(slot('not-a-slot'))).toBe('The clinic has no appointments at this time.')
    expect(impactText(slot('something-new'))).toBe('The time isn’t available at the clinic.')
  })

  it('suggests escalating from the second reschedule', () => {
    expect(impactText({ key: 'reschedule-count', status: 'warn', params: { count: '1', max: '3' } })).toBe(
      'Already rescheduled 1 of 3 allowed times. Consider escalating the request instead.',
    )
  })

  it('tells an approver the time was taken', () => {
    const taken = classifyActionProblem(new ApiProblem('conflict', 409, 'Server text', { code: 'slot-taken' }), [])
    expect(taken.changed).toBe(true)
    expect(taken.message).toMatch(/Reject it/)
  })
})
