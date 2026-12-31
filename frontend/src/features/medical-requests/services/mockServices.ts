import type {
  AttachmentView,
  ClinicDetails,
  ClinicScheduleInput,
  CoverageDefault,
  CrewOption,
  DeploymentOption,
  DocumentTypeOption,
  DraftInput,
  DraftSaved,
  DraftView,
  LookupOption,
  PackageDetails,
  PackageRecommendation,
  Readiness,
  ReadinessRule,
  ReadinessSnapshot,
  Recommendation,
  RequiredDocuments,
  ScheduleRecommendation,
  ServiceCoverageInput,
  ServiceTypeOption,
  SubmissionConfirmation,
  SubmissionResult,
} from '../types/medicalRequest.ts'
import { ApiProblem } from './http.ts'
import type { MedicalRequestServices } from './index.ts'

type StoredDraft = {
  saved: DraftSaved
  input: DraftInput
  serviceCoverage: ServiceCoverageInput
  clinicSchedule: ClinicScheduleInput
  /** With the file's bytes, and the name and size standing in for the API's SHA-256 duplicate check. */
  attachments: { view: AttachmentView; blob: Blob; fingerprint: string }[]
  createdAt: string
  modifiedAt: string | null
  /** Set once submitted: every draft call then answers 409 not-a-draft, as the API does. */
  submission?: { result: SubmissionResult; idempotencyKey: string }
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
 * Step 4's uploads are checked by the browser's type and the file's size (the API reads the content); the PEME
 * package requires four document types, and readiness checks that Steps 1–3 are filled in and those are attached.
 */
export function mockServices(options: { delayMs?: number; crew?: CrewOption[] } = {}): MedicalRequestServices {
  const delayMs = options.delayMs ?? 0
  const crew = options.crew ?? MOCK_CREW
  const drafts = new Map<number, StoredDraft>()
  let nextId = 1000
  let nextNumber = 1
  let nextAttachmentId = 1
  let nextSubmissionNumber = 1

  const wait = async <T>(value: () => T, signal?: AbortSignal): Promise<T> => {
    if (delayMs > 0) {
      await new Promise((resolve) => setTimeout(resolve, delayMs))
    }
    signal?.throwIfAborted()
    return value()
  }

  const found = (id: number): StoredDraft => {
    const draft = drafts.get(id)
    if (!draft) {
      throw new ApiProblem('not-found', 404, 'This draft is not available.')
    }
    return draft
  }

  /** A draft; a submitted one answers 409 not-a-draft with its reference, like the API (section 14.12). */
  const stored = (id: number): StoredDraft => {
    const draft = found(id)
    if (draft.submission) {
      throw new ApiProblem('conflict', 409, 'This request has already been submitted, so it can no longer be changed as a draft.', {
        conflictCode: 'not-a-draft',
        code: 'not-a-draft',
        submitted: { id, status: draft.submission.result.status },
      })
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

  const view = (id: number): DraftView => viewOf(stored(id))

  const viewOf = (draft: StoredDraft): DraftView => {
    const { saved, input, serviceCoverage, clinicSchedule, createdAt, modifiedAt } = draft
    const clinic = MOCK_CLINICS.find((c) => c.id === clinicSchedule.clinicId) ?? null
    const member = crew.find((c) => c.id === input.crewMemberId)
    const deployment = MOCK_DEPLOYMENTS.find((d) => d.id === input.deploymentId) ?? null
    const pkg = MOCK_PACKAGES.find((p) => p.id === serviceCoverage.packageId) ?? null
    const services = MOCK_SERVICE_TYPES.filter((s) => serviceCoverage.serviceTypeIds.includes(s.id))
    return {
      ...saved,
      requestType: input.requestType ?? 'MedicalService',
      requestTypeOtherText: input.requestTypeOtherText,
      crewMember: { id: input.crewMemberId ?? 0, displayName: member?.displayName ?? '', employeeNumber: member?.employeeNumber ?? null },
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
      reopenedFromNumber: null,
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
      attachments: draft.attachments.map((a) => a.view),
      requiredDocuments: requiredDocuments(saved.id),
      reviewAttachComplete: readiness(saved.id, input.remarks).ready,
    }
  }

  const requiredDocuments = (id: number): RequiredDocuments => {
    const { serviceCoverage, attachments } = found(id)
    const pkg = MOCK_PACKAGES.find((p) => p.id === serviceCoverage.packageId)
    const types = pkg?.name === PEME_PACKAGE_NAME ? MOCK_DOCUMENT_TYPES.filter((t) => t.code !== 'OTHER') : []
    const required = types.map((documentType) => ({
      documentType,
      attached: attachments.some((a) => a.view.includeInRequest && a.view.documentType.id === documentType.id),
    }))
    return {
      required,
      missing: required.filter((r) => !r.attached).map((r) => r.documentType),
      attachedCount: required.filter((r) => r.attached).length,
      requiredCount: required.length,
    }
  }

  const readiness = (id: number, remarks: string | null): Readiness => {
    const { input, serviceCoverage, clinicSchedule } = found(id)
    const documents = requiredDocuments(id)
    const rule = (key: ReadinessRule['key'], step: ReadinessRule['step'], passed: boolean, message: string): ReadinessRule => ({
      key,
      step,
      passed,
      message: passed ? null : message,
    })
    const rules: ReadinessRule[] = [
      rule('request-details', 'requestDetails', input.crewMemberId !== null && input.purposeId !== null, 'Complete the request details (Step 1).'),
      rule('service-coverage', 'serviceCoverage', serviceCoverage.coverageType !== null, 'Complete the services and coverage (Step 2).'),
      rule('clinic-schedule', 'clinicSchedule', clinicSchedule.appointmentStartTime !== null, 'Complete the clinic and schedule (Step 3).'),
      rule('clinic-active', 'clinicSchedule', clinicSchedule.clinicId !== null, 'No clinic is chosen yet.'),
      {
        ...rule('required-documents', 'reviewAttach', documents.missing.length === 0, `Attach the required documents: ${documents.missing.map((m) => m.name).join(', ')}.`),
        attached: documents.attachedCount,
        required: documents.requiredCount,
        missing: documents.missing.map((m) => m.code),
      },
      rule('slot-available', 'clinicSchedule', clinicSchedule.appointmentStartTime !== null, 'Choose an appointment date and time.'),
      rule('company-requirements', 'serviceCoverage', true, ''),
    ]
    if ((remarks?.trim().length ?? 0) > 500) {
      rules.push(rule('remarks-length', 'reviewAttach', false, 'At most 500 characters.'))
    }
    return { ready: rules.every((r) => r.passed), rules }
  }

  const attachment = (draftId: number, attachmentId: number) => {
    const found = stored(draftId).attachments.find((a) => a.view.id === attachmentId)
    if (!found) {
      throw new ApiProblem('not-found', 404, 'This draft or file is not available.')
    }
    return found
  }

  const refuse = (code: string, field: string, message: string): never => {
    throw new ApiProblem('validation', 400, 'One or more validation errors occurred.', { code, fieldErrors: { [field]: [message] } })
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
      documentTypes: (signal) => wait(() => MOCK_DOCUMENT_TYPES, signal),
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
            attachments: [],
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
      updateReview: (id, remarks, mode, version, signal) =>
        wait(() => {
          const draft = stored(id)
          checkVersion(draft, version)
          if ((remarks?.trim().length ?? 0) > 500) {
            refuse('invalid', 'remarks', 'At most 500 characters.')
          }
          const check = readiness(id, remarks)
          if (mode === 'advance' && !check.ready) {
            throw new ApiProblem('validation', 400, 'One or more validation errors occurred.', {
              fieldErrors: { readiness: ["The request isn't ready for submission yet."] },
              readiness: check,
            })
          }
          const saved = { ...draft.saved, version: version + 1 }
          drafts.set(id, { ...draft, saved, input: { ...draft.input, remarks: remarks?.trim() || null }, modifiedAt: new Date().toISOString() })
          return { ...saved, readiness: check }
        }, signal),
      readiness: (id, signal) => wait(() => readiness(id, stored(id).input.remarks), signal),
      discard: (id) =>
        wait(() => {
          stored(id)
          drafts.delete(id)
        }),
    },
    attachments: {
      list: (draftId, signal) => wait(() => stored(draftId).attachments.map((a) => a.view), signal),
      requiredDocuments: (draftId, signal) => wait(() => requiredDocuments(stored(draftId).saved.id), signal),
      upload: (draftId, file, documentTypeId, includeInRequest, signal) =>
        wait(() => {
          const draft = stored(draftId)
          const contentType = file.type === 'application/pdf' || file.type === 'image/jpeg' || file.type === 'image/png' ? file.type : null
          const fingerprint = `${file.name}:${file.size}`
          if (file.size === 0) refuse('file-empty', 'file', 'The file is empty.')
          if (file.size > 10 * 1024 * 1024) refuse('file-too-large', 'file', 'The file is larger than 10 MB.')
          if (draft.attachments.length >= 10) refuse('too-many-files', 'file', 'A request can have at most 10 attachments.')
          if (contentType === null) return refuse('file-type', 'file', 'Only PDF, JPG and PNG files can be attached.')
          if (draft.attachments.some((a) => a.fingerprint === fingerprint)) refuse('file-duplicate', 'file', 'This file is already attached.')
          const documentType = MOCK_DOCUMENT_TYPES.find((t) => t.id === documentTypeId)
          if (!documentType) return refuse('document-type', 'documentTypeId', 'This document type is not available.')
          const view: AttachmentView = {
            id: nextAttachmentId++,
            fileName: file.name,
            contentType,
            sizeBytes: file.size,
            documentType,
            includeInRequest,
            uploadedAt: new Date().toISOString(),
            version: 1,
          }
          drafts.set(draftId, { ...draft, attachments: [...draft.attachments, { view, blob: file, fingerprint }] })
          return view
        }, signal),
      update: (draftId, attachmentId, change, version, signal) =>
        wait(() => {
          const draft = stored(draftId)
          const found = attachment(draftId, attachmentId)
          if (found.view.version !== version) {
            throw new ApiProblem('conflict', 409, 'This file was changed since you loaded it. Reload the list to see the latest version.', {
              conflictCode: 'stale-version',
              code: 'stale-version',
            })
          }
          const documentType =
            change.documentTypeId === undefined ? found.view.documentType : MOCK_DOCUMENT_TYPES.find((t) => t.id === change.documentTypeId)
          if (!documentType) return refuse('document-type', 'documentTypeId', 'This document type is not available.')
          const view = { ...found.view, documentType, includeInRequest: change.includeInRequest ?? found.view.includeInRequest, version: version + 1 }
          drafts.set(draftId, { ...draft, attachments: draft.attachments.map((a) => (a.view.id === attachmentId ? { ...a, view } : a)) })
          return view
        }, signal),
      remove: (draftId, attachmentId, signal) =>
        wait(() => {
          const draft = stored(draftId)
          drafts.set(draftId, { ...draft, attachments: draft.attachments.filter((a) => a.view.id !== attachmentId) })
        }, signal),
      content: (draftId, attachmentId, _disposition, signal) => wait(() => attachment(draftId, attachmentId).blob, signal),
    },
    submission: {
      submit: (id, input, idempotencyKey, signal) =>
        wait(() => {
          const draft = found(id)
          if (draft.submission) {
            // The same key answers the first success again; another key finds no draft.
            if (draft.submission.idempotencyKey === idempotencyKey) {
              return draft.submission.result
            }
            stored(id) // throws 409 not-a-draft
          }
          checkVersion(draft, input.version)
          if (!input.attested) {
            refuse('attestation-required', 'attested', 'Confirm the details before submitting.')
          }
          const check = readiness(id, draft.input.remarks)
          if (!check.ready) {
            throw new ApiProblem('validation', 400, 'One or more validation errors occurred.', {
              code: 'not-ready',
              fieldErrors: { readiness: check.rules.filter((r) => !r.passed).map((r) => r.message ?? '') },
              readiness: check,
            })
          }
          const submittedAt = new Date().toISOString()
          const snapshot: ReadinessSnapshot = {
            schemaVersion: 1,
            evaluatedAt: submittedAt,
            ready: true,
            rules: check.rules.map(({ key, step, passed, attached, required }) => ({ key, step, passed, attached, required })),
          }
          const result: SubmissionResult = {
            id,
            requestNumber: `IMC-REQ-2026-${String(nextSubmissionNumber++).padStart(6, '0')}`,
            draftNumber: draft.saved.requestNumber,
            status: 'PendingApproval',
            submittedAt,
            version: draft.saved.version + 1,
            readiness: snapshot,
          }
          drafts.set(id, { ...draft, saved: { ...draft.saved, status: 'PendingApproval', version: result.version }, submission: { result, idempotencyKey } })
          return result
        }, signal),
      confirmation: (id, signal) =>
        wait((): SubmissionConfirmation => {
          const draft = drafts.get(id)
          if (!draft?.submission) {
            throw new ApiProblem('not-found', 404, 'This request is not available.')
          }
          const { result } = draft.submission
          const shown = viewOf(draft)
          return {
            id,
            requestNumber: result.requestNumber,
            draftNumber: result.draftNumber,
            status: result.status,
            submittedAt: result.submittedAt,
            crewMember: shown.crewMember,
            purpose: shown.purpose,
            services: shown.services.map((s) => ({ id: s.serviceTypeId, name: s.name })),
            package: shown.package,
            clinic: shown.clinic,
            appointment:
              shown.appointmentDate && shown.appointmentStartTime
                ? { date: shown.appointmentDate, startTime: shown.appointmentStartTime, timeZoneId: shown.appointmentTimeZoneId ?? 'Asia/Manila' }
                : null,
            coverage: shown.coverageType ? { type: shown.coverageType, companySharePercent: shown.companySharePercent } : null,
            timeline: [
              { key: 'created', state: 'completed', at: result.submittedAt },
              { key: 'approved', state: 'current', at: null },
              { key: 'clinic-scheduled', state: 'upcoming', at: null },
              { key: 'medical-examination', state: 'upcoming', at: null },
              { key: 'results-clearance', state: 'upcoming', at: null },
              { key: 'fit-to-work', state: 'upcoming', at: null },
            ],
            readiness: result.readiness,
            whatsNext: ['approval', 'clinic-schedule-confirmation', 'results-and-evaluation', 'fit-to-work-clearance'],
          }
        }, signal),
    },
  }
}

function named(options: LookupOption[], id: number | null) {
  const found = options.find((o) => o.id === id)
  return { id: id ?? 0, name: found?.name ?? '' }
}

const MOCK_DOCUMENT_TYPES: DocumentTypeOption[] = [
  { id: 1, code: 'CREW_INFO_SHEET', name: 'Crew Information Sheet' },
  { id: 2, code: 'PREVIOUS_MEDICAL_RECORD', name: 'Previous Medical Record' },
  { id: 3, code: 'VALID_ID_PASSPORT', name: 'Valid ID / Passport' },
  { id: 4, code: 'VACCINATION_RECORD', name: 'Vaccination Record' },
  { id: 5, code: 'OTHER', name: 'Other' },
]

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
