import { addDays } from '../../../../components/calendar/calendarDates.ts'
import { ApiProblem } from '../../services/http.ts'
import type { ApprovalInfo, ApprovalItem, ApprovalsListQuery, ApprovalsTab, ApprovalSummary, BulkItemResult } from '../types.ts'
import type { ApprovalsServices } from './index.ts'

// Made-up approvals for tests and demos. Names and clinics are invented. The mocks keep the API's rules the screen relies
// on: the tabs and filters, the first decision winning, and the same key never deciding twice. Scopes aren't imitated.

type Sample = Partial<Omit<ApprovalItem, 'crew'>> & { crew?: string }

function item(id: number, { crew = 'Aquino, Ana', ...more }: Sample = {}): ApprovalItem {
  const kind = more.kind ?? 'NewRequest'
  const status = more.status ?? 'Pending'
  const pending = status === 'Pending'
  return {
    itemKey: kind === 'NewRequest' ? `request-${id}` : `step-${id}-1`,
    kind,
    changeRequestId: kind === 'NewRequest' ? null : 500 + id,
    level: 1,
    requestId: id,
    requestNumber: `IMC-REQ-2026-${String(id).padStart(6, '0')}`,
    version: 1,
    crew: { id: 100 + id, name: crew, code: `CRW-0${100 + id}` },
    serviceType: { id: 1, name: 'PEME' },
    department: { id: 5, name: 'Crewing' },
    vesselName: 'MV Harbor Star',
    clinic: { id: 3, name: 'Harborview Clinic', appointmentDate: '2027-01-05', appointmentTime: '09:30' },
    targetDate: '2027-01-08',
    priority: 'Standard',
    status,
    escalated: false,
    submittedByName: 'Rosa Lim',
    submittedAt: '2026-12-27T02:00:00Z',
    decidedByName: pending ? null : 'Dana Cruz',
    decidedAt: pending ? null : '2026-12-28T01:30:00Z',
    time: pending ? { dueAt: '2026-12-29T02:00:00Z', minutes: 240, targetMinutes: 1440, minutesPerDay: 480, overdue: false, paused: false, percent: 83 } : null,
    allowedActions: pending ? (kind === 'NewRequest' ? ['approve', 'reject', 'escalate'] : ['open-change', 'escalate']) : [],
    ...more,
  }
}

export const sampleApprovals: readonly ApprovalItem[] = [
  item(9, { priority: 'Critical' }),
  item(8, { crew: 'Bautista, Ben', priority: 'Urgent', escalated: true }),
  item(7, { crew: 'Cruz, Carla', clinic: null }),
  item(6, { crew: 'Dizon, Dan', kind: 'Reschedule' }),
  item(5, { crew: 'Estrada, Ella', status: 'Approved' }),
  item(4, { crew: 'Flores, Finn', status: 'Rejected' }),
]

const IN_TAB: Record<ApprovalsTab, (row: ApprovalItem) => boolean> = {
  pending: (row) => row.status === 'Pending',
  approved: (row) => row.status === 'Approved',
  rejected: (row) => row.status === 'Rejected',
  escalated: (row) => row.escalated,
  all: () => true,
}

const dayOf = (at: string | null) => at?.slice(0, 10) ?? ''

function matches(row: ApprovalItem, query: ApprovalsListQuery): boolean {
  const text = query.q?.trim().toLowerCase()
  const day = dayOf(query.tab === 'approved' || query.tab === 'rejected' ? row.decidedAt : row.submittedAt)
  const priority = row.priority.toLowerCase()
  return (
    (!text || [row.requestNumber, row.crew.name, row.crew.code].some((value) => value.toLowerCase().includes(text))) &&
    (!query.department || row.department.id === query.department) &&
    (!query.serviceType || row.serviceType.id === query.serviceType) &&
    (!query.clinicId || row.clinic?.id === query.clinicId) &&
    (!query.priority || priority === query.priority || (query.priority === 'urgent-or-critical' && priority !== 'standard')) &&
    (!query.from || day >= query.from) &&
    (!query.to || day <= query.to)
  )
}

/** A request without a clinic doesn't pass in full; everything else does. */
export function sampleSummary(row: ApprovalItem): ApprovalSummary {
  const clinic = row.clinic !== null
  return {
    requestId: row.requestId,
    version: row.version,
    checks: [
      { key: 'request-information', state: 'Pass', reason: 'complete', params: {} },
      { key: 'clinic', state: clinic ? 'Pass' : 'Warning', reason: clinic ? 'clinic-ready' : 'no-clinic', params: {} },
    ],
    suggestion: clinic ? { decision: 'Approve', risk: 'Low', reasons: [] } : { decision: 'Review', risk: 'Medium', reasons: ['clinic'] },
  }
}

