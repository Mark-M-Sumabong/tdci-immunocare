import type {
  Certificate,
  CertificateCrew,
  CertificateFilters,
  CertificatePreset,
  CertificateRow,
  CertificateRules,
  CertificateSummary,
  Peme,
  PemeCounts,
  PemeFilters,
} from '../types.ts'
import type { CertificateServices } from './index.ts'

// Made-up crew for tests and demos. Today is 2026-12-30. The mocks keep the API's rule the screen relies on: every
// figure equals the rows its filter shows.

const HORIZON = { id: 3, name: 'MV Sample Horizon' }

const ana: CertificateCrew = {
  crewId: 1, employeeNumber: 'CRW-00001', name: 'Aquino, Ana', position: 'Oiler', vessel: HORIZON,
  joining: { vessel: { id: 4, name: 'MV Sample Star' }, date: '2027-01-11', daysToJoining: 12 },
}
const ben: CertificateCrew = { crewId: 2, employeeNumber: 'CRW-00002', name: 'Bautista, Ben', position: 'Cook', vessel: null, joining: null }

const medical: Certificate = {
  type: 'MEDICAL_CERTIFICATE', name: 'Medical Certificate', status: 'expired', issuedOn: '2025-12-27', expiresOn: '2026-12-27', daysLeft: -3,
  required: true, critical: true, toBeConfirmed: false, renewal: 'late',
  request: { id: 42, requestNumber: 'IMC-REQ-2026-000042', stage: 'Scheduled', targetDate: '2026-12-28' }, canRequest: true,
}
const vaccination: Certificate = { ...medical, type: 'VACCINATION', name: 'Vaccination / Immunization', status: 'missing', issuedOn: null, expiresOn: null, daysLeft: null, critical: false, renewal: 'not-started', request: null }

export const sampleRows: readonly CertificateRow[] = [
  { crew: ana, certificate: medical },
  { crew: ben, certificate: { ...medical, status: 'expiring', issuedOn: '2026-01-20', expiresOn: '2027-01-20', daysLeft: 21, renewal: 'in-progress', request: null, canRequest: false } },
  { crew: ana, certificate: { ...vaccination, status: 'valid', issuedOn: '2026-02-28', expiresOn: '2027-02-28', daysLeft: 60, renewal: 'not-started' } },
  { crew: ben, certificate: { ...medical, type: 'SPECIAL_EXAM', name: 'Special Exam', status: 'valid', issuedOn: '2026-06-01', expiresOn: null, daysLeft: null, required: false, critical: false, renewal: null, request: null, canRequest: false } },
  { crew: ben, certificate: vaccination },
]

const PRESETS: Record<CertificatePreset, (certificate: Certificate) => boolean> = {
  'to-renew': ({ daysLeft, renewal }) => daysLeft !== null && daysLeft <= 60 && renewal !== 'in-progress',
  expired: ({ status }) => status === 'expired',
  expiring: ({ status }) => status === 'expiring',
  next: ({ daysLeft }) => daysLeft !== null && daysLeft > 30 && daysLeft <= 90,
  renewing: ({ daysLeft, renewal }) => daysLeft !== null && daysLeft <= 90 && renewal === 'in-progress',
  missing: ({ status }) => status === 'missing',
}

export const sampleSummary: CertificateSummary = {
  today: '2026-12-30',
  crew: 2,
  toRenew: { certificates: 2, crew: 1 },
  expired: { certificates: 1, crew: 1 },
  expiring: { certificates: 1, crew: 1 },
  next: { certificates: 1, crew: 1 },
  renewing: { certificates: 1, crew: 1 },
  missing: { certificates: 1, crew: 1 },
  months: [
    { from: '2026-12-30', to: '2026-12-31', certificates: 0 },
    { from: '2027-01-01', to: '2027-01-31', certificates: 1 },
    { from: '2027-02-01', to: '2027-02-28', certificates: 1 },
  ],
  types: [
    { type: 'MEDICAL_CERTIFICATE', name: 'Medical Certificate', valid: { count: 1, outOf: 2, percent: 50 } },
    { type: 'VACCINATION', name: 'Vaccination / Immunization', valid: { count: 1, outOf: 2, percent: 50 } },
  ],
}

function matches({ crew, certificate }: CertificateRow, filters: CertificateFilters): boolean {
  return (
    (!filters.q || crew.name.toLowerCase().includes(filters.q.toLowerCase())) &&
    (!filters.type || certificate.type === filters.type) &&
    (!filters.status || certificate.status === filters.status) &&
    (!filters.renewal || certificate.renewal === filters.renewal) &&
    (!filters.required || certificate.required) &&
    (!filters.expiresFrom || (certificate.expiresOn !== null && certificate.expiresOn >= filters.expiresFrom)) &&
    (!filters.expiresTo || (certificate.expiresOn !== null && certificate.expiresOn <= filters.expiresTo)) &&
    (!filters.vessel || crew.vessel?.id === filters.vessel) &&
    (!filters.position || crew.position === filters.position) &&
    (!filters.preset || (certificate.required && PRESETS[filters.preset](certificate)))
  )
}

const clinic = { id: 5, name: 'Harbor Sample Clinic' }

