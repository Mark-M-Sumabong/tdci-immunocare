import type { StatusTone } from '../../../../../components/feedback/StatusBadge.tsx'
import { hasText } from '../../../../../i18n/i18n.ts'
import { formatDate, formatTime } from '../../../create/format.ts'
import { dt } from '../../detailText.ts'
import type { ProcessMilestoneStatus, ProcessOwner, ProcessRemark, ProcessStepStatus, ProcessTrackingRow } from './types.ts'

/** A text under `medicalRequests.detail.processTracking.*`. */
export function ptText(key: string, options?: Record<string, unknown>): string {
  return dt(`processTracking.${key}`, options)
}

const STEP_TONES: Record<ProcessStepStatus, StatusTone> = {
  Completed: 'success',
  InProgress: 'info',
  Pending: 'neutral',
  Skipped: 'neutral',
  Cancelled: 'danger',
}

const MILESTONE_TONES: Record<ProcessMilestoneStatus, StatusTone> = {
  Completed: 'success',
  Pending: 'neutral',
  DueToday: 'warning',
  Overdue: 'danger',
  Skipped: 'neutral',
  Cancelled: 'danger',
}

export function stepBadge(status: ProcessStepStatus): { label: string; tone: StatusTone } {
  return { label: ptText(`stepStatus.${status}`), tone: STEP_TONES[status] }
}

export function milestoneBadge(status: ProcessMilestoneStatus): { label: string; tone: StatusTone } {
  return { label: ptText(`milestoneStatus.${status}`), tone: MILESTONE_TONES[status] }
}

/** A row's name: a step's as the API sends it, a sub-event's by its key; an unknown kind reads "Change request". */
export function rowName(row: Pick<ProcessTrackingRow, 'kind' | 'name'>): string {
  if (row.kind === 'step') {
    return row.name
  }
  return hasText(`medicalRequests.detail.processTracking.${row.name}`) ? ptText(row.name) : ptText('subEvents.unknown')
}

/**
 * A remark's text (D5): the step's description as it is, or the key's text with its parameters. Dates are formatted,
 * times are on the clinic's clock, and the clearance outcome is named. An unknown key (a newer server) shows nothing
 * rather than the raw key.
 */
export function remarkText(remark: ProcessRemark | null): string {
  if (!remark) {
    return ''
  }
  if (remark.text !== undefined) {
    return remark.text
  }
  const key = `processTracking.${remark.key}`
  if (!hasText(`medicalRequests.detail.${key}`)) {
    return ''
  }
  const params: Record<string, string> = { ...remark.params }
  if (params.date) {
    params.date = formatDate(params.date)
  }
  if (params.outcome) {
    const outcome = `processTracking.outcome.${params.outcome}`
    params.outcome = hasText(`medicalRequests.detail.${outcome}`) ? dt(outcome) : params.outcome
  }
  const time = params.time ? formatTime(params.time) : ''
  // A pause too short to show in tenths of a day: "0.0 days" would read as no pause.
  const brief = params.pausedDays !== undefined && Number(params.pausedDays) === 0
  return dt(key, { ...params, time, context: time ? 'time' : params.level ? 'level' : brief ? 'brief' : undefined })
}

/** The owner as one line for print and screen readers: "Maria Lopez · HR – Planning & Deployment". */
export function ownerParts(owner: ProcessOwner): { primary: string; secondary: string | null } {
  switch (owner.kind) {
    case 'person':
      return { primary: owner.person ?? ptText('details.ownerUnknown'), secondary: owner.role }
    case 'responsible':
      return { primary: owner.role ?? ptText('details.ownerUnknown'), secondary: null }
    case 'system':
      return { primary: ptText('details.ownerSystem'), secondary: null }
    default:
      return { primary: ptText('details.ownerUnknown'), secondary: null }
  }
}
