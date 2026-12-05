import type {
  CrewOption,
  DeploymentOption,
  DraftInput,
  DraftSaved,
  DraftView,
  LookupOption,
  Recommendation,
} from '../types/medicalRequest.ts'
import { ApiProblem } from './http.ts'
import type { MedicalRequestServices } from './index.ts'

/**
 * In-memory stand-ins for the Create Medical Request API, for tests and for building screens without the API. The
 * data is fictional. Drafts get real-looking request numbers, versions go up on each save, and a PUT with an old
 * version is refused with the same 'stale-version' conflict as the API.
 */
export function mockServices(options: { delayMs?: number; crew?: CrewOption[] } = {}): MedicalRequestServices {
  const delayMs = options.delayMs ?? 0
  const crew = options.crew ?? MOCK_CREW
  const drafts = new Map<number, { saved: DraftSaved; input: DraftInput; createdAt: string; modifiedAt: string | null }>()
  let nextId = 1000
  let nextNumber = 1

  const wait = async <T>(value: () => T, signal?: AbortSignal): Promise<T> => {
    if (delayMs > 0) {
      await new Promise((resolve) => setTimeout(resolve, delayMs))
    }
    signal?.throwIfAborted()
    return value()
  }

  const view = (id: number): DraftView => {
    const stored = drafts.get(id)
    if (!stored) {
      throw new ApiProblem('not-found', 404, 'This draft is not available.')
    }
    const { saved, input } = stored
    const member = crew.find((c) => c.id === input.crewMemberId)
    const deployment = MOCK_DEPLOYMENTS.find((d) => d.id === input.deploymentId) ?? null
    return {
      ...saved,
      requestType: input.requestType ?? 'MedicalService',
      requestTypeOtherText: input.requestTypeOtherText,
      crewMember: { id: input.crewMemberId ?? 0, displayName: member?.displayName ?? '' },
      purpose: named(MOCK_PURPOSES, input.purposeId),
      deployment: deployment && {
        id: deployment.id,
        vesselName: deployment.vesselName,
        joiningDate: deployment.joiningDate,
        status: deployment.status,
        label: deployment.label,
      },
      priority: input.priority ?? 'Standard',
      requestingUnit: named(MOCK_UNITS, input.requestingUnitId),
      targetCompletionDate: input.targetCompletionDate ?? '',
      remarks: input.remarks,
      createdAt: stored.createdAt,
      modifiedAt: stored.modifiedAt,
    }
  }

  return {
    crew: {
      search: (text, page, signal) =>
        wait(() => {
          const needle = text.trim().toLowerCase()
          const matches = crew.filter((c) =>
            [c.familyName, c.givenName, c.employeeNumber].some((value) => value.toLowerCase().includes(needle)),
          )
          const pageSize = 20
          const items = matches.slice((page - 1) * pageSize, page * pageSize)
          return { items, page, pageSize, hasMore: matches.length > page * pageSize }
        }, signal),
    },
    lookups: {
      purposes: (signal) => wait(() => MOCK_PURPOSES, signal),
      requestingUnits: (signal) => wait(() => MOCK_UNITS, signal),
      deployments: (crewMemberId, signal) => wait(() => MOCK_DEPLOYMENTS.filter((d) => d.crewMemberId === crewMemberId), signal),
    },
    recommendations: {
      get: (crewMemberId, purposeId, signal) =>
        wait(() => {
          if (!crew.some((c) => c.id === crewMemberId) || !MOCK_PURPOSES.some((p) => p.id === purposeId)) {
            throw new ApiProblem('not-found', 404, 'The crew member or purpose is not available.')
          }
          return MOCK_RECOMMENDATION
        }, signal),
    },
    drafts: {
      create: (input, signal) =>
        wait(() => {
          const saved: DraftSaved = {
            id: nextId++,
            requestNumber: `MR-2026-${String(nextNumber++).padStart(6, '0')}`,
            status: 'Draft',
            version: 1,
          }
          drafts.set(saved.id, { saved, input, createdAt: new Date().toISOString(), modifiedAt: null })
          return saved
        }, signal),
      update: (id, input, version, signal) =>
        wait(() => {
          const stored = drafts.get(id)
          if (!stored) {
            throw new ApiProblem('not-found', 404, 'This draft is not available.')
          }
          if (stored.saved.version !== version) {
            throw new ApiProblem('conflict', 409, 'This draft was changed since you opened it. Reload it to see the latest version.', {
              conflictCode: 'stale-version',
            })
          }
          const saved = { ...stored.saved, version: version + 1 }
          drafts.set(id, { ...stored, saved, input, modifiedAt: new Date().toISOString() })
          return saved
        }, signal),
      get: (id, signal) => wait(() => view(id), signal),
    },
  }
}

