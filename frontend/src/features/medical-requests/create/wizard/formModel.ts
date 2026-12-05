import type {
  CrewOption,
  DraftInput,
  FieldErrors,
  MedicalRequestKind,
  MedicalRequestPriority,
  MedicalRequestStatus,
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

/** The first message for a field, or undefined. */
export function firstError(errors: FieldErrors, key: string): string | undefined {
  return errors[key]?.[0]
}