/** `decidedElsewhere`: requests somebody else decides before the user does. */
export function mockApprovalsServices({ decidedElsewhere = [] as readonly number[], userName = 'Mara Santos' } = {}): Pick<
  ApprovalsServices,
  'queue' | 'dashboard' | 'approval' | 'bulk'
> {
  let rows = [...sampleApprovals]
  const answers = new Map<string, BulkItemResult[]>()
  const find = (id: number) => {
    const row = rows.find((candidate) => candidate.requestId === id)
    if (!row) {
      throw new ApiProblem('not-found', 404, 'Not found.')
    }
    // A change's request was approved before the change was asked for.
    return row.kind === 'NewRequest' ? row : item(id, { status: 'Approved' })
  }
  const count = (tab: ApprovalsTab, query: ApprovalsListQuery) => rows.filter((row) => IN_TAB[tab](row) && matches(row, { ...query, tab })).length

  return {
    queue: {
      list: (query) => {
        const page = query.page ?? 1
        const pageSize = query.pageSize ?? 10
        const found = rows.filter((row) => IN_TAB[query.tab](row) && matches(row, query))
        return Promise.resolve({
          items: found.slice((page - 1) * pageSize, page * pageSize),
          counts: {
            pending: count('pending', query),
            approved: count('approved', query),
            rejected: count('rejected', query),
            escalated: count('escalated', query),
            all: count('all', query),
          },
          total: found.length,
          page,
          pageSize,
        })
      },
      filterOptions: () => Promise.resolve({ departments: [{ id: 5, name: 'Crewing' }], serviceTypes: [{ id: 1, name: 'PEME' }], clinics: [{ id: 3, name: 'Harborview Clinic' }] }),
    },
    dashboard: {
      get: () => {
        const pending = rows.filter(IN_TAB.pending)
        const changes = pending.filter((row) => row.kind !== 'NewRequest').length
        return Promise.resolve({
          pending: { count: pending.length, newRequests: pending.length - changes, changes, previous: 2 },
          approvedToday: { count: rows.filter(IN_TAB.approved).length, previous: 1 },
          escalated: { count: rows.filter(IN_TAB.escalated).length, previous: 3 },
          approvalTime: { minutes: 150, sample: 12, previousMinutes: 180, minutesPerDay: 480 },
          urgent: pending.filter((row) => row.priority !== 'Standard').length,
          teamSla: { scope: 'Team', onTrack: 9, running: 10, percent: 90 },
          calculatedAt: `${addDays('2026-12-27', 1)}T01:00:00Z`,
        })
      },
    },
    approval: {
      summary: async (id) => sampleSummary(find(id)),
      info: async (id) => sampleInfo(find(id)),
    },
    bulk: {
      decide: ({ action, items }, key) => {
        const earlier = answers.get(key)
        const results = earlier ?? items.map(({ requestId, version }): BulkItemResult => {
          const refused = (code: string, more: Partial<BulkItemResult> = {}): BulkItemResult => ({ requestId, outcome: 'Skipped', code, decidedBy: null, decidedAt: null, ...more })
          const row = rows.find((candidate) => candidate.requestId === requestId && candidate.kind === 'NewRequest')
          if (!row) return refused('not-found')
          if (decidedElsewhere.includes(requestId) || row.status !== 'Pending') {
            return refused('already-decided', { decidedBy: 'Dana Cruz', decidedAt: '2026-12-28T01:30:00Z' })
          }
          if (row.version !== version) return refused('stale-version')
          if (action === 'approve' && sampleSummary(row).suggestion.decision !== 'Approve') return refused('checklist-not-passed')
          const decidedAt = '2026-12-28T02:00:00Z'
          rows = rows.map((other) =>
            other === row
              ? { ...row, status: action === 'approve' ? 'Approved' : 'Rejected', decidedByName: userName, decidedAt, time: null, allowedActions: [], version: row.version + 1 }
              : other,
          )
          return { requestId, outcome: 'Decided', code: null, decidedBy: userName, decidedAt }
        })
        answers.set(key, results)
        const outcomes = (outcome: BulkItemResult['outcome']) => results.filter((result) => result.outcome === outcome).length
        return Promise.resolve({ results, counts: { decided: outcomes('Decided'), skipped: outcomes('Skipped'), failed: outcomes('Failed') } })
      },
    },
  }
}

export function sampleInfo(row: ApprovalItem): ApprovalInfo {
  return {
    requestId: row.requestId,
    version: row.version,
    status: row.status,
    submittedByName: row.submittedByName,
    submittedAt: row.submittedAt,
    time: row.time,
    approverRoles: ['HR Manager'],
    ownRequest: false,
    decidedByName: row.decidedByName,
    decidedAt: row.decidedAt,
    allowedActions: row.allowedActions,
  }
}
