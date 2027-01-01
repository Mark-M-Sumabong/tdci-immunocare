import type { AtRiskRow, ComplianceCategory, ComplianceReport, ComplianceScope, CrewCompliance, Person, ReviewTask } from '../compliance/types.ts'
import type { ComplianceServices } from './index.ts'

// Made-up data for the Compliance Report's tests and demos. The figures agree with each other.

const tile = (count: number, percent: number | null, change = 0, changePoints: number | null = 0) => ({
  count,
  percent,
  trend: { current: count, previous: count - change, change, changePoints },
})

export const sampleReport: ComplianceReport = {
  today: '2026-12-29',
  from: '2026-11-30',
  to: '2026-12-29',
  previousFrom: '2026-10-31',
  previousTo: '2026-11-29',
  totalCrew: 6,
  targetPercent: 95,
  compliant: tile(1, 16.7, -1, -16.7),
  validClearances: tile(5, 83.3),
  expiringSoon: tile(2, 33.3),
  needsAction: tile(4, 66.7, 2, 33.3),
  pendingUpdates: tile(0, 0),
  renewalGap: { averageDays: 4.5, renewals: 2, previousAverageDays: 6, previousRenewals: 1, changeDays: -1.5 },
  categories: [
    { category: 'compliant', count: 1, percent: 16.7 },
    { category: 'expiring-soon', count: 1, percent: 16.7 },
    { category: 'action-required', count: 2, percent: 33.3 },
    { category: 'non-compliant', count: 2, percent: 33.3 },
  ],
  certificates: [
    { typeCode: 'MEDICAL_CERTIFICATE', typeName: 'Medical Certificate', needed: 6, valid: 4, percent: 66.7 },
    { typeCode: 'DRUG_TEST', typeName: 'Drug & Alcohol Test', needed: 0, valid: 0, percent: null },
  ],
  vessels: [
    { id: 10, name: 'MV Sample Horizon', total: 2, compliant: 1, expiringSoon: 1, actionRequired: 0, nonCompliant: 0, percent: 50 },
    { id: 20, name: 'MV Sample Dawn', total: 3, compliant: 0, expiringSoon: 0, actionRequired: 2, nonCompliant: 1, percent: 0 },
    { id: null, name: null, total: 1, compliant: 0, expiringSoon: 0, actionRequired: 0, nonCompliant: 1, percent: 0 },
  ],
  vesselTotal: { id: null, name: null, total: 6, compliant: 1, expiringSoon: 1, actionRequired: 2, nonCompliant: 2, percent: 16.7 },
  insights: [
    { code: 'overall-compliance', tone: 'warning', count: 6, percent: 16.7, changePoints: -16.7, vessel: null },
    { code: 'expiring-soon', tone: 'warning', count: 2, percent: null, changePoints: null, vessel: null },
    { code: 'lowest-vessel', tone: 'info', count: null, percent: 0, changePoints: null, vessel: 'MV Sample Dawn' },
  ],
  recommendations: [
    { code: 'resolve-non-compliant', tone: 'critical', count: 2, percent: null, changePoints: null, vessel: null },
    { code: 'renew-expiring', tone: 'warning', count: 2, percent: null, changePoints: null, vessel: null },
    { code: 'coordinate-clinics', tone: 'info', count: 1, percent: null, changePoints: null, vessel: null },
  ],
}

const risk = (crewId: number, name: string, typeName: string, expiresOn: string, daysLeft: number, requestOpen = false): AtRiskRow => ({
  crewId,
  employeeNumber: `CRW-9000${crewId}`,
  name,
  vessel: crewId === 2 ? 'MV Sample Horizon' : 'MV Sample Dawn',
  typeCode: typeName.toUpperCase().replaceAll(' ', '_'),
  typeName,
  critical: typeName !== 'Vaccination',
  expiresOn,
  daysLeft,
  requestOpen,
})

export const sampleAtRisk: AtRiskRow[] = [
  risk(6, 'Flores, Finn', 'Vaccination', '2026-12-24', -5),
  risk(4, 'Diaz, Dan', 'Medical Certificate', '2026-12-28', -1, true),
  risk(6, 'Flores, Finn', 'Fit-to-Work Clearance', '2026-12-29', 0),
  risk(2, 'Bautista, Ben', 'Medical Certificate', '2027-01-28', 30),
]

