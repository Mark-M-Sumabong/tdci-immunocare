import { ApiProblem } from '../../medical-requests/services/http.ts'
import type { CrewRecordRow, RecordFilters, RecordPreview, RecordPreviewTab, RecordsDashboard } from '../types.ts'
import type { CrewRecordServices } from './index.ts'

// Made-up crew for tests and demos. The mocks keep the API's rules that the screens rely on: the tiles agree with the
// lists they open, only the asked tab is answered, and clinical parts are left out without clinical access.

function crew(crewId: number, name: string, medicalStatus: CrewRecordRow['medicalStatus'], compliance: CrewRecordRow['compliance'], nextExpiry: string | null): CrewRecordRow {
  return {
    crewId,
    employeeNumber: `CRW-${String(crewId).padStart(5, '0')}`,
    name,
    rank: 'Oiler',
    vessel: crewId % 2 === 0 ? { id: 3, name: 'MV Sample Horizon', assignment: 'onboard' } : null,
    medicalStatus,
    nextExpiry,
    compliance,
    readiness: compliance === 'compliant' ? 'ready' : 'not-ready',
    updateRequested: crewId === 4,
    updatePending: false,
    reviewDue: false,
  }
}

export const sampleCrew: readonly CrewRecordRow[] = [
  crew(1, 'Aquino, Ana', 'fit-to-work', 'compliant', '2027-08-01'),
  crew(2, 'Bautista, Ben', 'fit-with-restrictions', 'action-required', '2027-01-10'),
  crew(3, 'Cruz, Carla', 'unfit', 'non-compliant', null),
  crew(4, 'Dizon, Dan', 'no-record', 'non-compliant', null),
]

const VALID = ['fit-to-work', 'fit-with-restrictions']
const PRESETS: Record<NonNullable<RecordFilters['preset']>, (row: CrewRecordRow) => boolean> = {
  'valid-clearances': (row) => VALID.includes(row.medicalStatus),
  'fit-to-work': (row) => VALID.includes(row.medicalStatus),
  'expiring-soon': (row) => row.compliance === 'action-required',
  'pending-updates': (row) => row.updateRequested || row.updatePending,
  'review-due': (row) => row.reviewDue,
}

function matching(filters: RecordFilters): CrewRecordRow[] {
  const text = filters.q?.toLowerCase()
  return sampleCrew.filter(
    (row) =>
      (!text || [row.name, row.employeeNumber, row.rank, row.vessel?.name].some((value) => value?.toLowerCase().includes(text))) &&
      (!filters.status || row.medicalStatus === filters.status) &&
      (!filters.vessel || row.vessel?.id === filters.vessel) &&
      (!filters.compliance || row.compliance === filters.compliance) &&
      (!filters.preset || PRESETS[filters.preset](row)),
  )
}

const tile = (count: number, previous = count) => ({
  count,
  percent: (100 * count) / sampleCrew.length,
  trend: { current: count, previous, change: count - previous, changePoints: (100 * (count - previous)) / sampleCrew.length },
})

export const sampleDashboard: RecordsDashboard = {
  today: '2026-12-29',
  from: '2026-11-30',
  to: '2026-12-29',
  previousFrom: '2026-10-31',
  previousTo: '2026-11-29',
  totalCrew: sampleCrew.length,
  withRecord: tile(3, 2),
  validClearances: tile(2),
  expiringSoon: tile(1, 2),
  pendingUpdates: tile(1, 0),
  fitToWork: tile(2, 1),
  renewalGap: { averageDays: 4.5, renewals: 2, previousAverageDays: 6, previousRenewals: 1, changeDays: -1.5 },
  compliant: tile(1),
  actionRequired: tile(1),
  nonCompliant: tile(2),
  targetPercent: 95,
  certificates: [
    { typeCode: 'MEDICAL_CERTIFICATE', typeName: 'Medical Certificate', needed: 4, valid: 2, percent: 50 },
    { typeCode: 'VACCINATION', typeName: 'Vaccination / Immunization', needed: 0, valid: 0, percent: null },
  ],
  insights: [
    { code: 'overall-compliance', tone: 'warning', percent: 25, changePoints: 0 },
    { code: 'non-compliant', tone: 'critical', count: 2 },
    { code: 'expiring-soon', tone: 'warning', count: 1 },
    { code: 'pending-updates', tone: 'info', count: 1 },
  ],
}

const clinicalTab = <Item>(clinical: boolean, items: Item[]) => (clinical ? { restricted: false, items } : { restricted: true })

