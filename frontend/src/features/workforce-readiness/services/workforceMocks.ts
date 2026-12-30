import type { WorkforceFilters, WorkforceRow, WorkforceSummary } from '../types.ts'
import type { WorkforceServices } from './index.ts'

// Made-up crew for tests and demos. Today is 2026-12-30. The mocks keep the API's rule the screen relies on: every
// figure equals the rows its filter shows.

const HORIZON = { id: 3, name: 'MV Sample Horizon' }
const STAR = { id: 4, name: 'MV Sample Star' }

export const sampleRows: readonly WorkforceRow[] = [
  {
    crewId: 2, employeeNumber: 'CRW-00002', name: 'Bautista, Ben', position: 'Oiler', vessel: null,
    joining: { vessel: HORIZON, position: 'Oiler', date: '2027-01-11', daysToJoining: 12, readiness: 'not-ready' },
    readiness: 'not-ready', mainBlocker: { code: 'not-cleared', certificate: null, expiresOn: null, actor: 'medical' },
    progress: 'none', request: null, needsAttention: true,
  },
  {
    crewId: 3, employeeNumber: 'CRW-00003', name: 'Cruz, Carla', position: 'Cook', vessel: STAR,
    joining: { vessel: HORIZON, position: 'Cook', date: '2027-01-12', daysToJoining: 13, readiness: 'expires-before-joining' },
    readiness: 'ready-for-onboarding',
    mainBlocker: { code: 'expires-before-joining', certificate: 'Medical Certificate', expiresOn: '2027-01-05', actor: 'crewing' },
    progress: 'late', request: { id: 42, requestNumber: 'IMC-REQ-2026-000042', stage: 'Scheduled', targetDate: '2027-01-20' }, needsAttention: true,
  },
  {
    crewId: 1, employeeNumber: 'CRW-00001', name: 'Aquino, Ana', position: 'Oiler', vessel: null,
    joining: { vessel: STAR, position: 'Oiler', date: '2027-03-01', daysToJoining: 61, readiness: 'ready-to-join' },
    readiness: 'ready-for-onboarding', mainBlocker: null, progress: 'none', request: null, needsAttention: false,
  },
  {
    crewId: 4, employeeNumber: 'CRW-00004', name: 'Dizon, Dan', position: 'Cook', vessel: null,
    joining: { vessel: STAR, position: 'Cook', date: '2026-12-27', daysToJoining: -3, readiness: 'overdue' },
    readiness: 'not-ready', mainBlocker: { code: 'no-record', certificate: null, expiresOn: null, actor: 'crewing' },
    progress: 'in-time', request: null, needsAttention: false,
  },
]

const ready = (row: WorkforceRow) => row.readiness === 'ready-for-onboarding' || row.readiness === 'ready-with-restrictions'
const soon = ({ joining }: WorkforceRow) => joining !== null && joining.daysToJoining >= 0 && joining.daysToJoining <= 30
const PRESETS: Record<NonNullable<WorkforceFilters['preset']>, (row: WorkforceRow) => boolean> = {
  'ready-now': ready,
  'joining-soon': soon,
  'ready-to-join': (row) => soon(row) && row.joining?.readiness === 'ready-to-join',
  'needs-attention': (row) => row.needsAttention,
  'expiring-soon': (row) => ready(row) && row.mainBlocker !== null,
}

export const sampleSummary: WorkforceSummary = {
  today: '2026-12-30',
  crew: 4,
  readyNow: { count: 2, outOf: 4, percent: 50 },
  joiningSoon: 2,
  readyToJoin: { count: 0, outOf: 2, percent: 0 },
  needsAttention: 2,
  expiringSoon: 1,
  overdue: 1,
  targetPercent: 95,
  marginDays: 0,
  readiness: [
    { code: 'ready-for-onboarding', count: 2 },
    { code: 'ready-with-restrictions', count: 0 },
    { code: 'not-ready', count: 2 },
    { code: 'expired', count: 0 },
  ],
  blockers: [
    { code: 'not-cleared', count: 1 },
    { code: 'no-record', count: 1 },
    { code: 'certificate-expired', count: 0 },
    { code: 'certificate-missing', count: 0 },
    { code: 'expires-before-joining', count: 1 },
  ],
  weeks: [
    { from: '2026-12-30', to: '2027-01-03', ready: 0, notReady: 0 },
    { from: '2027-01-11', to: '2027-01-17', ready: 0, notReady: 2 },
    { from: '2027-03-01', to: '2027-03-07', ready: 1, notReady: 0 },
  ],
  vessels: [
    { vessel: HORIZON, joiningSoon: 2, ready: 0, notReady: 2, nextJoining: '2027-01-11' },
    { vessel: STAR, joiningSoon: 0, ready: 0, notReady: 0, nextJoining: '2027-03-01' },
  ],
}

function matches(row: WorkforceRow, filters: WorkforceFilters): boolean {
  const { joining } = row
  return (
    (!filters.q || row.name.toLowerCase().includes(filters.q.toLowerCase())) &&
    (!filters.vessel || row.vessel?.id === filters.vessel || joining?.vessel.id === filters.vessel) &&
    (!filters.joiningVessel || joining?.vessel.id === filters.joiningVessel) &&
    (!filters.position || row.position === filters.position) &&
    (!filters.readiness || row.readiness === filters.readiness) &&
    (!filters.onJoining || joining?.readiness === filters.onJoining) &&
    (!filters.blocker || row.mainBlocker?.code === filters.blocker) &&
    (!filters.progress || row.progress === filters.progress) &&
    (!filters.joiningFrom || (joining !== null && joining.date >= filters.joiningFrom)) &&
    (!filters.joiningTo || (joining !== null && joining.date <= filters.joiningTo)) &&
    (!filters.preset || PRESETS[filters.preset](row))
  )
}

export function mockWorkforceServices(): WorkforceServices {
  return {
    list: async ({ page, pageSize, ...filters }) => {
      const rows = sampleRows.filter((row) => matches(row, filters))
      return { items: rows.slice((page - 1) * pageSize, page * pageSize), total: rows.length, page, pageSize }
    },
    summary: async () => sampleSummary,
    crew: async (crewId) => {
      const crew = sampleRows.find((row) => row.crewId === crewId) ?? sampleRows[0]
      return {
        crew,
        coverUntil: crew.joining && crew.joining.daysToJoining >= 0 ? crew.joining.date : null,
        blockers: crew.mainBlocker ? [crew.mainBlocker] : [],
        certificates: [
          { name: 'Medical Certificate', status: 'expiring', issuedOn: '2026-01-05', expiresOn: '2027-01-05', critical: true, toBeConfirmed: false },
          { name: 'Vaccination / Immunization', status: 'missing', issuedOn: null, expiresOn: null, critical: false, toBeConfirmed: true },
        ],
        requests: crew.request ? [crew.request] : [],
      }
    },
    exportList: async () => ({ blob: new Blob(['Crew ID']), fileName: 'workforce-readiness-2026-12-30.csv' }),
    filterOptions: async () => ({ vessels: [HORIZON, STAR], positions: ['Cook', 'Oiler'] }),
  }
}