function named(options: LookupOption[], id: number | null) {
  const found = options.find((o) => o.id === id)
  return { id: id ?? 0, name: found?.name ?? '' }
}

const MOCK_CREW: CrewOption[] = [
  { id: 458, employeeNumber: 'CRW-01458', familyName: 'Santos', givenName: 'Jhiron', position: 'Able Seaman', displayName: 'Santos, Jhiron (Crew ID: CRW-01458)' },
  { id: 459, employeeNumber: 'CRW-01459', familyName: 'Reyes', givenName: 'Ana', position: 'Second Officer', displayName: 'Reyes, Ana (Crew ID: CRW-01459)' },
  { id: 460, employeeNumber: 'CRW-01460', familyName: 'Dela Cruz', givenName: 'Mark', position: 'Chief Cook', displayName: 'Dela Cruz, Mark (Crew ID: CRW-01460)' },
]

const MOCK_PURPOSES: LookupOption[] = [
  { id: 1, code: 'PEME', name: 'PEME (Pre-Employment Medical Examination)' },
  { id: 2, code: 'FIT-TO-WORK', name: 'Fit-to-Work Clearance' },
  { id: 3, code: 'PERIODIC', name: 'Periodic Medical Examination' },
  { id: 4, code: 'VACCINATION', name: 'Vaccination / Immunization' },
  { id: 5, code: 'DIAGNOSTIC', name: 'Diagnostic Tests' },
  { id: 6, code: 'OTHER', name: 'Other Medical Service' },
]

const MOCK_UNITS: LookupOption[] = [
  { id: 1, code: 'HR-MANNING', name: 'HR – Manning & Deployment' },
  { id: 2, code: 'CREWING-OPS', name: 'Crewing Operations' },
  { id: 3, code: 'MEDICAL', name: 'Medical Department' },
  { id: 4, code: 'FLEET-PERSONNEL', name: 'Fleet Personnel' },
]

const MOCK_DEPLOYMENTS: (DeploymentOption & { crewMemberId: number })[] = [
  { id: 31, crewMemberId: 458, vesselName: 'MV Ocean Star', position: 'Able Seaman', joiningDate: '2026-03-15', status: 'Planned', label: 'MV Ocean Star / Joining – Mar 15, 2026' },
  { id: 32, crewMemberId: 459, vesselName: 'MV Pacific Dawn', position: 'Second Officer', joiningDate: '2026-11-02', status: 'Onboard', label: 'MV Pacific Dawn / Onboard since – Nov 2, 2026' },
]

const MOCK_RECOMMENDATION: Recommendation = {
  basis: 'Recommended based on company & flag state requirements',
  items: [
    { code: 'procedures', text: 'Required PEME procedures and tests' },
    { code: 'coverage', text: 'Coverage & entitlement (Company Policy)' },
    { code: 'clinics', text: 'Suggested accredited clinics (nearest to crew)' },
    { code: 'turnaround', text: 'Estimated turnaround time: 2–4 working days' },
  ],
  packageAvailable: false,
}
