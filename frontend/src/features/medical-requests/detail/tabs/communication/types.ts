import type { ApiSchemas } from '../../../../../api/apiTypes.ts'

// The Notes & Communication tab's payloads (medical-request-detail.md, section 19), from the generated API types: a
// change to the API's payloads fails to compile here instead of at run time.

type Api = ApiSchemas

/** The thread audiences (B1), in the filter's order. */
export const AUDIENCES = ['InternalTeam', 'Clinic', 'Crew', 'Approver'] as const
export type Audience = (typeof AUDIENCES)[number]

/** The filter's choices: every thread, one audience, or the read-only System Notifications (B9). */
export type AudienceFilter = 'all' | Audience | 'system'

export const NOTE_KINDS = ['KeyNote', 'Action', 'Decision'] as const
export type NoteKind = (typeof NOTE_KINDS)[number]

/** How a recorded message came in (B1). */
export const RECORDED_SOURCES = ['Email', 'Phone', 'InPerson'] as const
export type RecordedSource = (typeof RECORDED_SOURCES)[number]

/** Someone on a thread or a message; `contactId` for a clinic contact or the crew member. */
export type Person = Api['PersonView']
export type ThreadSummary = Api['ThreadSummaryView']
export type ThreadsData = Api['ThreadsView']
export type Message = Api['MessageView']
export type MessagesPage = Api['MessagesView']
export type MessageAttachment = Api['MessageAttachmentView']
export type MessageBody = Api['MessageDocument']
export type NoteItem = Api['NoteItemView']
export type NoteItemsData = Api['NoteItemsView']
export type Notification = Api['NotificationView']
export type CommunicationChange = Api['CommunicationChange']
export type MessageFile = Api['MessageFileUploaded']
export type DocumentType = Api['DocumentTypeView']
/** A System Notification is an Audit Trail row (B9). */
export type SystemNotification = Api['AuditEventView']

export type CreateThreadInput = {
  subject: string
  audience: Audience
  sensitivity: 'Standard' | 'Clinical'
  userIds: number[]
  contacts: { kind: 'ClinicContact' | 'CrewMember'; id: number }[]
  body: string
}

export type RecordedInput = {
  contactKind: 'ClinicContact' | 'CrewMember'
  contactId: number
  source: RecordedSource
  /** ISO 8601 with an offset. */
  receivedAt: string
}

export type PostMessageInput = {
  body: string
  attachmentIds: number[]
  recorded: RecordedInput | null
}

export type UpdateThreadInput = {
  version: number
  subject?: string
  status?: 'Open' | 'Closed'
  sensitivity?: 'Clinical'
}

export type NoteItemInput = {
  kind: NoteKind
  text: string
  sourceMessageId: number | null
  assigneeUserId: number | null
  /** YYYY-MM-DD. */
  dueDate: string | null
}

/**
 * A note's new state. The server replaces the text, assignee and due date with what is sent (null clears them), so
 * all three are always sent; `done` only when it changes. Only an action takes an assignee, a due date and `done`.
 */
export type UpdateNoteItemInput = {
  version: number
  text: string
  assigneeUserId: number | null
  dueDate: string | null
  done?: boolean
}

/** The three outgoing updates (B6). */
export type OutgoingKind = 'crew' | 'approver' | 'broadcast'

/** The limits of B2. */
export const MESSAGE_MAX_LENGTH = 4000
export const NOTE_MAX_LENGTH = 1000
export const SUBJECT_MAX_LENGTH = 200
export const MAX_FILES_PER_MESSAGE = 5

/** Messages a page (the API's default). */
export const MESSAGES_PAGE_SIZE = 30

/** B7 (Q12, approved): the open thread is polled this often while the browser tab is visible. */
export const POLL_INTERVAL_MS = 30_000
