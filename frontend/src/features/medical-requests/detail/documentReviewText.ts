import type { StatusTone } from '../../../components/feedback/StatusBadge.tsx'
import type { ChecklistStatus } from '../../../components/StatusChecklist.tsx'
import type { DocumentBadge, DocumentRequirement, DocumentVerificationStatus, RequirementLevel, TextKey } from '../types/requestDetail.ts'
import { dt } from './detailText.ts'

/** A text under `medicalRequests.detail.documents.*`. */
export function docText(key: string, options?: Record<string, unknown>): string {
  return dt(`documents.${key}`, options)
}

const BADGE_TONES: Record<DocumentBadge, StatusTone> = {
  'pending-review': 'warning',
  verified: 'success',
  rejected: 'danger',
  superseded: 'neutral',
  uploaded: 'neutral',
}

const VERIFICATION_TONES: Record<DocumentVerificationStatus, StatusTone> = {
  PendingReview: 'warning',
  Verified: 'success',
  Rejected: 'danger',
}

/** The uploads table's badge (D2): one label and tone per document. */
export function documentBadge(badge: DocumentBadge): { label: string; tone: StatusTone } {
  return { label: docText(`badge.${badge}`), tone: BADGE_TONES[badge] }
}

/** The Document Verification table's status. */
export function verificationBadge(status: DocumentVerificationStatus): { label: string; tone: StatusTone } {
  return { label: docText(`verification.${status}`), tone: VERIFICATION_TONES[status] }
}

export function levelLabel(level: RequirementLevel): string {
  return docText(`level.${level}`)
}

/** A condition's note key ("flag-state") as words; an unknown key reads as the generic condition. */
export function conditionText(note: string | null | undefined): string {
  return docText(`conditions.${note ?? 'unspecified'}`, { defaultValue: docText('conditions.unspecified') })
}

const param = (key: TextKey, name: string): string => {
  const value = key.params?.[name]
  return value === undefined || value === null ? '' : String(value)
}

/** A missing or pending row's remark (`documents.remarks.*`). */
export function remarkText(remark: TextKey | null): string {
  if (!remark) {
    return docText('empty')
  }
  switch (remark.key) {
    case 'condition':
      return docText('remarks.condition', { condition: conditionText(param(remark, 'condition') || null) })
    case 'rejected': {
      const reason = param(remark, 'reason')
      const text = param(remark, 'text')
      return text ? docText('remarks.rejectedText', { reason, text }) : docText('remarks.rejected', { reason })
    }
    default:
      return docText(`remarks.${remark.key}`, { defaultValue: docText('empty') })
  }
}

/** A generated compliance note (D6). Counted keys use the plural forms; `roles` falls back to "an authorized reviewer". */
export function noteText(note: TextKey): string {
  switch (note.key) {
    case 'pendingVerification':
      return docText('notes.pendingVerification', {
        count: Number(param(note, 'count')),
        roles: param(note, 'roles') || docText('notes.anyReviewer'),
      })
    case 'conditionalExplain':
      return docText('notes.conditionalExplain', { name: param(note, 'name'), condition: conditionText(param(note, 'condition') || null) })
    case 'missing':
    case 'rejectedReplace':
    case 'toBeConfirmed':
      return docText(`notes.${note.key}`, { ...note.params, count: Number(param(note, 'count')) })
    default:
      return docText(`notes.${note.key}`, { ...note.params, defaultValue: '' })
  }
}

/**
 * Passed when a document of the type is submitted (met). Failed when a Required, or applying Conditional, one is
 * missing. Pending, never failed, for an Optional one not submitted, a Conditional one that doesn't apply, and one To
 * Be Confirmed (D1: those don't block).
 */
export function requirementStatus(requirement: DocumentRequirement): ChecklistStatus {
  if (requirement.met) {
    return 'passed'
  }
  if (requirement.level === 'Optional' || requirement.applicability !== 'Applies') {
    return 'pending'
  }
  return 'failed'
}

/** The second line: the level and the state, in words, so the status never depends on the icon or colour. */
export function requirementDetail(requirement: DocumentRequirement): string {
  const level = levelLabel(requirement.level)
  const detail = (key: string, options?: Record<string, unknown>) => docText(`checklist.detail.${key}`, options)
  const state = requirement.met
    ? detail('met', { level })
    : requirement.applicability === 'DoesNotApply'
      ? detail('doesNotApply')
      : requirement.applicability === 'ToBeConfirmed'
        ? detail('toBeConfirmed', { condition: conditionText(requirement.conditionNote) })
        : requirement.level === 'Optional'
          ? detail('optional')
          : detail('missing', { level })
  if (!requirement.override) {
    return state
  }
  return requirement.override.by
    ? detail('overridden', { state, by: requirement.override.by })
    : detail('overriddenUnknown', { state })
}
