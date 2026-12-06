import type {
  CoverageType,
  CrewOption,
  DraftInput,
  FieldErrors,
  MedicalRequestKind,
  MedicalRequestPriority,
  MedicalRequestStatus,
  NamedReference,
  ServiceCoverageInput,
  ServiceTypeOption,
} from '../../types/medicalRequest.ts'

/** Step 1 as the form holds it. Text fields are '' when empty; the chosen crew member is kept whole for display. */
export type RequestDetailsValues = {
  requestType: MedicalRequestKind | null
  requestTypeOtherText: string
  crewMember: CrewOption | null
  purposeId: number | null
  deploymentId: number | null
  priority: MedicalRequestPriority
  requestingUnitId: number | null
  /** "yyyy-MM-dd", or '' when not chosen. */
  targetCompletionDate: string
  remarks: string
}

export const EMPTY_REQUEST_DETAILS: RequestDetailsValues = {
  requestType: null,
  requestTypeOtherText: '',
  crewMember: null,
  purposeId: null,
  deploymentId: null,
  priority: 'Standard',
  requestingUnitId: null,
  targetCompletionDate: '',
  remarks: '',
}

/** Step 2 as the form holds it. The chosen package is kept with its name for display. */
export type ServiceCoverageValues = {
  /** In the order of the service type list. */
  serviceTypeIds: number[]
  otherServiceText: string
  package: NamedReference | null
  coverageType: CoverageType | null
  /** As typed ('' when empty); only counts with Partially Covered. */
  companySharePercent: string
}

export const EMPTY_SERVICE_COVERAGE: ServiceCoverageValues = {
  serviceTypeIds: [],
  otherServiceText: '',
  package: null,
  coverageType: null,
  companySharePercent: '',
}

/** Every value of the wizard's form. */
export type MedicalRequestValues = RequestDetailsValues & ServiceCoverageValues

export const EMPTY_VALUES: MedicalRequestValues = { ...EMPTY_REQUEST_DETAILS, ...EMPTY_SERVICE_COVERAGE }

/** The parts of the form that are saved separately: each wizard step that saves the draft has its own endpoint. */
export type FormPart = 'requestDetails' | 'serviceCoverage'

/** Which part each value belongs to, so a change marks only that part as unsaved. */
export const PART_OF: Record<keyof MedicalRequestValues, FormPart> = {
  requestType: 'requestDetails',
  requestTypeOtherText: 'requestDetails',
  crewMember: 'requestDetails',
  purposeId: 'requestDetails',
  deploymentId: 'requestDetails',
  priority: 'requestDetails',
  requestingUnitId: 'requestDetails',
  targetCompletionDate: 'requestDetails',
  remarks: 'requestDetails',
  serviceTypeIds: 'serviceCoverage',
  otherServiceText: 'serviceCoverage',
  package: 'serviceCoverage',
  coverageType: 'serviceCoverage',
  companySharePercent: 'serviceCoverage',
}

/** The API's field key for a value whose name differs (its errors are cleared when the value changes). */
export function errorKeyOf(key: keyof MedicalRequestValues): string {
  return key === 'crewMember' ? 'crewMemberId' : key === 'package' ? 'packageId' : key
}

/** The saved draft this form edits: set after the first save or when a draft is reopened. */
export type DraftIdentity = {
  id: number
  requestNumber: string
  status: MedicalRequestStatus
  /** Sent back with the next save; a mismatch means someone else saved in between. */
  version: number
}

/** Text as the API stores it: trimmed, and null when empty. */
function text(value: string): string | null {
  const trimmed = value.trim()
  return trimmed.length > 0 ? trimmed : null
}

/** The body of POST/PUT .../drafts for these values. "Other" text is sent only with request type Other. */
export function toDraftInput(values: RequestDetailsValues): DraftInput {
  return {
    requestType: values.requestType,
    requestTypeOtherText: values.requestType === 'Other' ? text(values.requestTypeOtherText) : null,
    crewMemberId: values.crewMember?.id ?? null,
    purposeId: values.purposeId,
    deploymentId: values.deploymentId,
    priority: values.priority,
    requestingUnitId: values.requestingUnitId,
    targetCompletionDate: values.targetCompletionDate || null,
    remarks: text(values.remarks),
  }
}

/** The company share as typed, as a whole number; null when empty or not a whole number. */
export function parseShare(value: string): number | null {
  const trimmed = value.trim()
  return /^\d{1,3}$/.test(trimmed) ? Number(trimmed) : null
}

/** Whether a selected service asks for a description ("Other Medical"). */
export function needsOtherText(serviceTypeIds: readonly number[], serviceTypes: readonly ServiceTypeOption[]): boolean {
  return serviceTypes.some((type) => type.requiresOtherText && serviceTypeIds.includes(type.id))
}

/**
 * The body of PUT .../drafts/{id}/service-coverage (without mode and version). The description is sent only when a
 * service needs one, and the share only with Partially Covered, as the API stores them.
 */
export function toServiceCoverageInput(values: ServiceCoverageValues, serviceTypes: readonly ServiceTypeOption[]): ServiceCoverageInput {
  return {
    serviceTypeIds: values.serviceTypeIds,
    otherServiceText: needsOtherText(values.serviceTypeIds, serviceTypes) ? text(values.otherServiceText) : null,
    packageId: values.package?.id ?? null,
    coverageType: values.coverageType,
    companySharePercent: values.coverageType === 'PartiallyCovered' ? parseShare(values.companySharePercent) : null,
  }
}

/** The first message for a field, or undefined. */
export function firstError(errors: FieldErrors, key: string): string | undefined {
  return errors[key]?.[0]
}
