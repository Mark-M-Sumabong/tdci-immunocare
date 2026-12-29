import { ApiProblem } from '../../medical-requests/services/http.ts'
import type { DraftCertificate, RecordDraft, RecordValidation, WizardMode, WizardOptions } from '../create/types.ts'
import type { CertificateInput } from './certificates.ts'
import type { RecordWizardServices } from './index.ts'
import { mockCrewRecordServices } from './recordsMocks.ts'

// Made-up data for the wizard's tests and demos: one draft kept in memory. It keeps the API's rules the screens rely on:
// a stale version is refused, every change raises the version, and a draft without certificates or coverage fails.

export const sampleOptions: WizardOptions = {
  purposes: ['Peme', 'Renewal', 'Periodic', 'PostIllness', 'Other'],
  coverage: ['MedicalHistoryExam', 'Certificates', 'Vaccination', 'HospitalizationIncident', 'Other'],
  outcomes: ['FitToWork', 'FitWithRestrictions', 'Unfit', 'Pending'],
  certificateTypes: [
    { code: 'MEDICAL_CERTIFICATE', name: 'Medical Certificate', needsExpiry: true, needsOutcome: false, allowsSeveral: false, usesClearanceValidity: true, defaultMonths: null, maxMonths: null },
    { code: 'VACCINATION', name: 'Vaccination / Immunization', needsExpiry: false, needsOutcome: false, allowsSeveral: false, usesClearanceValidity: false, defaultMonths: null, maxMonths: null },
    { code: 'DRUG_ALCOHOL_TEST', name: 'Drug & Alcohol Test', needsExpiry: false, needsOutcome: true, allowsSeveral: false, usesClearanceValidity: false, defaultMonths: null, maxMonths: null },
    { code: 'OTHER', name: 'Other Certificate', needsExpiry: false, needsOutcome: false, allowsSeveral: true, usesClearanceValidity: false, defaultMonths: null, maxMonths: null },
  ],
  clearanceValidity: [
    { purpose: null, defaultMonths: 12, maxMonths: 24 },
    { purpose: 'Peme', defaultMonths: 6, maxMonths: 12 },
  ],
  clinics: [{ id: 5, name: 'Sample Clinic' }],
  documentTypes: [
    { id: 1, code: 'LABORATORY_RESULTS', name: 'Laboratory Results', sensitivity: 'Clinical' },
    { id: 2, code: 'OTHER', name: 'Other', sensitivity: 'Standard' },
  ],
  withdrawalReasons: ['entered-in-error', 'revoked-by-issuer', 'not-applicable'],
  maxFiles: 20,
  maxFileBytes: 10 * 1024 * 1024,
}

export function sampleDraft(mode: WizardMode = 'create', changes: Partial<RecordDraft> = {}): RecordDraft {
  return {
    id: 12,
    version: 1,
    mode,
    crew: { crewId: 2, employeeNumber: 'CRW-00002', name: 'Bautista, Ben', rank: 'Oiler', vessel: { id: 3, name: 'MV Sample Horizon', assignment: 'onboard' } },
    base: mode === 'update' ? { entryId: 1, recordNumber: 'CMR-2026-000001', isCurrent: true } : null,
    purpose: null,
    purposeOtherText: null,
    coverage: mode === 'certificates' ? ['Certificates'] : [],
    coverageOtherText: null,
    examDate: null,
    clinicId: null,
    clinicName: null,
    externalProvider: null,
    physicianName: null,
    physicianLicense: null,
    outcome: null,
    restrictionSummary: null,
    notes: null,
    request: null,
    certificates: [],
    currentCertificates: [],
    attachments: [],
    noIncidentsDeclared: false,
    updateRequest: null,
    savedAt: '2026-12-29T02:00:00Z',
    ...changes,
  }
}

export function sampleCertificate(changes: Partial<DraftCertificate> = {}): DraftCertificate {
  return {
    id: 31,
    version: 4,
    typeCode: 'MEDICAL_CERTIFICATE',
    typeName: 'Medical Certificate',
    issuer: 'Sample Clinic',
    number: 'SAMPLE-1',
    issuedOn: '2026-12-01',
    expiresOn: '2027-12-01',
    outcome: null,
    status: 'valid',
    replacesCertificateId: null,
    file: null,
    ...changes,
  }
}

