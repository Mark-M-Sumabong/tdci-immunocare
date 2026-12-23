import { AUDIT_PAGE_SIZE, ACCESS_LOG_PAGE_SIZE, type AccessLogData, type AuditEvent, type IntegrityView, type VersionsData } from '../types.ts'
import type { AuditServices } from './index.ts'

// Made-up data for one request that went through the whole lifecycle, as the API answers a viewer with clinical
// access, ViewCost and ViewAccessLog. Names, clinics and amounts are invented.

const coordinator = { kind: 'User', name: 'Ana Reyes', roles: ['Crewing Coordinator'] }
const approver = { kind: 'User', name: 'Miguel Santos', roles: ['Fleet Medical Officer'] }
const clinicStaff = { kind: 'User', name: 'Liza Cruz', roles: ['Clinic Coordinator'] }
const system = { kind: 'System', name: null, roles: [] }

let nextId = 5000

function event(
  occurredAt: string,
  category: string,
  actionCode: string,
  params: Record<string, string>,
  performedBy: AuditEvent['performedBy'],
  options: { generic?: boolean; channel?: string } = {},
): AuditEvent {
  nextId += 1
  return {
    id: nextId,
    occurredAt,
    category,
    actionCode,
    labelKey: actionCode,
    detailKey: options.generic ? `${actionCode}.generic` : actionCode,
    params: options.generic ? {} : params,
    performedBy,
    channel: options.channel ?? (performedBy.kind === 'System' ? 'System' : 'WebPortal'),
    onBehalfOf: null,
    backfilled: false,
  }
}

/** Oldest first; the service answers newest first, as the API does. */
export const sampleEvents: AuditEvent[] = [
  event('2026-12-01T01:10:00Z', 'Request', 'request.submitted', { number: 'MR-2026-0142' }, coordinator),
  event('2026-12-01T01:10:02Z', 'Cost', 'cost.estimated', { reason: 'Submitted', amount: '8200.00', currency: 'PHP' }, system),
  event('2026-12-01T01:12:00Z', 'Documents', 'document.uploaded', { documentType: 'Seafarer’s Passport', stage: 'request-creation' }, coordinator),
  event('2026-12-01T03:40:00Z', 'Request', 'request.edited', { fields: 'priority,remarks' }, coordinator),
  event('2026-12-02T02:05:00Z', 'Documents', 'document.verified', { documentType: 'Seafarer’s Passport' }, approver),
  event('2026-12-02T02:20:00Z', 'Approval', 'approval.approved', {}, approver),
  event('2026-12-02T02:20:01Z', 'Cost', 'cost.estimated', { reason: 'Approved', amount: '8200.00', currency: 'PHP' }, system),
  event('2026-12-03T06:00:00Z', 'Scheduling', 'schedule.confirmed', { clinic: 'Harbour Medical Clinic', date: '2026-12-07', time: '08:30' }, clinicStaff),
  event(
    '2026-12-05T04:15:00Z',
    'Scheduling',
    'schedule.rescheduled',
    { fromClinic: 'Harbour Medical Clinic', fromDate: '2026-12-07', toClinic: 'Bayview Diagnostics', toDate: '2026-12-08', toTime: '09:00', reason: 'Clinic unavailable' },
    clinicStaff,
  ),
  event('2026-12-08T01:02:00Z', 'Examination', 'examination.checked-in', { clinic: 'Bayview Diagnostics' }, clinicStaff),
  event('2026-12-08T05:30:00Z', 'Examination', 'examination.progress', { changed: '6', waived: '1', waiveReasons: 'Not applicable to rank' }, clinicStaff),
  event('2026-12-09T03:14:00Z', 'Results', 'results.recorded', { clearance: 'Cleared' }, clinicStaff),
  event('2026-12-09T03:20:00Z', 'Documents', 'document.uploaded', { documentType: 'Fit-to-Work Certificate', stage: 'results-clearance' }, clinicStaff),
  event('2026-12-09T07:45:00Z', 'Request', 'request.finalized', { clearance: 'Cleared' }, approver),
  event('2026-12-10T02:00:00Z', 'Access', 'access.audit-viewed', {}, approver),
]

