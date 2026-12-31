import {
  SUMMARY_SECTIONS,
  SUMMARY_TYPES,
  type MedicalSummary,
  type SummaryContent,
  type SummaryPreview,
  type SummaryRecipient,
  type SummarySection,
  type SummaryTemplate,
  type SummaryType,
  type SummaryValues,
} from '../actions/medicalSummary/types.ts'
import { ApiProblem } from '../../medical-requests/services/http.ts'
import type { MedicalSummaryServices } from './index.ts'
import { sampleCrew } from './recordsMocks.ts'

// Made-up data for the medical summaries' tests and demos. Like the API, clinical parts are absent without clinical access,
// a summary keeps only the sections that were asked for, and an attempt's key makes one summary however often it is sent.

const CLINICAL: readonly SummarySection[] = ['medical-history', 'examinations', 'attachments']
const REQUIRED: Record<SummaryType, SummarySection[]> = {
  full: ['personal-info', 'certificates', 'fit-to-work'],
  'deployment-readiness': ['certificates', 'fit-to-work'],
  certificates: ['certificates'],
  'medical-history': ['medical-history'],
}
const [, ben] = sampleCrew

export function sampleSummaryContent(clinical: boolean, changes: Partial<SummaryContent> = {}): SummaryContent {
  const assessments = [
    { name: 'Vision Test', kind: 'Laboratory' as const, resultName: 'Within limits', result: 'Cleared' as const },
    { name: 'Hearing Test', kind: 'Laboratory' as const, resultName: 'Needs review', result: 'Flagged' as const },
    { name: 'ECG', kind: 'Laboratory' as const, resultName: null, result: null },
  ]
  const outcome = { recordNumber: 'CMR-2026-000001', examDate: '2026-08-01', outcome: 'FitWithRestrictions' as const }
  const base = { required: true, toBeConfirmed: false, hasProblem: false }
  return {
    version: 1,
    asOf: '2026-12-31',
    type: 'full',
    from: '2025-12-31',
    to: '2026-12-31',
    sections: SUMMARY_SECTIONS.filter((section) => clinical || !CLINICAL.includes(section)),
    restricted: [],
    crew: { crewId: ben.crewId, employeeNumber: ben.employeeNumber, name: ben.name },
    personal: { rank: ben.rank, vessel: 'MV Sample Horizon', assignment: 'onboard' },
    fitness: { medicalStatus: 'fit-with-restrictions', readiness: 'ready-with-restrictions', reason: 'restrictions', validUntil: '2027-08-01' },
    certificates: [
      { ...base, typeCode: 'MEDICAL_CERTIFICATE', typeName: 'Medical Certificate', status: 'expiring', issuedOn: '2026-01-10', expiresOn: '2027-01-10', critical: true, ...(clinical ? { issuer: 'Sample Clinic', number: 'SAMPLE-1' } : {}) },
      { ...base, typeCode: 'DRUG_ALCOHOL_TEST', typeName: 'Drug & Alcohol Test', status: 'missing', issuedOn: null, expiresOn: null, critical: false },
    ],
    immunizations: [],
    compliance: { compliance: 'action-required', required: 2, met: 1, nextExpiry: '2027-01-10', ...(clinical ? { restrictions: 'Sample restriction' } : {}) },
    nextDue: {
      medicalRenewal: { date: '2027-01-10', days: 10 },
      vaccine: null,
      actions: [
        { code: 'renew', certificate: 'Medical Certificate', due: '2027-01-10' },
        { code: 'obtain', certificate: 'Drug & Alcohol Test' },
      ],
    },
    insights: [
      { code: 'status-needs-attention', level: 'attention', values: { status: 'fit-with-restrictions' } },
      { code: 'certificates-valid', level: 'info', values: { count: '1', total: '2' } },
      { code: 'upcoming-renewal', level: 'attention', values: { certificate: 'Medical Certificate', date: '2027-01-10', days: '10' } },
    ],
    timeline: [
      { code: 'exam-done', state: 'done', ...(clinical ? { on: '2026-08-01' } : {}) },
      { code: 'results-reviewed', state: 'done' },
      { code: 'certificates-in-order', state: 'done' },
      { code: 'summary-generated', state: 'open' },
      { code: 'ready', state: 'done' },
    ],
    ...(clinical
      ? {
          medical: { peme: outcome, deciding: outcome, assessments, restrictions: 'Sample restriction', recommendation: 'fit-with-restrictions' },
          examinations: [{ ...outcome, purpose: 'Peme' as const, purposeOtherText: null, provider: 'Sample Clinic', assessments }],
          history: [{ recordNumber: 'CMR-2026-000001', kind: 'MedicalRecord' as const, purpose: 'Peme' as const, purposeOtherText: null, on: '2026-08-01', provider: 'Sample Clinic', physicianName: 'Dr. Example', outcome: 'FitWithRestrictions' as const, restrictions: 'Sample restriction' }],
          attachments: [{ documentType: 'Laboratory Results', recordNumber: 'CMR-2026-000001', addedOn: '2026-08-02' }],
        }
      : {}),
    ...changes,
  }
}

