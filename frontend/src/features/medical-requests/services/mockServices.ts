import type {
  CoverageDefault,
  CrewOption,
  DeploymentOption,
  DraftInput,
  DraftSaved,
  DraftView,
  LookupOption,
  PackageDetails,
  PackageRecommendation,
  Recommendation,
  ServiceCoverageInput,
  ServiceTypeOption,
} from '../types/medicalRequest.ts'
import { ApiProblem } from './http.ts'
import type { MedicalRequestServices } from './index.ts'

type StoredDraft = {
  saved: DraftSaved
  input: DraftInput
  serviceCoverage: ServiceCoverageInput
  createdAt: string
  modifiedAt: string | null
}

const NO_SERVICE_COVERAGE: ServiceCoverageInput = {
  serviceTypeIds: [],
  otherServiceText: null,
  packageId: null,
  coverageType: null,
  companySharePercent: null,
}

/**
 * In-memory stand-ins for the Create Medical Request API, for tests and for building screens without the API. The
 * data is fictional. Drafts get real-looking request numbers, versions go up on each save, and a PUT with an old
 * version is refused with the same 'stale-version' conflict as the API. Step 2 is stored as sent (the mocks don't
 * repeat the API's validation); the policy default is Company Covered, as for the demo client.
 */
export function mockServices(options: { delayMs?: number; crew?: CrewOption[] } = {}): MedicalRequestServices {
  const delayMs = options.delayMs ?? 0
  const crew = options.crew ?? MOCK_CREW
  const drafts = new Map<number, StoredDraft>()
  let nextId = 1000
  let nextNumber = 1

  const wait = async <T>(value: () => T, signal?: AbortSignal): Promise<T> => {
    if (delayMs > 0) {
      await new Promise((resolve) => setTimeout(resolve, delayMs))
    }
    signal?.throwIfAborted()
    return value()
  }

  const stored = (id: number): StoredDraft => {
    const draft = drafts.get(id)
    if (!draft) {
      throw new ApiProblem('not-found', 404, 'This draft is not available.')
    }
    return draft
  }

  const checkVersion = (draft: StoredDraft, version: number) => {
    if (draft.saved.version !== version) {
      throw new ApiProblem('conflict', 409, 'This draft was changed since you opened it. Reload it to see the latest version.', {
        conflictCode: 'stale-version',
      })
    }
  }

  const view = (id: number): DraftView => {
    const { saved, input, serviceCoverage, createdAt, modifiedAt } = stored(id)
    const member = crew.find((c) => c.id === input.crewMemberId)
    const deployment = MOCK_DEPLOYMENTS.find((d) => d.id === input.deploymentId) ?? null
    const pkg = MOCK_PACKAGES.find((p) => p.id === serviceCoverage.packageId) ?? null
    const services = MOCK_SERVICE_TYPES.filter((s) => serviceCoverage.serviceTypeIds.includes(s.id))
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
      createdAt,
      modifiedAt,
      services: services.map((s) => ({ serviceTypeId: s.id, code: s.code, name: s.name })),
      otherServiceText: serviceCoverage.otherServiceText,
      package: pkg && { id: pkg.id, name: pkg.name },
      coverageType: serviceCoverage.coverageType,
      companySharePercent: serviceCoverage.companySharePercent,
      coverageOverriddenFromPolicy: serviceCoverage.coverageType !== null && serviceCoverage.coverageType !== 'CompanyCovered',
      serviceCoverageComplete: services.length > 0 && serviceCoverage.coverageType !== null,
    }
  }

  const visible = (crewMemberId: number, purposeId: number) => {
    if (!crew.some((c) => c.id === crewMemberId) || !MOCK_PURPOSES.some((p) => p.id === purposeId)) {
      throw new ApiProblem('not-found', 404, 'The crew member or purpose is not available.')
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
      serviceTypes: (signal) => wait(() => MOCK_SERVICE_TYPES, signal),
      packages: (serviceTypeIds, purposeId, signal) =>
        wait(
          () =>
            MOCK_PACKAGES.filter(
              (p) => (p.purposeId === null || p.purposeId === purposeId) && p.serviceTypeIds.every((id) => serviceTypeIds.includes(id)),
            ).map(({ id, code, name, serviceTypeIds: ids }) => ({ id, code, name, serviceTypeIds: ids })),
          signal,
        ),
      packageDetails: (packageId, signal) =>
        wait(() => {
          const pkg = MOCK_PACKAGES.find((p) => p.id === packageId)
          if (!pkg) {
            throw new ApiProblem('not-found', 404, 'This package is not available.')
          }
          return pkg
        }, signal),
      coverageDefault: (crewMemberId, purposeId, signal) =>
        wait(() => {
          visible(crewMemberId, purposeId)
          return MOCK_COVERAGE_DEFAULT
        }, signal),
    },
    recommendations: {
      get: (crewMemberId, purposeId, signal) =>
        wait(() => {
          visible(crewMemberId, purposeId)
          return MOCK_RECOMMENDATION
        }, signal),
      package: (crewMemberId, purposeId, _deploymentId, signal) =>
        wait(() => {
          visible(crewMemberId, purposeId)
          return MOCK_PURPOSES.find((p) => p.id === purposeId)?.code === 'PEME' ? MOCK_PACKAGE_RECOMMENDATION : NO_PACKAGE_RECOMMENDATION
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
          drafts.set(saved.id, { saved, input, serviceCoverage: NO_SERVICE_COVERAGE, createdAt: new Date().toISOString(), modifiedAt: null })
          return saved
        }, signal),
      update: (id, input, version, signal) =>
        wait(() => {
          const draft = stored(id)
          checkVersion(draft, version)
          const saved = { ...draft.saved, version: version + 1 }
          drafts.set(id, { ...draft, saved, input, modifiedAt: new Date().toISOString() })
          return saved
        }, signal),
      updateServiceCoverage: (id, input, _mode, version, signal) =>
        wait(() => {
          const draft = stored(id)
          checkVersion(draft, version)
          const saved = { ...draft.saved, version: version + 1 }
          drafts.set(id, { ...draft, saved, serviceCoverage: input, modifiedAt: new Date().toISOString() })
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

const MOCK_SERVICE_TYPES: ServiceTypeOption[] = [
  { id: 1, code: 'PEME', name: 'PEME', description: 'Pre-Employment Medical Examination', requiresOtherText: false },
  { id: 2, code: 'FIT-TO-WORK', name: 'Fit to Work', description: 'Return to Work / Fitness Check', requiresOtherText: false },
  { id: 3, code: 'PERIODIC', name: 'Periodic Medical', description: 'Annual / Regular', requiresOtherText: false },
  { id: 4, code: 'VACCINATION', name: 'Vaccination', description: 'Immunization', requiresOtherText: false },
  { id: 5, code: 'DIAGNOSTIC', name: 'Diagnostic Tests', description: 'X-ray, ECG, Lab, etc.', requiresOtherText: false },
  { id: 6, code: 'OTHER', name: 'Other Medical', description: 'Specify', requiresOtherText: true },
]

const PEME_PACKAGE_NAME = 'Standard PEME Package – Seafarer (STCW / Flag State Compliant)'

const MOCK_PACKAGES: PackageDetails[] = [
  {
    id: 3,
    code: 'PEME-SEAFARER-STD',
    name: PEME_PACKAGE_NAME,
    description: null,
    purposeId: 1,
    serviceTypeIds: [1],
    inclusions: [
      { name: 'Medical History & Physical Exam', conditional: false },
      { name: 'Laboratory Tests (CBC, Urinalysis, etc.)', conditional: false },
      { name: 'Chest X-ray', conditional: false },
      { name: 'ECG', conditional: false },
      { name: 'Vision & Hearing Test', conditional: false },
      { name: 'Drug & Alcohol Test', conditional: true },
      { name: 'Seafarer Medical Certificate (STCW / Flag State)', conditional: false },
      { name: 'Digital Results to ImmunoCare', conditional: false },
    ],
  },
]

const MOCK_COVERAGE_DEFAULT: CoverageDefault = { coverageType: 'CompanyCovered', companySharePercent: null, source: 'client' }

const MOCK_PACKAGE_RECOMMENDATION: PackageRecommendation = {
  package: { id: 3, name: PEME_PACKAGE_NAME },
  serviceTypeIds: [1],
  explanation: 'This package meets STCW and common flag state requirements for your deployment type.',
  highlights: [
    { code: 'compliant', text: 'Complete and compliant for seafarer onboarding' },
    { code: 'turnaround', text: 'Typical turnaround: 2–4 working days' },
    { code: 'coverage', text: 'Covers required exams, tests and certification' },
  ],
}

const NO_PACKAGE_RECOMMENDATION: PackageRecommendation = { package: null, serviceTypeIds: [], explanation: null, highlights: [] }