export const sampleVersions: VersionsData = {
  items: [
    { version: '1.3', changeKey: 'rescheduled', fields: ['clinic', 'appointment'], by: clinicStaff, at: '2026-12-05T04:15:00Z', backfilled: false },
    { version: '1.2', changeKey: 'schedule-confirmed', fields: ['appointment'], by: clinicStaff, at: '2026-12-03T06:00:00Z', backfilled: false },
    { version: '1.1', changeKey: 'edited', fields: ['priority', 'remarks'], by: coordinator, at: '2026-12-01T03:40:00Z', backfilled: false },
    { version: '1.0', changeKey: 'submitted', fields: [], by: coordinator, at: '2026-12-01T01:10:00Z', backfilled: false },
  ],
}

export const sampleAccessLog: AccessLogData = {
  items: [
    { date: '2026-12-10', user: approver, action: 'View', count: 2, lastAt: '2026-12-10T02:00:00Z' },
    { date: '2026-12-09', user: clinicStaff, action: 'Update', count: 2, lastAt: '2026-12-09T03:20:00Z' },
    { date: '2026-12-09', user: approver, action: 'Update', count: 1, lastAt: '2026-12-09T07:45:00Z' },
    { date: '2026-12-08', user: clinicStaff, action: 'Update', count: 2, lastAt: '2026-12-08T05:30:00Z' },
    { date: '2026-12-02', user: approver, action: 'Approve', count: 2, lastAt: '2026-12-02T02:20:00Z' },
    { date: '2026-12-01', user: coordinator, action: 'Create', count: 2, lastAt: '2026-12-01T01:12:00Z' },
  ],
  page: 1,
  total: 6,
  recordedFrom: '2026-12-01',
}

export const sampleIntegrity: IntegrityView = {
  enabled: true,
  latest: { outcome: 'Verified', checkedAt: '2026-12-10T01:00:00Z', recordsChecked: 18342, headSeq: 18342, failedSeq: null, failureKind: null },
  newerRecords: 12,
}

const CATEGORIES = ['Request', 'Approval', 'Scheduling', 'Examination', 'Results', 'Documents', 'Cost', 'Access', 'System']

/** The sample through the same filters as the API: category, a date range on the day of the event, and a search. */
export const mockAuditServices: AuditServices = {
  auditTrail: {
    list: async (_id, query) => {
      const search = query.search.trim().toLowerCase()
      const matching = [...sampleEvents]
        .reverse()
        .filter((row) => !query.category || row.category === query.category)
        .filter((row) => !query.from || row.occurredAt.slice(0, 10) >= query.from)
        .filter((row) => !query.to || row.occurredAt.slice(0, 10) <= query.to)
        .filter((row) => !search || `${row.actionCode} ${Object.values(row.params).join(' ')}`.toLowerCase().includes(search))
      const start = (query.page - 1) * AUDIT_PAGE_SIZE
      return {
        items: matching.slice(start, start + AUDIT_PAGE_SIZE),
        page: query.page,
        pageSize: AUDIT_PAGE_SIZE,
        total: matching.length,
        categories: CATEGORIES,
      }
    },
  },
  versions: { list: async () => sampleVersions },
  accessLog: {
    page: async (_id, page) => {
      const start = (page - 1) * ACCESS_LOG_PAGE_SIZE
      return { ...sampleAccessLog, page, items: sampleAccessLog.items.slice(start, start + ACCESS_LOG_PAGE_SIZE) }
    },
  },
  integrity: {
    latest: async () => sampleIntegrity,
    verify: async () => ({ ...sampleIntegrity, latest: sampleIntegrity.latest && { ...sampleIntegrity.latest, checkedAt: new Date().toISOString() }, newerRecords: 0 }),
  },
}