export const sampleCrewCompliance = (category: ComplianceCategory = 'action-required'): CrewCompliance => ({
  crewId: 6,
  employeeNumber: 'CRW-90006',
  name: 'Flores, Finn',
  rank: 'Cook',
  vessel: { id: 20, name: 'MV Sample Dawn', assignment: 'onboard' },
  medicalStatus: 'fit-to-work',
  readiness: 'ready-for-onboarding',
  category,
  valid: 2,
  required: 3,
  percent: 66.7,
  nextExpiry: '2026-12-24',
  nextReviewOn: null,
  requestOpen: false,
  certificates: [
    { typeCode: 'MEDICAL_CERTIFICATE', typeName: 'Medical Certificate', critical: true, status: 'valid', expiresOn: '2027-07-17' },
    { typeCode: 'FIT_TO_WORK_CLEARANCE', typeName: 'Fit-to-Work Clearance', critical: true, status: 'expiring', expiresOn: '2026-12-29' },
    { typeCode: 'VACCINATION', typeName: 'Vaccination', critical: false, status: 'expired', expiresOn: '2026-12-24' },
  ],
})

export const samplePeople: Person[] = [
  { id: 7, name: 'Sample Officer' },
  { id: 9, name: 'Sample Manager' },
]

export const sampleReview = (changes: Partial<ReviewTask> = {}): ReviewTask => ({
  id: 3,
  version: 1,
  dueOn: '2027-01-15',
  status: 'Open',
  overdue: false,
  reviewers: ['Sample Manager', 'Sample Officer'],
  scheduledBy: 'Sample Officer',
  scheduledAt: '2026-12-29T01:00:00Z',
  scope: { vessel: '20' },
  notes: 'Before the audit',
  canClose: true,
  ...changes,
})

/** Keeps what is scheduled and shared, so a demo behaves like the API. */
export function mockComplianceServices(): ComplianceServices & { sharedWith: { userIds: readonly number[]; scope: ComplianceScope }[] } {
  const reviews: ReviewTask[] = [sampleReview()]
  const keys = new Set<string>()
  const sharedWith: { userIds: readonly number[]; scope: ComplianceScope }[] = []
  const csv = (fileName: string) => Promise.resolve({ blob: new Blob(['sample']), fileName })
  return {
    sharedWith,
    compliance: {
      report: () => Promise.resolve(sampleReport),
      filterOptions: () =>
        Promise.resolve({
          vessels: [
            { id: 10, name: 'MV Sample Horizon' },
            { id: 20, name: 'MV Sample Dawn' },
          ],
          certificateTypes: [{ code: 'MEDICAL_CERTIFICATE', name: 'Medical Certificate' }],
          clinics: [{ id: 3, name: 'Sample Clinic' }],
        }),
      atRisk: (_, page, pageSize) =>
        Promise.resolve({ items: sampleAtRisk.slice((page - 1) * pageSize, page * pageSize), total: sampleAtRisk.length, page, pageSize }),
      crew: () => Promise.resolve(sampleCrewCompliance()),
      recipients: () => Promise.resolve(samplePeople),
      share: (userIds, scope) => {
        sharedWith.push({ userIds, scope })
        return Promise.resolve()
      },
      shared: () => Promise.resolve({ vessel: '20' }),
    },
    reviews: {
      list: () => Promise.resolve({ items: reviews, next: reviews.find((review) => review.status === 'Open') ?? null }),
      reviewers: () => Promise.resolve(samplePeople),
      schedule: (input, key) => {
        if (!keys.has(key)) reviews.push(sampleReview({ id: reviews.length + 3, dueOn: input.dueOn, notes: input.notes, scope: input.scope }))
        keys.add(key)
        return Promise.resolve()
      },
      close: (id, how) => {
        const index = reviews.findIndex((review) => review.id === id)
        reviews[index] = { ...reviews[index], status: how === 'complete' ? 'Done' : 'Cancelled', canClose: false }
        return Promise.resolve()
      },
    },
    exports: { csv: () => csv('compliance-report-2026-12-29.csv'), pdf: () => csv('compliance-report-2026-12-29.pdf') },
  }
}
