import type {
  ClinicDetails,
  ClinicScheduleInput,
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
  ScheduleRecommendation,
  ServiceCoverageInput,
  ServiceTypeOption,
} from '../types/medicalRequest.ts'
import { ApiProblem } from './http.ts'
import type { MedicalRequestServices } from './index.ts'

type StoredDraft = {
  saved: DraftSaved
  input: DraftInput
  serviceCoverage: ServiceCoverageInput
  clinicSchedule: ClinicScheduleInput
  createdAt: string
  modifiedAt: string | null
}

const NO_CLINIC_SCHEDULE: ClinicScheduleInput = {
  clinicId: null,
  appointmentDate: null,
  appointmentStartTime: null,
  scheduleWarningsAcknowledged: false,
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
 * repeat the API's validation); the policy default is Company Covered, as for the demo client. Step 3's clinics are
 * open Monday to Saturday, 08:00–12:00 and 13:00–17:00 (Saturday mornings only), with 09:00 always full; no warnings.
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
    const { saved, input, serviceCoverage, clinicSchedule, createdAt, modifiedAt } = stored(id)
    const clinic = MOCK_CLINICS.find((c) => c.id === clinicSchedule.clinicId) ?? null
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
      clinic: clinic && { id: clinic.id, name: clinic.name, city: clinic.city },
      appointmentDate: clinicSchedule.appointmentDate,
      appointmentStartTime: clinicSchedule.appointmentStartTime,
      appointmentTimeZoneId: clinicSchedule.appointmentDate && clinic ? clinic.timeZoneId : null,
      scheduleWarningsAcknowledged: false,
      scheduleWarnings: [],
      clinicScheduleComplete: clinic !== null && clinicSchedule.appointmentStartTime !== null,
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
      clinics: (query, signal) =>
        wait(() => {
          const wanted = new Set([...query.serviceTypeIds, ...(MOCK_PACKAGES.find((p) => p.id === query.packageId)?.serviceTypeIds ?? [])])
          const eligible = MOCK_CLINICS.filter((c) => [...wanted].every((id) => c.serviceTypes.some((s) => s.id === id)))
          const needle = query.search.trim().toLowerCase()
          const items = eligible.filter(
            (c) =>
              (query.city === null || c.city === query.city) &&
              (query.accreditation === null || c.accreditations.some((a) => a.code === query.accreditation)) &&
              [c.name, c.city, ...c.accreditations.flatMap((a) => [a.code, a.name])].some((v) => v.toLowerCase().includes(needle)),
          )
          return {
            items: items.map(({ id, name, city, accredited, accreditations, serviceTypes }) => ({ id, name, city, accredited, accreditations, serviceTypes })),
            page: query.page,
            pageSize: 10,
            hasMore: false,
            filters: {
              cities: [...new Set(eligible.map((c) => c.city))].sort(),
              accreditations: [...new Map(eligible.flatMap((c) => c.accreditations).map((a) => [a.code, a])).values()],
            },
          }
        }, signal),
      clinic: (clinicId, signal) => wait(() => mockClinic(clinicId), signal),
      clinicAvailability: (clinicId, month, _draftId, signal) =>
        wait(() => {
          mockClinic(clinicId)
          const today = new Date().toISOString().slice(0, 10)
          const days = []
          for (let day = new Date(`${month}-01T00:00:00Z`); day.toISOString().slice(0, 7) === month; day.setUTCDate(day.getUTCDate() + 1)) {
            const date = day.toISOString().slice(0, 10)
            days.push({ date, status: date < today ? ('past' as const) : day.getUTCDay() === 0 ? ('closed' as const) : ('available' as const) })
          }
          return { month, days }
        }, signal),
      clinicSlots: (clinicId, date, _draftId, signal) =>
        wait(() => {
          mockClinic(clinicId)
          const weekday = new Date(`${date}T00:00:00Z`).getUTCDay()
          const hours = weekday === 0 ? [] : weekday === 6 ? MORNING : [...MORNING, ...AFTERNOON]
          return { date, slots: hours.map((startTime) => ({ startTime, status: startTime === '09:00' ? ('full' as const) : ('available' as const) })) }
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
      schedule: (draftId, signal) =>
        wait((): ScheduleRecommendation => {
          const { clinicSchedule } = stored(draftId)
          const clinic = MOCK_CLINICS[0]
          const suggestion = { clinic: { id: clinic.id, name: clinic.name, city: clinic.city }, date: nextWeekday(), startTime: '08:00', explanation: 'Earliest available slot at an accredited clinic for the selected services.' }
          return clinicSchedule.appointmentStartTime === null
            ? { optimal: false, checks: [], suggestion }
            : {
                optimal: true,
                checks: [
                  { code: 'shortest-wait', ok: true, text: 'Shortest waiting time' },
                  { code: 'accredited-for-services', ok: true, text: 'Accredited for the selected services' },
                  { code: 'within-target', ok: true, text: 'Within target completion date' },
                ],
                suggestion: null,
              }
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
          drafts.set(saved.id, {
            saved,
            input,
            serviceCoverage: NO_SERVICE_COVERAGE,
            clinicSchedule: NO_CLINIC_SCHEDULE,
            createdAt: new Date().toISOString(),
            modifiedAt: null,
          })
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
      updateClinicSchedule: (id, input, _mode, version, signal) =>
        wait(() => {
          const draft = stored(id)
          checkVersion(draft, version)
          const saved = { ...draft.saved, version: version + 1 }
          drafts.set(id, { ...draft, saved, clinicSchedule: input, modifiedAt: new Date().toISOString() })
          return { ...saved, warnings: [] }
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

const MORNING = ['08:00', '08:30', '09:00', '09:30', '10:00', '10:30', '11:00', '11:30']
const AFTERNOON = ['13:00', '13:30', '14:00', '14:30', '15:00', '15:30', '16:00', '16:30']

const MOCK_HOURS = [1, 2, 3, 4, 5].flatMap((dayOfWeek) => [
  { dayOfWeek, opensAt: '08:00', closesAt: '12:00' },
  { dayOfWeek, opensAt: '13:00', closesAt: '17:00' },
]).concat([{ dayOfWeek: 6, opensAt: '08:00', closesAt: '12:00' }])

const DOH = { code: 'DOH', name: 'Department of Health' }
const MARINA = { code: 'MARINA', name: 'Maritime Industry Authority' }
const SERVICES = MOCK_SERVICE_TYPES.filter((s) => !s.requiresOtherText).map(({ id, code, name }) => ({ id, code, name }))

/** Fictional clinics, as the demo seed's sample clinics. */
const MOCK_CLINICS: ClinicDetails[] = [
  {
    id: 7, name: 'HealthFirst Medical Center', city: 'Pasay City', address: '1200 Roxas Boulevard, Pasay City (fictional)', phone: '+63 2 8555 0101',
    email: 'appointments@healthfirst-medical.example', accredited: true, active: true, timeZoneId: 'Asia/Manila', slotLengthMinutes: 30,
    accreditations: [DOH, MARINA], serviceTypes: SERVICES, hours: MOCK_HOURS,
  },
  {
    id: 8, name: 'MetroHealth Diagnostic Center', city: 'Parañaque City', address: '45 Ninoy Aquino Avenue, Parañaque City (fictional)', phone: '+63 2 8555 0303',
    email: 'bookings@metrohealth-diagnostic.example', accredited: true, active: true, timeZoneId: 'Asia/Manila', slotLengthMinutes: 30,
    accreditations: [DOH, MARINA], serviceTypes: SERVICES.filter((s) => ['PEME', 'PERIODIC', 'DIAGNOSTIC'].includes(s.code)), hours: MOCK_HOURS,
  },
  {
    id: 9, name: 'WellCare Family Medical Clinic', city: 'Makati City', address: '88 Paseo de Roxas, Makati City (fictional)', phone: '+63 2 8555 0202',
    email: 'frontdesk@wellcare-family.example', accredited: true, active: true, timeZoneId: 'Asia/Manila', slotLengthMinutes: 30,
    accreditations: [DOH], serviceTypes: SERVICES.filter((s) => s.code !== 'PEME'), hours: MOCK_HOURS,
  },
]

function mockClinic(clinicId: number): ClinicDetails {
  const clinic = MOCK_CLINICS.find((c) => c.id === clinicId)
  if (!clinic) {
    throw new ApiProblem('not-found', 404, 'This clinic is not available.')
  }
  return clinic
}

/** The next Monday to Friday after today, "yyyy-MM-dd". */
function nextWeekday(): string {
  const day = new Date()
  do {
    day.setUTCDate(day.getUTCDate() + 1)
  } while (day.getUTCDay() === 0 || day.getUTCDay() === 6)
  return day.toISOString().slice(0, 10)
}
