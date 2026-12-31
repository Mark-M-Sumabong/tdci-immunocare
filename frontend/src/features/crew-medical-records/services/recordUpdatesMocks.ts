import type { RecordUpdate, UpdateOptions } from '../actions/recordUpdate/types.ts'
import { ApiProblem } from '../../medical-requests/services/http.ts'
import type { RecordUpdateServices } from './index.ts'
import { mockCrewRecordServices, sampleCrew } from './recordsMocks.ts'
import { sampleDraft, sampleOptions, sampleValidation } from './wizardMocks.ts'

// Made-up data for the record updates' tests and demos: one update kept in memory. It keeps the API's rules the screens
// rely on: a stale version is refused, every change raises it, and without `apply-update` an update waits for approval.

const crew = sampleDraft().crew

export function sampleUpdateOptions(changes: Partial<UpdateOptions> = {}): UpdateOptions {
  return {
    crew,
    draftId: null,
    types: ['update', 'add', 'correct', 'end-use'],
    records: [
      { kind: 'certificate', id: 11, name: 'Medical Certificate', recordNumber: null, number: 'SAMPLE-1', date: '2026-01-05', expiresOn: '2027-01-05', status: 'expiring', types: ['update', 'correct', 'end-use'], pending: false },
      { kind: 'certificate', id: 12, name: 'Vaccination / Immunization', recordNumber: null, number: null, date: '2026-02-01', expiresOn: null, status: 'valid', types: ['update', 'correct', 'end-use'], pending: true },
      { kind: 'examination', id: 1, name: null, recordNumber: 'CMR-2026-000001', number: null, date: '2026-01-04', expiresOn: null, status: null, types: ['correct'], pending: false },
    ],
    reasons: [{ code: 'renewal', name: 'Certificate renewed' }],
    priorities: ['normal', 'deployment-readiness', 'urgent'],
    deployments: [{ id: 6, vessel: 'MV Sample Horizon', assignment: 'joining', joiningDate: '2027-02-01' }],
    openRequest: null,
    appliesDirectly: false,
    recent: [],
    form: sampleOptions,
    ...changes,
  }
}

const field = (name: string, current: string | null, updated: string | null, editable = true) => ({ field: name, current, updated, changed: current !== updated, editable })

/** A newer medical certificate, filled in, with its file. */
export function sampleUpdate(changes: Partial<RecordUpdate> = {}): RecordUpdate {
  return {
    id: 21,
    version: 3,
    status: 'draft',
    number: null,
    type: 'update',
    crew,
    subject: { kind: 'certificate', id: 11, name: 'Medical Certificate', recordNumber: null },
    reasonCode: 'renewal',
    reasonName: 'Certificate renewed',
    neededBy: '2027-01-10',
    priority: 'normal',
    deployment: null,
    closesRequest: false,
    fields: [
      field('certificateType', 'MEDICAL_CERTIFICATE', 'MEDICAL_CERTIFICATE', false),
      field('issuer', 'Sample Clinic', 'Sample Clinic'),
      field('number', 'SAMPLE-1', 'SAMPLE-2'),
      field('issuedOn', '2026-01-05', '2026-12-20'),
      field('expiresOn', '2027-01-05', '2027-12-20'),
      field('document', 'on-file', 'new-file'),
      field('remarks', null, null),
    ],
    clinicId: null,
    documents: [{ id: 41, ofCertificate: true, documentTypeId: 3, documentType: 'Medical Certificate', fileName: 'sample.pdf', contentType: 'application/pdf', sizeBytes: 2048, uploadedAt: '2026-12-29T02:00:00Z' }],
    requirements: [{ code: 'certificate-file', documentTypes: [], uploaded: true }],
    validation: sampleValidation(),
    needsApproval: true,
    stale: false,
    createdByName: 'Robin Example',
    submittedAt: null,
    closedAt: null,
    closedByName: null,
    approval: null,
    verifiedByName: null,
    recordNumber: null,
    crewStatus: sampleCrew[1],
    readinessReason: 'restrictions',
    nextReview: null,
    canEdit: true,
    canWithdraw: false,
    ...changes,
  }
}

/** The same update once submitted. */
export function sampleSubmitted(status: 'pending-approval' | 'applied' | 'rejected' = 'pending-approval', changes: Partial<RecordUpdate> = {}): RecordUpdate {
  const closed = status === 'pending-approval' ? null : '2026-12-29T04:00:00Z'
  return sampleUpdate({
    status,
    number: 'MRU-2026-000123',
    needsApproval: null,
    canEdit: false,
    canWithdraw: status === 'pending-approval',
    submittedAt: '2026-12-29T03:00:00Z',
    closedAt: closed,
    validation: closed ? null : sampleValidation(),
    recordNumber: status === 'applied' ? 'CMR-2026-000009' : null,
    approval: {
      dueAt: closed ? null : '2026-12-31T03:00:00Z',
      overdue: false,
      canDecide: false,
      decision: status === 'applied' ? 'approved' : status === 'rejected' ? 'rejected' : null,
      decidedByName: closed ? 'Sam Sample' : null,
      decidedAt: closed,
      reasonCode: status === 'rejected' ? 'document-unclear' : null,
      reasonName: status === 'rejected' ? 'Document unclear' : null,
      note: null,
    },
    verifiedByName: status === 'applied' ? 'Sam Sample' : null,
    ...changes,
  })
}

export function mockRecordUpdateServices(initial: RecordUpdate = sampleUpdate()): RecordUpdateServices {
  let update = initial
  const changed = async (changes: Partial<RecordUpdate>) => (update = { ...update, ...changes, version: update.version + 1 })
  const guarded = (version: number, changes: Partial<RecordUpdate>) => {
    if (version !== update.version) return Promise.reject(new ApiProblem('conflict', 409, 'Changed meanwhile.', { code: 'stale-version' }))
    return changed(changes)
  }
  return {
    updates: {
      options: async () => sampleUpdateOptions({ draftId: update.status === 'draft' ? update.id : null }),
      start: async () => update,
      get: async () => update,
      saveStep: (_id, step, version, values) => guarded(version, step === 'request' ? { neededBy: values.neededBy ?? null } : {}),
      discard: async () => undefined,
      addDocument: async (_id, file) => changed({ documents: [...update.documents, { ...update.documents[0], id: 50 + update.documents.length, ofCertificate: false, fileName: file.name }] }),
      removeDocument: async (_id, documentId) => changed({ documents: update.documents.filter((item) => item.id !== documentId) }),
      document: async () => new Blob(['%PDF-'], { type: 'application/pdf' }),
      submit: async (_id, version) => {
        const status = update.needsApproval === false ? 'applied' : 'pending-approval'
        await guarded(version, sampleSubmitted(status))
        return { id: update.id, number: 'MRU-2026-000123', status }
      },
      withdraw: (_id, version) => guarded(version, { status: 'withdrawn', canWithdraw: false }),
      approve: (_id, version) => guarded(version, sampleSubmitted('applied')),
      reject: (_id, version) => guarded(version, sampleSubmitted('rejected')),
      approvals: async () => ({ pending: 0, items: [], rejectionReasons: [{ code: 'document-unclear', name: 'Document unclear' }] }),
      setNextReview: async (_crewId, date, version) => ({ date, due: false, version: (version ?? 0) + 1 }),
    },
    preview: mockCrewRecordServices({ clinical: true }).preview,
  }
}
