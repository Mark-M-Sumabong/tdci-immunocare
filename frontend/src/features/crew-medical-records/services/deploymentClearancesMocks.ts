import type { Clearance, ClearanceChecks, ClearanceReadiness, ClearanceValues, Verification } from '../actions/deploymentClearance/types.ts'
import { ApiProblem } from '../../medical-requests/services/http.ts'
import type { DeploymentClearancesService } from './deploymentClearances.ts'
import { sampleCrew } from './recordsMocks.ts'

// Made-up data for the deployment clearances' tests and demos. Like the API, nothing is issued before the chosen officer
// approved it, and the officer can't be the author.

const NOW = '2026-12-31T02:00:00Z'
const [ana] = sampleCrew
const NO_ACTIONS: Clearance['actions'] = { edit: false, withdraw: false, decide: false, issue: false, download: false, notify: false, revoke: false, replace: false }
export const sampleOfficer = { id: 6, name: 'Omar Officer', title: 'Company Medical Officer' }

export function sampleChecks(changes: Partial<ClearanceChecks> = {}): ClearanceChecks {
  const line = { issuedOn: '2026-01-10', required: true, critical: true, toBeConfirmed: false, clinical: null }
  return {
    ready: true,
    withRestrictions: false,
    reason: 'ready',
    certificatesValidUntil: '2027-08-01',
    checks: [
      { ...line, typeCode: 'MEDICAL_CERTIFICATE', typeName: 'Medical Certificate', status: 'valid', expiresOn: '2027-08-01' },
      { ...line, typeCode: 'DRUG_ALCOHOL_TEST', typeName: 'Drug & Alcohol Test', status: 'expiring', expiresOn: '2027-08-15', critical: false },
    ],
    ...changes,
  }
}

export function sampleReadiness(changes: Partial<ClearanceReadiness> = {}): ClearanceReadiness {
  return {
    crew: ana,
    readiness: sampleChecks(),
    restrictions: null,
    today: '2026-12-31',
    maxMonths: 12,
    deploymentTypes: ['crew-change-onboarding', 'vessel-transfer', 'contract-extension', 'other'],
    deployments: [{ id: 3, vessel: 'MV Sample Horizon', assignment: 'joining', joiningDate: '2027-01-15' }],
    approvers: [sampleOfficer],
    open: null,
    recent: [],
    ...changes,
  }
}

export function sampleClearance(changes: Partial<Clearance> = {}): Clearance {
  return {
    id: 12,
    version: 1,
    status: 'draft',
    validity: null,
    companyName: 'Sample Maritime',
    crew: ana,
    deploymentId: 3,
    deploymentType: 'crew-change-onboarding',
    vessel: 'MV Sample Horizon',
    position: ana.rank,
    joinDate: '2027-01-15',
    endDate: null,
    validFrom: '2026-12-31',
    validUntil: '2027-08-01',
    withRestrictions: false,
    restrictions: null,
    readiness: sampleChecks(),
    latestValidUntil: '2027-08-01',
    approval: { officerId: 6, officerName: sampleOfficer.name, officerTitle: sampleOfficer.title, available: true, dueAt: null, overdue: false, decision: null, decidedAt: null, reasonName: null, note: null },
    createdByName: 'Robin Example',
    createdAt: NOW,
    submittedAt: null,
    number: null,
    verificationCode: null,
    issuedAt: null,
    issuedByName: null,
    notified: null,
    revoked: null,
    replacesId: null,
    actions: { ...NO_ACTIONS, edit: true, withdraw: true },
    ...changes,
  }
}

const decided = (decision: 'approved' | 'rejected', reasonName: string | null = null) => ({ ...sampleClearance().approval!, dueAt: NOW, decision, decidedAt: NOW, reasonName })
const issuedFields = { number: 'DCL-2026-000012', verificationCode: 'SAMP-LE00-CODE-0000', issuedAt: NOW, issuedByName: 'Robin Example', readiness: null, latestValidUntil: null }

