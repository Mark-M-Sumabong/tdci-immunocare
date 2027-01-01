import { appPaths } from '../../routes/appRoute.ts'
import { t } from '../../i18n/i18n.ts'
import { formatDate } from '../../utils/format.ts'
import type { ChangeRequestKind, ChangeRequestStatus } from '../medical-requests/detail/actions/types.ts'
import { pageOfKind } from '../medical-requests/detail/actions/actionPages.ts'

export type InboxKind =
  | 'Mention'
  | 'ApproverNotified'
  | 'Broadcast'
  | 'ApprovalRequested'
  | 'ApprovalDecided'
  | 'EscalationRaised'
  | 'EscalationUpdated'
  | 'RequestAssigned'
  | 'RequestUnassigned'
  | 'ClarificationRequested'
  | 'ClarificationAnswered'
  | 'ClarificationWithdrawn'
  | 'RecordUpdateRequested'
  | 'MedicalSummaryShared'
  | 'RecordChangeSubmitted'
  | 'RecordChangeDecided'
  | 'ClearanceSubmitted'
  | 'ClearanceDecided'
  | 'ClearanceIssued'
  | 'ClearanceRevoked'
  | 'AppointmentAffected'
  | 'ComplianceReviewScheduled'
  | 'ComplianceReportShared'
  | RequestEventKind

/** What happened to a request, from the API's outbox dispatcher. Never says why, nor a medical outcome. */
export type RequestEventKind =
  | 'RequestSubmitted'
  | 'RequestApproved'
  | 'RequestRejected'
  | 'RequestScheduled'
  | 'RequestRescheduled'
  | 'RequestCancelled'
  | 'RequestEdited'
  | 'RequestResultsUpdated'
  | 'RequestCompleted'

/** Notices about the request as a whole: they lead to its page. */
const ABOUT_THE_REQUEST: ReadonlySet<InboxKind> = new Set<InboxKind>([
  'RequestAssigned',
  'RequestUnassigned',
  'RequestSubmitted',
  'RequestApproved',
  'RequestRejected',
  'RequestScheduled',
  'RequestRescheduled',
  'RequestCancelled',
  'RequestEdited',
  'RequestResultsUpdated',
  'RequestCompleted',
  'AppointmentAffected',
])

/**
 * A notice about a request to update a medical record: the crew ID, never the name. `status` is where the request stands
 * now; `forYou` is false once it was given to someone else.
 */
export type InboxCrewRecord = { crewId: number; employeeNumber: string; status: 'Open' | 'Fulfilled' | 'Cancelled'; updateRequestId: number; forYou: boolean }

/** A notice about a shared medical summary: numbers only. */
export type InboxSummary = { id: number; number: string; employeeNumber: string }

/** A notice about a record update: numbers only. `status` is where it stands now. */
export type InboxRecordChange = { id: number; number: string; employeeNumber: string; status: 'Draft' | 'PendingApproval' | 'Applied' | 'Rejected' | 'Withdrawn' }

/** A notice about a deployment clearance; it has a number once it is issued. */
export type InboxClearance = {
  id: number
  number: string | null
  employeeNumber: string
  status: 'Draft' | 'PendingApproval' | 'Approved' | 'Issued' | 'Rejected' | 'Withdrawn' | 'Revoked'
}

/** A notice about a planned compliance review. `status` is where it stands now. */
export type InboxReviewTask = { id: number; dueOn: string; status: 'Open' | 'Done' | 'Cancelled' }

/** One notice in the header bell. The API sends codes, the request's number (or the crew ID) and, for a message, who wrote it. */
export type InboxItem = {
  id: number
  kind: InboxKind
  /** Null for a notice about a crew record. */
  requestId: number | null
  requestNumber: string | null
  changeKind: ChangeRequestKind | null
  /** Where the change stands now, not when the notice was written. */
  changeStatus: ChangeRequestStatus | null
  /** For ApprovalRequested: the step waiting now is still the user's to decide. */
  awaitsYou: boolean
  byName: string | null
  createdAt: string
  read: boolean
  /** For RecordUpdateRequested; left out otherwise. */
  crewRecord?: InboxCrewRecord
  /** For MedicalSummaryShared; left out otherwise. */
  summary?: InboxSummary
  /** For the record update kinds; left out otherwise. */
  recordChange?: InboxRecordChange
  /** For the clearance kinds; left out otherwise. */
  clearance?: InboxClearance
  /** For ComplianceReviewScheduled; left out otherwise. */
  reviewTask?: InboxReviewTask
  /** For ComplianceReportShared; left out otherwise. */
  complianceShareId?: number
}

/** `unread` counts every unread notice, not only these; `nextBefore` leads to older ones, null on the last page. */
export type Inbox = { unread: number; items: InboxItem[]; nextBefore: number | null }

const text = (key: string, options?: Record<string, unknown>) => t(`notifications.${key}`, options)

