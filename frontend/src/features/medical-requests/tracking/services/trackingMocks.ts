import { addDays } from '../../../../components/calendar/calendarDates.ts'
import { ApiProblem } from '../../services/http.ts'
import type { RequestPreview, TrackingFilters, TrackingItem } from '../types.ts'
import type { TrackingServices } from './index.ts'

// Made-up requests for tests and demos. Names and clinics are invented. The mocks keep the API's rules that the screens
// rely on: the filters, the pages, and the tiles agreeing with the lists they open. Scopes aren't imitated.

const IN_PROGRESS = ['PendingApproval', 'Approved', 'InProgress', 'ForReview']
const CLOSED = ['Rejected', 'Cancelled']

function item(id: number, name: string, status: TrackingItem['status'], completed: number, requestedOn: string, issues: string[] = []): TrackingItem {
  const crewId = 100 + (id % 4)
  return {
    id,
    requestNumber: `IMC-REQ-2026-${String(id).padStart(6, '0')}`,
    crew: { id: crewId, name, code: `CRW-00${crewId}` },
    serviceType: id % 2 === 0 ? { id: 1, name: 'PEME' } : { id: 2, name: 'Vaccination' },
    clinic: status === 'PendingApproval' ? null : { id: 3, name: 'Harborview Clinic', appointmentDate: addDays(requestedOn, 7), appointmentTime: '09:30' },
    status,
    progress: { completed, total: 6, percent: Math.round((completed / 6) * 100) },
    assignee: null,
    requestedAt: `${requestedOn}T02:00:00Z`,
    issues,
  }
}

export const sampleRequests: readonly TrackingItem[] = [
  item(8, 'Aquino, Ana', 'PendingApproval', 1, '2026-12-20', ['approval-overdue']),
  item(7, 'Bautista, Ben', 'Scheduled', 3, '2026-12-18'),
  item(6, 'Cruz, Carla', 'InProgress', 3, '2026-12-15', ['sla-at-risk']),
  item(5, 'Dizon, Dan', 'Completed', 6, '2026-12-10'),
  item(4, 'Aquino, Ana', 'Cancelled', 2, '2026-12-05'),
]

const requestedOn = (request: TrackingItem) => request.requestedAt?.slice(0, 10) ?? ''

function matching(filters: TrackingFilters): TrackingItem[] {
  const text = filters.q?.trim().toLowerCase()
  return sampleRequests.filter(
    (r) =>
      (!text || [r.requestNumber, r.crew.name, r.crew.code, r.clinic?.name, r.serviceType.name].some((value) => value?.toLowerCase().includes(text))) &&
      (!filters.serviceType || r.serviceType.id === filters.serviceType) &&
      (!filters.clinicId || r.clinic?.id === filters.clinicId) &&
      (!filters.crewId || r.crew.id === filters.crewId) &&
      (!filters.from || requestedOn(r) >= filters.from) &&
      (!filters.to || requestedOn(r) <= filters.to) &&
      (!filters.status ||
        r.status === filters.status ||
        (filters.status === 'in-progress' && IN_PROGRESS.includes(r.status)) ||
        (filters.status === 'closed' && CLOSED.includes(r.status)) ||
        (filters.status === 'with-issues' && r.issues.length > 0)),
  )
}

function preview(request: TrackingItem): Omit<RequestPreview, 'tab' | 'sections'> {
  const [family, given] = request.crew.name.split(', ')
  return {
    header: {
      id: request.id,
      requestNumber: request.requestNumber,
      status: request.status,
      crew: {
        id: request.crew.id,
        displayName: request.crew.name,
        employeeNumber: request.crew.code,
        initials: `${given[0]}${family[0]}`,
        position: 'Able Seaman',
        vesselName: null,
        employment: 'Active',
      },
      servicePurpose: { purpose: request.serviceType.name, services: [] },
      clinic: request.clinic,
    },
    restricted: null,
  }
}

export function mockTrackingServices(): TrackingServices {
  const file = async (rows: readonly TrackingItem[]) => ({
    blob: new Blob([['Request ID', ...rows.map((r) => r.requestNumber)].join('\r\n')], { type: 'text/csv' }),
    fileName: 'medical-requests-2026-12-26.csv',
  })
  return {
    requests: {
      list: async (query) => {
        const rows = matching(query)
        const page = query.page ?? 1
        const pageSize = query.pageSize ?? 10
        if (!query.groupBy) {
          return { items: rows.slice((page - 1) * pageSize, page * pageSize), groups: null, total: rows.length, page, pageSize }
        }
        const groups = new Map<number, { name: string; code: string | null; rows: TrackingItem[] }>()
        for (const row of rows) {
          const key = query.groupBy === 'crew' ? row.crew : row.clinic
          if (key?.id) {
            const group = groups.get(key.id) ?? { name: key.name ?? '', code: 'code' in key ? key.code : null, rows: [] }
            group.rows.push(row)
            groups.set(key.id, group)
          }
        }
        const all = [...groups].map(([key, group]) => ({
          key,
          name: group.name,
          code: group.code,
          total: group.rows.length,
          inProgress: group.rows.filter((r) => IN_PROGRESS.includes(r.status)).length,
          completed: group.rows.filter((r) => r.status === 'Completed').length,
          withIssues: group.rows.filter((r) => r.issues.length > 0).length,
        }))
        return { items: [], groups: all.slice((page - 1) * pageSize, page * pageSize), total: all.length, page, pageSize }
      },
      filterOptions: async () => ({
        serviceTypes: [
          { id: 1, name: 'PEME' },
          { id: 2, name: 'Vaccination' },
        ],
        clinics: [{ id: 3, name: 'Harborview Clinic' }],
      }),
    },
    dashboard: {
      get: async (scope, from, to) => {
        const count = (status?: string) => matching({ scope, from, to, status }).length
        return {
          from,
          to,
          total: { count: count(), previous: 0, changePercent: null },
          scheduled: count('Scheduled'),
          inProgress: count('in-progress'),
          completed: count('Completed'),
          closed: count('closed'),
          withIssues: count('with-issues'),
          turnaround: { averageDays: 4.5, sample: 1 },
          calculatedAt: '2026-12-26T02:00:00Z',
        }
      },
    },
    preview: {
      get: async (id, tab) => {
        const request = sampleRequests.find((r) => r.id === id)
        if (!request) {
          throw new ApiProblem('not-found', 404, 'The request was not found.')
        }
        return { ...preview(request), tab, sections: [] }
      },
    },
    exports: {
      filtered: (filters) => file(matching(filters)),
      selected: (_scope, ids) => file(sampleRequests.filter((r) => ids.includes(r.id))),
    },
  }
}
