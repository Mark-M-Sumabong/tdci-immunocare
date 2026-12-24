import { describe, expect, it, vi } from 'vitest'
import type { DetailMilestone } from '../../../types/requestDetail.ts'
import { nextStep } from '../actionText.ts'
import type { ChangeRequest, Escalation, EscalationImpact, EscalationLevel } from '../types.ts'
import { delayText, initialForm, payloadOf, personState, riskText, sameForm, validateForm, workflowItems } from './escalationForm.ts'

vi.hoisted(() => vi.stubGlobal('window', { location: { origin: 'http://localhost' }, sessionStorage: {} }))

const level = (number: number, changes: Partial<EscalationLevel> = {}): EscalationLevel => ({
  level: number,
  recipient: { label: `Role ${number}`, people: [] },
  cc: [],
  responseWorkingHours: 8,
  dueAt: '2026-12-28T09:00:00Z',
  canReceive: true,
  ...changes,
})

const escalation = (changes: Partial<Escalation> = {}): Escalation => ({
  level: 1,
  priority: 'High',
  recipient: { label: 'Team Lead', people: [] },
  cc: [],
  assignedAt: '2026-12-24T01:00:00Z',
  dueAt: '2026-12-28T01:00:00Z',
  overdue: false,
  nextLevel: 2,
  events: [{ kind: 'Opened', level: 1, at: '2026-12-24T01:00:00Z', byName: 'Ana', text: null }],
  impact: null,
  ...changes,
})

const acknowledged = { kind: 'Acknowledged', level: 1, at: '2026-12-24T02:00:00Z', byName: 'Ben', text: null } as const

const change = (status: ChangeRequest['status'], part: Escalation, finishedAt: string | null = null) =>
  ({ status, submittedAt: part.assignedAt, finishedAt, escalation: part }) as ChangeRequest

const impact = (changes: Partial<EscalationImpact> = {}): EscalationImpact => ({
  originalCompletion: '2027-01-04',
  projectedCompletion: '2027-01-06',
  delayDays: 2.5,
  delayPercent: 50,
  slaTargetWorkingDays: 5,
  risks: [],
  ...changes,
})

describe('escalation form', () => {
  it('starts at the lowest level that reaches someone', () => {
    expect(initialForm(null, [level(1), level(2)]).level).toBe(1)
    expect(initialForm(null, [level(1, { canReceive: false }), level(2)]).level).toBe(2)
    expect(initialForm(null, [level(1, { canReceive: false })]).level).toBe(1)
    expect(payloadOf(initialForm(null, []))).toBeNull()
  })

  it('takes the draft, but not a level that is gone or a priority it does not know', () => {
    const draft = { payload: { level: 2, priority: 'Critical' }, reasonCode: 'other', reasonText: 'Stuck' }
    expect(initialForm(draft, [level(1), level(2)])).toEqual({ level: 2, priority: 'Critical', reasonCode: 'other', reasonText: 'Stuck' })
    expect(initialForm({ ...draft, payload: { level: 9, priority: 'Huge' } }, [level(1)])).toMatchObject({ level: 1, priority: 'Normal' })
  })

  it('needs a level someone holds, a reason and a summary', () => {
    const empty = initialForm(null, [level(1)])
    expect(Object.keys(validateForm(empty, [level(1)]))).toEqual(['reasonCode', 'reasonText'])
    const filled = { ...empty, reasonCode: 'other', reasonText: ' Stuck ' }
    expect(validateForm(filled, [level(1)])).toEqual({})
    expect(validateForm(filled, [level(1, { canReceive: false })])).toHaveProperty('level')
    expect(validateForm({ ...filled, reasonText: '   ' }, [level(1)])).toHaveProperty('reasonText')
    expect(sameForm(filled, { ...filled, reasonText: 'Stuck' })).toBe(true)
  })
})