const scheduled: Peme = {
  requestId: 42, requestNumber: 'IMC-REQ-2026-000042', crewId: 1, employeeNumber: 'CRW-00001', name: 'Aquino, Ana', position: 'Oiler', clinic,
  appointmentDate: '2027-01-04', appointmentTime: '09:30:00', tests: 7, testsFinished: 0, stage: 'Scheduled', waitingFor: 'appointment', since: '2026-12-28',
  daysWaiting: 2, targetDate: '2027-01-08', late: false, joining: ana.joining, completedOn: null,
}
const peme = (requestId: number, change: Partial<Peme>): Peme => ({ ...scheduled, requestId, requestNumber: `IMC-REQ-2026-0000${requestId}`, ...change })

/** As sent to someone with access to outcomes. */
export const samplePemes: readonly Peme[] = [
  peme(43, { stage: 'PendingApproval', waitingFor: 'approval', since: '2026-12-30', daysWaiting: 0, clinic: null, appointmentDate: null, appointmentTime: null, tests: null, testsFinished: null, joining: null }),
  peme(44, { stage: 'Scheduled', waitingFor: 'missed', since: '2026-12-29', daysWaiting: 1, late: true, targetDate: '2026-12-29' }),
  scheduled,
  peme(45, { stage: 'InProgress', waitingFor: 'examination', testsFinished: 4 }),
  peme(46, { stage: 'InProgress', waitingFor: 'results', testsFinished: 7 }),
  peme(47, { stage: 'InProgress', waitingFor: 'evaluation', testsFinished: 7 }),
  peme(48, { stage: 'Completed', waitingFor: null, since: null, daysWaiting: null, testsFinished: 7, completedOn: '2026-12-20', outcome: 'conditionally-cleared', validUntil: '2027-06-20' }),
]

function matchesPeme(row: Peme, filters: PemeFilters): boolean {
  return (
    (row.waitingFor === null) === (filters.completed === 'true') &&
    (!filters.q || row.name.toLowerCase().includes(filters.q.toLowerCase())) &&
    (!filters.waiting || filters.waiting.split(',').some((wait) => wait === row.waitingFor)) &&
    (!filters.clinic || row.clinic?.id === filters.clinic) &&
    (!filters.appointmentFrom || (row.appointmentDate !== null && row.appointmentDate >= filters.appointmentFrom)) &&
    (!filters.appointmentTo || (row.appointmentDate !== null && row.appointmentDate <= filters.appointmentTo)) &&
    (!filters.late || row.late)
  )
}

export const samplePemeCounts: PemeCounts = { open: 6, approval: 1, confirmation: 0, missed: 1, appointment: 1, examination: 1, review: 2, late: 1 }

export const sampleRules: CertificateRules = {
  types: [
    { type: 'MEDICAL_CERTIFICATE', name: 'Medical Certificate', needsExpiry: true, validity: null, requirements: [{ critical: true, everyone: true, conditions: [] }] },
    {
      type: 'VACCINATION', name: 'Vaccination / Immunization', needsExpiry: false, validity: { defaultMonths: null, maxMonths: null },
      requirements: [
        { critical: false, everyone: false, conditions: [{ input: 'flagState', op: 'in', values: ['PA'] }, { input: 'crewAssignment', op: 'notIn', values: ['none'] }] },
        { critical: false, everyone: false, conditions: [] },
      ],
    },
    { type: 'DRUG_ALCOHOL_TEST', name: 'Drug & Alcohol Test', needsExpiry: false, validity: { defaultMonths: 1, maxMonths: 12 }, requirements: [] },
  ],
  clearanceValidity: [{ purpose: null, validity: { defaultMonths: 12, maxMonths: 24 } }, { purpose: 'PEME', validity: { defaultMonths: 24, maxMonths: 24 } }],
  expiringDays: 30,
  renewWithinDays: 60,
  marginDays: 1,
  targetPercent: 95,
}

export function mockCertificateServices(): CertificateServices {
  return {
    list: async ({ page, pageSize, ...filters }) => {
      const rows = sampleRows.filter((row) => matches(row, filters))
      return { items: rows.slice((page - 1) * pageSize, page * pageSize), total: rows.length, page, pageSize }
    },
    summary: async () => sampleSummary,
    crew: async (crewId) => ({
      crew: crewId === 2 ? ben : ana,
      certificates: sampleRows.filter((row) => row.crew.crewId === crewId).map((row) => row.certificate),
    }),
    exportList: async () => ({ blob: new Blob(['Crew ID']), fileName: 'certificates-2026-12-30.csv' }),
    requests: async ({ page, pageSize, ...filters }) => {
      const rows = samplePemes.filter((row) => matchesPeme(row, filters))
      return { items: rows.slice((page - 1) * pageSize, page * pageSize), total: rows.length, page, pageSize, counts: samplePemeCounts, waitingFor: [] }
    },
    exportRequests: async () => ({ blob: new Blob(['Request ID']), fileName: 'peme-2026-12-30.csv' }),
    rules: async () => sampleRules,
    filterOptions: async () => ({
      vessels: [HORIZON],
      positions: ['Cook', 'Oiler'],
      types: sampleSummary.types.map(({ type, name }) => ({ type, name })),
      clinics: [clinic],
    }),
  }
}