export function sampleValidation(result: 'pass' | 'warn' | 'fail' = 'pass'): RecordValidation {
  return {
    result,
    checks: [
      { rule: 'dates', level: result === 'warn' ? 'warn' : 'pass', messageKey: result === 'warn' ? 'dates.expired' : 'dates.ok', params: result === 'warn' ? { type: 'VACCINATION' } : {} },
      result === 'fail'
        ? { rule: 'completeness', level: 'fail', messageKey: 'completeness.coverage-missing', params: { coverage: 'Vaccination' } }
        : { rule: 'completeness', level: 'pass', messageKey: 'completeness.ok', params: {} },
    ],
    completeness: result === 'fail' ? 50 : 100,
    compliance: result === 'fail' ? null : 'compliant',
    readiness: result === 'fail' ? null : 'ready-for-onboarding',
  }
}

export function mockRecordWizardServices(initial: RecordDraft = sampleDraft()): RecordWizardServices {
  let draft = initial
  const changed = async (changes: Partial<RecordDraft>) => {
    draft = { ...draft, ...changes, version: draft.version + 1 }
    return draft
  }
  const certificateOf = (id: number, input: CertificateInput) =>
    sampleCertificate({
      id,
      typeCode: input.typeCode,
      typeName: sampleOptions.certificateTypes.find((type) => type.code === input.typeCode)?.name ?? input.typeCode,
      issuer: input.issuer,
      number: input.number || null,
      issuedOn: input.issuedOn,
      expiresOn: input.expiresOn || null,
      replacesCertificateId: input.replacesCertificateId,
    })
  return {
    drafts: {
      options: async () => sampleOptions,
      searchCrew: async () => ({ items: [], hasMore: false }),
      linkableRequests: async () => [],
      start: async (mode, crewId) => (draft = { ...draft, mode, crew: { ...draft.crew, crewId } }),
      get: async () => draft,
      saveStep: async (_id, step, version, values) => {
        if (version !== draft.version) throw new ApiProblem('conflict', 409, 'Changed meanwhile.', { code: 'stale-version' })
        return step === 'crew' ? changed({ purpose: (values.purpose ?? null) as RecordDraft['purpose'], coverage: values.coverage ?? [] }) : changed({})
      },
      discard: async () => undefined,
      addAttachment: async (_id, file, documentTypeId, coverage) =>
        changed({
          attachments: [
            ...draft.attachments,
            {
              id: 50 + draft.attachments.length,
              documentTypeId,
              documentType: 'Laboratory Results',
              sensitivity: 'Clinical',
              coverage: coverage as RecordDraft['attachments'][number]['coverage'],
              fileName: file.name,
              contentType: file.type,
              sizeBytes: file.size,
              uploadedAt: '2026-12-29T02:00:00Z',
            },
          ],
        }),
      removeAttachment: async (_id, attachmentId) => changed({ attachments: draft.attachments.filter((file) => file.id !== attachmentId) }),
      create: async () => ({ entryId: 9, recordNumber: 'CMR-2026-000002', crewId: draft.crew.crewId, createdAt: '2026-12-29T03:00:00Z' }),
    },
    certificates: {
      add: async (_id, input) => changed({ certificates: [...draft.certificates, certificateOf(40 + draft.certificates.length, input)] }),
      change: async (_id, certificateId, _version, input) =>
        changed({ certificates: draft.certificates.map((item) => (item.id === certificateId ? certificateOf(certificateId, input) : item)) }),
      remove: async (_id, certificateId) => changed({ certificates: draft.certificates.filter((item) => item.id !== certificateId) }),
    },
    validation: { check: async () => sampleValidation(draft.certificates.length > 0 ? 'pass' : 'fail') },
    preview: mockCrewRecordServices({ clinical: true }).preview,
  }
}