/** What a notice says. */
export function inboxText(item: InboxItem): string {
  const change = item.changeKind ? text(`changes.${item.changeKind}`) : ''
  switch (item.kind) {
    case 'ApprovalRequested':
      return text(item.awaitsYou ? 'texts.awaitsYou' : 'texts.ApprovalRequested', { change })
    case 'ApprovalDecided':
      return text(`texts.ApprovalDecided.${item.changeStatus === 'Applied' || item.changeStatus === 'Rejected' ? item.changeStatus : 'other'}`, { change })
    case 'EscalationRaised':
      return text(`texts.EscalationRaised.${item.changeStatus === 'Open' || item.changeStatus === 'InReview' ? 'open' : 'ended'}`)
    case 'EscalationUpdated':
      return text(
        `texts.EscalationUpdated.${item.changeStatus === 'Open' || item.changeStatus === 'InReview' || item.changeStatus === 'Resolved' ? item.changeStatus : 'other'}`,
      )
    case 'RecordUpdateRequested':
      return text(`texts.RecordUpdateRequested.${item.crewRecord?.status === 'Open' && item.crewRecord.forYou ? 'open' : 'closed'}`)
    case 'RecordChangeSubmitted':
    case 'ClearanceSubmitted':
      return text(`texts.${item.kind}.${item.awaitsYou ? 'waiting' : 'closed'}`)
    case 'RecordChangeDecided': {
      const status = item.recordChange?.status
      return text(`texts.RecordChangeDecided.${status === 'Applied' || status === 'Rejected' ? status : 'other'}`)
    }
    case 'ClearanceDecided':
      return text(`texts.ClearanceDecided.${item.clearance?.status === 'Rejected' ? 'Rejected' : 'other'}`)
    case 'ClearanceIssued':
      // Whoever was told that they can rely on it reads here too that they can't any more.
      return text(`texts.ClearanceIssued.${item.clearance?.status === 'Issued' ? 'Issued' : 'other'}`)
    case 'ComplianceReviewScheduled': {
      const open = item.reviewTask?.status === 'Open'
      return text(`texts.ComplianceReviewScheduled.${open ? 'open' : 'closed'}`, {
        name: item.byName ?? text('someone'),
        date: item.reviewTask ? formatDate(item.reviewTask.dueOn) : '',
      })
    }
    default:
      return text(`texts.${item.kind}`, { name: item.byName ?? text('someone') })
  }
}

/**
 * Where a notice leads: an assignment or a request's event to the request, a message or a clarification to the Notes & Communication tab, a change to its action page. An edit or a reschedule
 * that is applied, and any withdrawn change, has nothing left there, so it leads to the request. A notice about
 * an update request opens Record Requests with that request marked, and a shared summary's opens the summary. A clearance's opens the
 * clearance for those who work on it, and its verification for those who were told to rely on it.
 */
export function inboxPath(item: InboxItem): string | null {
  if (item.summary) {
    return appPaths.crewSummary(item.summary.id)
  }
  if (item.recordChange) {
    return appPaths.crewRecordUpdate(item.recordChange.id)
  }
  if (item.clearance) {
    const { id } = item.clearance
    return item.kind === 'ClearanceIssued' || item.kind === 'ClearanceRevoked' ? appPaths.crewVerify(id) : appPaths.crewClearance(id)
  }
  if (item.reviewTask) {
    return appPaths.crewCompliance
  }
  if (item.complianceShareId) {
    return appPaths.crewComplianceShared(item.complianceShareId)
  }
  if (item.requestId === null) {
    if (!item.crewRecord) return null
    const { updateRequestId, status, forYou, employeeNumber } = item.crewRecord
    return appPaths.crewRequest(updateRequestId, status !== 'Open' ? 'closed' : forYou ? 'mine' : 'open', employeeNumber)
  }
  if (ABOUT_THE_REQUEST.has(item.kind)) {
    return appPaths.request(item.requestId)
  }
  if (!item.changeKind) {
    return appPaths.requestTab(item.requestId, 'notes')
  }
  const done =
    item.changeStatus === 'Withdrawn' ? item.changeKind !== 'Reopen' : item.changeStatus === 'Applied' && (item.changeKind === 'Edit' || item.changeKind === 'Reschedule')
  return done ? appPaths.request(item.requestId) : appPaths.requestAction(item.requestId, pageOfKind(item.changeKind))
}

/** The first page read again: older notices the user already loaded stay below it. */
export function refreshInbox(current: Inbox | null, first: Inbox): Inbox {
  const last = first.items.at(-1)
  // The first page is the whole list, or so much is new that it no longer reaches what was loaded.
  if (!current || !last || first.nextBefore === null || (current.items[0]?.id ?? 0) < last.id) {
    return first
  }
  const older = current.items.filter((item) => item.id < last.id)
  return older.length === 0 ? first : { ...first, items: [...first.items, ...older], nextBefore: current.nextBefore }
}

/** The next page added below. */
export function appendInbox(current: Inbox, next: Inbox): Inbox {
  const known = new Set(current.items.map((item) => item.id))
  return { ...next, items: [...current.items, ...next.items.filter((item) => !known.has(item.id))] }
}

/** Marked read on the screen: one notice, or every one up to an id. `unread` is the API's answer. */
export function markInbox(current: Inbox, which: { id: number } | { upTo: number }, unread: number): Inbox {
  const marked = (item: InboxItem) => ('id' in which ? item.id === which.id : item.id <= which.upTo)
  return { ...current, unread, items: current.items.map((item) => (marked(item) && !item.read ? { ...item, read: true } : item)) }
}

/** The number under a notice: what it is about, or the crew ID; never a name. */
export function inboxNumber(item: InboxItem): string | undefined {
  return (
    item.requestNumber ??
    item.summary?.number ??
    item.recordChange?.number ??
    item.clearance?.number ??
    item.clearance?.employeeNumber ??
    item.crewRecord?.employeeNumber
  )
}