export function samplePreview(row: CrewRecordRow, tab: RecordPreviewTab, clinical: boolean): RecordPreview {
  const base = {
    crew: row,
    clinical,
    nextReview: null,
    updateRequest: row.updateRequested
      ? {
          id: 7,
          version: 1,
          reasonCode: 'certificate-missing',
          reasonName: 'Certificate missing',
          dueDate: '2027-01-15',
          assigneeName: 'Sam Sample',
          requestedByName: 'Robin Example',
          requestedAt: '2026-12-20T02:00:00Z',
          canCancel: true,
        }
      : null,
  }
  switch (tab) {
    case 'certificates':
      return {
        ...base,
        certificates: [
          {
            typeCode: 'MEDICAL_CERTIFICATE',
            typeName: 'Medical Certificate',
            status: 'valid',
            issuedOn: '2026-08-01',
            expiresOn: '2027-08-01',
            required: true,
            critical: true,
            toBeConfirmed: false,
            ...(clinical ? { clinical: { id: 11, issuer: 'Sample Clinic', number: 'SAMPLE-1', outcome: null, hasProblem: false, hasFile: true } } : {}),
          },
          { typeCode: 'FIT_TO_WORK_CLEARANCE', typeName: 'Fit-to-Work Clearance', status: 'missing', issuedOn: null, expiresOn: null, required: true, critical: true, toBeConfirmed: false },
        ],
      }
    case 'history':
      return {
        ...base,
        history: clinicalTab(clinical, [
          {
            entryId: 1,
            recordNumber: 'CMR-2026-000001',
            kind: 'MedicalRecord' as const,
            source: 'Manual' as const,
            status: 'Active' as const,
            purpose: 'Peme' as const,
            purposeOtherText: null,
            examDate: '2026-08-01',
            provider: 'Sample Clinic',
            physicianName: 'Dr. Example',
            physicianLicense: null,
            outcome: 'FitWithRestrictions' as const,
            restrictionSummary: 'Sample restriction',
            notes: null,
            reviewNotes: null,
            medicalRequestId: null,
            supersededBy: null,
            createdAt: '2026-08-02T02:00:00Z',
            createdByName: 'Sam Sample',
          },
        ]),
      }
    case 'examinations':
      return {
        ...base,
        examinations: clinicalTab(clinical, [
          {
            entryId: 1,
            recordNumber: 'CMR-2026-000001',
            purpose: 'Peme' as const,
            purposeOtherText: null,
            examDate: '2026-08-01',
            provider: 'Sample Clinic',
            outcome: 'FitWithRestrictions' as const,
            medicalRequestId: 5,
            tests: [{ name: 'Sample Test', kind: 'Laboratory' as const, status: 'Completed' as const, resultName: 'Sample result', result: 'Flagged' as const }],
          },
        ]),
      }
    case 'attachments':
      return {
        ...base,
        attachments: clinicalTab(clinical, [
          {
            source: 'Record' as const,
            id: 21,
            recordNumber: 'CMR-2026-000001',
            documentTypeName: 'Laboratory Results',
            coverage: 'LaboratoryTests' as const,
            fileName: 'sample-results.pdf',
            contentType: 'application/pdf',
            sizeBytes: 2048,
            medicalRequestId: null,
            uploadedAt: '2026-08-02T02:00:00Z',
          },
        ]),
      }
  }
}

const csv = (fileName: string) => Promise.resolve({ blob: new Blob(['"Crew ID"\r\n'], { type: 'text/csv' }), fileName })

export function mockCrewRecordServices({ clinical = false } = {}): CrewRecordServices {
  const find = (crewId: number) => {
    const row = sampleCrew.find((item) => item.crewId === crewId)
    if (!row) throw new ApiProblem('not-found', 404, 'This crew member is not available.')
    return row
  }
  return {
    records: {
      list: async (query) => {
        const rows = matching(query)
        return { items: rows.slice((query.page - 1) * query.pageSize, query.page * query.pageSize), total: rows.length, page: query.page, pageSize: query.pageSize }
      },
      filterOptions: async () => ({ vessels: [{ id: 3, name: 'MV Sample Horizon' }], certificateTypes: [{ code: 'MEDICAL_CERTIFICATE', name: 'Medical Certificate' }] }),
    },
    dashboard: { get: async () => sampleDashboard },
    preview: {
      get: async (crewId, tab) => samplePreview(find(crewId), tab, clinical),
      file: async () => {
        if (!clinical) throw new ApiProblem('forbidden', 403, 'Refused.')
        return new Blob(['%PDF-'], { type: 'application/pdf' })
      },
      summary: async (crewId) => {
        const row = find(crewId)
        return {
          generatedAt: '2026-12-29T02:00:00Z',
          crew: row,
          clinical,
          certificates: samplePreview(row, 'certificates', clinical).certificates ?? [],
          history: samplePreview(row, 'history', clinical).history ?? { restricted: true },
          examinations: samplePreview(row, 'examinations', clinical).examinations ?? { restricted: true },
        }
      },
    },
    updates: {
      options: async () => ({ reasons: [{ code: 'certificate-missing', name: 'Certificate missing' }], assignees: [{ id: 9, name: 'Sam Sample' }] }),
      create: async () => ({ id: 8 }),
      cancel: async (id) => ({ id }),
      fulfil: async (id) => ({ id }),
    },
    exports: {
      filtered: () => csv('crew-medical-records-2026-12-29.csv'),
      selected: () => csv('crew-medical-records-2026-12-29.csv'),
      complianceReport: () => csv('medical-record-compliance-2026-11-30-to-2026-12-29.csv'),
    },
    reviews: { setNextReview: async (_crewId, date, version) => ({ date, due: false, version: (version ?? 0) + 1 }) },
  }
}