export function sampleSummaryPreview(clinical: boolean): SummaryPreview {
  const open = (sections: readonly SummarySection[]) => sections.filter((section) => clinical || !CLINICAL.includes(section))
  return {
    crew: ben,
    clinical,
    validCertificates: 1,
    ...(clinical ? { latestExam: '2026-08-01' } : {}),
    content: sampleSummaryContent(clinical),
    types: SUMMARY_TYPES.map((code) => ({
      code,
      sections: open(code === 'full' ? SUMMARY_SECTIONS : [...REQUIRED[code], 'insights']),
      required: REQUIRED[code],
      available: open(REQUIRED[code]).length === REQUIRED[code].length,
    })),
    sections: SUMMARY_SECTIONS.map((code) => ({ code, locked: !clinical && CLINICAL.includes(code) })),
  }
}

export function sampleSummary(clinical: boolean, changes: Partial<MedicalSummary> = {}): MedicalSummary {
  return {
    id: 4,
    number: 'MSU-2026-000004',
    verificationCode: 'SAMP-LE00-CODE-0000',
    generatedAt: '2026-12-31T02:00:00Z',
    generatedByName: 'Robin Example',
    clinical,
    content: sampleSummaryContent(clinical),
    canDownload: true,
    canShare: clinical,
    ...(clinical ? { sharedWith: [] } : {}),
    ...changes,
  }
}

export const sampleRecipients: readonly SummaryRecipient[] = [
  { id: 8, name: 'Sam Sample', clinical: true, shared: false },
  { id: 9, name: 'Terry Test', clinical: false, shared: false },
]

export function mockMedicalSummaryServices({ clinical = true }: { clinical?: boolean } = {}): MedicalSummaryServices {
  const byKey = new Map<string, number>()
  const saved = new Map<number, MedicalSummary>()
  let templates: SummaryTemplate[] = []
  const find = (id: number) => {
    const summary = saved.get(id)
    if (!summary) throw new ApiProblem('not-found', 404, 'Not found.')
    return summary
  }
  const make = (values: SummaryValues): number => {
    const id = saved.size + 1
    const { type, from, to, sections, notes } = values
    saved.set(id, sampleSummary(clinical, { id, number: `MSU-2026-${String(id).padStart(6, '0')}`, notes, content: sampleSummaryContent(clinical, { type, from, to, sections }) }))
    return id
  }
  return {
    summaries: {
      preview: async (_crewId, period) => {
        const preview = sampleSummaryPreview(clinical)
        return { ...preview, content: { ...preview.content, ...period } }
      },
      generate: async (_crewId, values, key) => {
        const id = byKey.get(key) ?? make(values)
        byKey.set(key, id)
        return { id, number: find(id).number }
      },
      get: async (id) => find(id),
      pdf: async (id) => ({ blob: new Blob(['%PDF-'], { type: 'application/pdf' }), fileName: `${find(id).number}.pdf` }),
      recipients: async (id) => sampleRecipients.map((user) => ({ ...user, shared: find(id).sharedWith?.some((share) => share.name === user.name) ?? false })),
      share: async (id, userIds) => {
        const summary = find(id)
        const shares = summary.sharedWith ?? []
        const added = sampleRecipients.filter((user) => userIds.includes(user.id) && !shares.some((share) => share.name === user.name))
        saved.set(id, { ...summary, sharedWith: [...shares, ...added.map(({ name }) => ({ name, sharedAt: '2026-12-31T03:00:00Z', sharedByName: 'Robin Example' }))] })
        return added.length
      },
    },
    templates: {
      list: async () => ({ items: templates, max: 20 }),
      save: async (values) => {
        if (templates.some((template) => template.name.toLowerCase() === values.name.toLowerCase())) {
          throw new ApiProblem('validation', 400, 'Invalid.', { fieldErrors: { name: ['You already have a template with this name.'] } })
        }
        templates = [...templates, { ...values, id: templates.length + 1, available: true }]
        return { items: templates, max: 20 }
      },
      remove: async (id) => {
        templates = templates.filter((template) => template.id !== id)
      },
    },
  }
}