describe('impact', () => {
  it('says how late, on time, or not known', () => {
    expect(delayText(impact())).toBe('2.5 working days late (50% of the 5-day target)')
    expect(delayText(impact({ delayDays: 1, delayPercent: 20 }))).toBe('1 working day late (20% of the 5-day target)')
    expect(delayText(impact({ delayDays: 0, delayPercent: 0 }))).toBe('On time')
    expect(delayText(impact({ delayDays: null, delayPercent: null }))).toContain('Not known')
  })

  it('writes out risks, and never hides one it does not know', () => {
    expect(riskText({ key: 'sla-breach', params: { due: '2027-01-04', projected: '2027-01-06' } })).toContain('Jan 6, 2027')
    expect(riskText({ key: 'deployment-delay', params: { vessel: 'MV Star', joining: '2027-01-05' } })).toContain('MV Star')
    expect(riskText({ key: 'deployment-delay', params: { vessel: '', joining: '2027-01-05' } })).toContain('The deployment may be delayed')
    expect(riskText({ key: 'something-new', params: {} })).toBe('This request is at risk.')
  })
})

describe('people', () => {
  it('shows the furthest state', () => {
    const person = { name: 'Ben', notifiedAt: '2026-12-24T01:00:00Z', acknowledgedAt: null }
    expect(personState({ ...person, notifiedAt: null })).toEqual({ label: 'Not notified', tone: 'neutral', time: null })
    expect(personState(person).label).toBe('Notified')
    expect(personState({ ...person, acknowledgedAt: '2026-12-24T02:00:00Z' }).label).toBe('Acknowledged')
  })
})

describe('workflow', () => {
  const milestones: DetailMilestone[] = [
    { key: 'created', state: 'completed', actualAt: '2026-12-20T01:00:00Z', expectedOn: null },
    { key: 'approved', state: 'completed', actualAt: '2026-12-21T01:00:00Z', expectedOn: null },
    { key: 'clinic-scheduled', state: 'current', actualAt: null, expectedOn: '2026-12-29' },
  ]
  const states = (item: ChangeRequest | null) => workflowItems(milestones, item).map((step) => step.state)

  it('has one current step while it is open', () => {
    expect(states(null)).toEqual(['completed', 'upcoming', 'current', 'upcoming', 'upcoming'])
    expect(states(change('Open', escalation()))).toEqual(['completed', 'upcoming', 'current', 'upcoming', 'upcoming'])
    expect(states(change('InReview', escalation({ events: [...escalation().events, acknowledged] })))).toEqual(['completed', 'upcoming', 'completed', 'current', 'upcoming'])
  })

  it('goes back to Escalation at the next level until it is acknowledged there', () => {
    const moved = change('Open', escalation({ level: 2, events: [...escalation().events, acknowledged] }))
    expect(states(moved)).toEqual(['completed', 'upcoming', 'current', 'upcoming', 'upcoming'])
    expect(workflowItems(milestones, moved)[3].description).toBeUndefined()
  })

  it('ends resolved, or stopped when withdrawn or closed', () => {
    const at = '2026-12-24T03:00:00Z'
    expect(states(change('Resolved', escalation(), at))).toEqual(['completed', 'upcoming', 'completed', 'completed', 'completed'])
    for (const status of ['Withdrawn', 'Closed'] as const) {
      expect(states(change(status, escalation(), at)).slice(2)).toEqual(['completed', 'upcoming', 'stopped'])
    }
  })
})

describe('next action', () => {
  const next = (allowedActions: ChangeRequest['allowedActions'], part = escalation(), status: ChangeRequest['status'] = 'Open') =>
    nextStep({ kind: 'Escalation', status, approval: null, escalation: part, allowedActions })

  it('asks the recipient, tells everyone else who has it, and warns once overdue', () => {
    expect(next(['acknowledge', 'resolve'])).toMatchObject({ heading: 'Your answer is needed', tone: 'accent' })
    expect(next(['resolve'], escalation(), 'InReview').heading).toBe('Resolve this escalation')
    expect(next(['withdraw']).description).toContain('Level 1, Team Lead')
    expect(next(['withdraw'], escalation({ overdue: true })).tone).toBe('warning')
    expect(next([], escalation(), 'Resolved').heading).toBe('Escalation resolved')
  })
})