/** The same clearance further on, as its author sees it; `decide` is what its officer sees. */
export const sampleStages = {
  pending: () => sampleClearance({ status: 'pending-approval', submittedAt: NOW, approval: { ...sampleClearance().approval!, dueAt: NOW }, actions: { ...NO_ACTIONS, withdraw: true } }),
  approved: () => sampleClearance({ status: 'approved', submittedAt: NOW, approval: decided('approved'), actions: { ...NO_ACTIONS, withdraw: true, issue: true } }),
  issued: () =>
    sampleClearance({ status: 'issued', validity: 'valid', submittedAt: NOW, approval: decided('approved'), ...issuedFields, actions: { ...NO_ACTIONS, download: true, notify: true, revoke: true, replace: true } }),
  rejected: () => sampleClearance({ status: 'rejected', submittedAt: NOW, approval: decided('rejected', 'Information missing'), readiness: null, actions: NO_ACTIONS }),
  revoked: () =>
    sampleClearance({
      status: 'revoked',
      validity: 'revoked',
      submittedAt: NOW,
      approval: decided('approved'),
      ...issuedFields,
      revoked: { at: NOW, byName: 'Dina Doctor', reasonCode: 'medical-status-changed', reasonName: 'Medical status changed', note: null },
      actions: NO_ACTIONS,
    }),
}

export const sampleVerification = (changes: Partial<Verification> = {}): Verification => ({
  kind: 'clearance',
  number: 'DCL-2026-000012',
  validity: 'valid',
  employeeNumber: ana.employeeNumber,
  crewName: ana.name,
  vessel: 'MV Sample Horizon',
  validFrom: '2026-12-31',
  validUntil: '2027-08-01',
  issuedAt: NOW,
  ...changes,
})

/** One crew member's clearance; `as: 'officer'` answers like the API does for the chosen officer. */
export function mockDeploymentClearancesService({ as = 'author' }: { as?: 'author' | 'officer' } = {}): DeploymentClearancesService {
  let current: Clearance | null = null
  const find = () => {
    if (!current) throw new ApiProblem('not-found', 404, 'Not found.')
    return current
  }
  const move = (version: number, from: Clearance['status'], next: Clearance): Clearance => {
    const now = find()
    if (now.version !== version) throw new ApiProblem('conflict', 409, 'Changed.', { code: 'stale-version' })
    if (now.status !== from) throw new ApiProblem('conflict', 409, 'Closed.', { code: from === 'approved' ? 'not-approved' : 'clearance-closed' })
    current = { ...next, id: now.id, version: version + 1 }
    return current
  }
  const applied = ({ approverId, deploymentType, ...values }: ClearanceValues, version: number): Clearance => ({
    ...sampleClearance(),
    ...values,
    version,
    deploymentType: deploymentType ?? 'other',
    ...(values.deploymentId ? { vessel: 'MV Sample Horizon', joinDate: '2027-01-15' } : {}),
    approval: approverId ? sampleClearance().approval : null,
  })
  const officer = () => {
    if (as !== 'officer') throw new ApiProblem('forbidden', 403, 'Refused.', { code: 'own-request' })
  }
  return {
    readiness: async () => sampleReadiness({ open: current?.status === 'draft' ? { id: current.id, status: 'draft', mine: true, createdByName: 'Robin Example' } : null }),
    start: async (_crewId, values) => (current ??= applied(values, 1)),
    get: async () => find(),
    save: async (_id, values) => (current = applied(values, find().version + 1)),
    submit: async (_id, version) => move(version, 'draft', sampleStages.pending()),
    withdraw: async (_id, version) => move(version, find().status, sampleClearance({ status: 'withdrawn', readiness: null, actions: NO_ACTIONS })),
    approve: async (_id, version) => {
      officer()
      return move(version, 'pending-approval', sampleStages.approved())
    },
    reject: async (_id, version) => {
      officer()
      return move(version, 'pending-approval', sampleStages.rejected())
    },
    issue: async (_id, version) => move(version, 'approved', sampleStages.issued()),
    revoke: async (_id, version) => move(version, 'issued', sampleStages.revoked()),
    notify: async () => {
      current = { ...find(), notified: NOW, actions: { ...find().actions, notify: false } }
      return 2
    },
    pdf: async (_id, number) => ({ blob: new Blob(['%PDF-'], { type: 'application/pdf' }), fileName: `${number}.pdf` }),
    approvals: async () => ({ pending: 0, items: [] }),
    reasons: async () => ({ rejectionReasons: [{ code: 'other', name: 'Other' }], revocationReasons: [{ code: 'other', name: 'Other' }] }),
    verify: async () => sampleVerification(),
    verification: async () => sampleVerification(),
  }
}
