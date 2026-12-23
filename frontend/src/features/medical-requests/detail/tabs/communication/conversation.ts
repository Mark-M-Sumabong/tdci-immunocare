import type { AudienceFilter, Message, MessageFile, NoteItem, NoteKind, Person, ThreadsData, ThreadSummary } from './types.ts'

// The Notes & Communication tab's rules that need no screen: which threads a filter shows, how pages and polls merge,
// what an optimistic message looks like, and which notes are overdue. Pure, so they are tested on their own.

/** The threads a filter shows, most recent activity first. System Notifications show no threads. */
export function visibleThreads(threads: readonly ThreadSummary[], filter: AudienceFilter): ThreadSummary[] {
  if (filter === 'system') {
    return []
  }
  return threads
    .filter((thread) => filter === 'all' || thread.audience === filter)
    .slice()
    .sort((a, b) => b.lastActivityAt.localeCompare(a.lastActivityAt) || b.id - a.id)
}

/** A filter's unread count, from the server's counts (Clinical threads the viewer can't see are never counted). */
export function unreadFor(data: ThreadsData, filter: AudienceFilter): number {
  switch (filter) {
    case 'all':
      return data.unread.all
    case 'InternalTeam':
      return data.unread.internalTeam
    case 'Clinic':
      return data.unread.clinic
    case 'Crew':
      return data.unread.crew
    case 'Approver':
      return data.unread.approver
    case 'system':
      return 0
  }
}

/**
 * Messages merged by id, oldest first: a page of older messages, a poll's new ones, or a reload of one that changed
 * (edited, retracted, delivered). The newer copy of a message wins.
 */
export function mergeMessages(current: readonly Message[], incoming: readonly Message[]): Message[] {
  const byId = new Map(current.map((message) => [message.id, message]))
  for (const message of incoming) {
    byId.set(message.id, message)
  }
  return [...byId.values()].sort((a, b) => a.id - b.id)
}

/** The newest message id, for the poll's `after` and for marking read; null for an empty thread. */
export function lastMessageId(messages: readonly Message[]): number | null {
  return messages.length > 0 ? messages[messages.length - 1].id : null
}

/** The oldest message id, for loading the page before it; null for an empty thread. */
export function firstMessageId(messages: readonly Message[]): number | null {
  return messages.length > 0 ? messages[0].id : null
}

/** A message being sent: shown at once (B7, optimistic), replaced by the server's copy, removed if sending fails. */
export type PendingMessage = {
  /** Unique on the screen; also the attempt's idempotency key, so a retry after no answer is stored once. */
  key: string
  threadId: number
  body: string
  files: readonly MessageFile[]
  /** The recorded contact's name, for a recorded message. */
  recordedFrom: string | null
  sentAt: string
}

/** Updates a thread in the list (after a change, or a read): every other thread is unchanged. */
export function replaceThread(data: ThreadsData, threadId: number, change: (thread: ThreadSummary) => ThreadSummary): ThreadsData {
  return { ...data, items: data.items.map((thread) => (thread.id === threadId ? change(thread) : thread)) }
}

/** The thread read up to its newest message: its unread count goes to zero, and the audience counts drop with it. */
export function markThreadRead(data: ThreadsData, threadId: number): ThreadsData {
  const thread = data.items.find((item) => item.id === threadId)
  if (!thread || thread.unread === 0) {
    return data
  }
  const read = thread.unread
  const key = AUDIENCE_KEYS[thread.audience]
  const unread = { ...data.unread, all: Math.max(0, data.unread.all - read) }
  if (key) {
    unread[key] = Math.max(0, unread[key] - read)
  }
  return { ...replaceThread(data, threadId, (item) => ({ ...item, unread: 0 })), unread }
}

const AUDIENCE_KEYS: Record<string, 'internalTeam' | 'clinic' | 'crew' | 'approver' | undefined> = {
  InternalTeam: 'internalTeam',
  Clinic: 'clinic',
  Crew: 'crew',
  Approver: 'approver',
}

/** The people a message can be recorded from on this thread: its clinic contacts and crew member, in order. */
export function recordableContacts(thread: ThreadSummary, contacts: readonly Person[]): Person[] {
  const onThread = thread.participants.filter((person) => isContact(person) && person.contactId != null)
  if (onThread.length > 0) {
    return onThread
  }
  // A thread without contacts on it (e.g. made by Send Update to Crew) falls back to the request's own, by audience.
  const kind = thread.audience === 'Crew' ? 'CrewMember' : thread.audience === 'Clinic' ? 'ClinicContact' : null
  return kind ? contacts.filter((person) => person.kind === kind && person.contactId != null) : []
}

/** A contact's key in a select or a list: kind and id, since a clinic contact and the crew member may share an id. */
export function contactKey(person: Pick<Person, 'kind' | 'contactId'>): string {
  return `${person.kind}:${person.contactId ?? ''}`
}

export function isContact(person: Pick<Person, 'kind'>): boolean {
  return person.kind === 'ClinicContact' || person.kind === 'CrewMember'
}

/** Whether a thread takes recorded messages: Clinic and Crew threads (B1). */
export function takesRecordedMessages(thread: Pick<ThreadSummary, 'audience'>): boolean {
  return thread.audience === 'Clinic' || thread.audience === 'Crew'
}

/**
 * Whether B8 lets this thread take a new post on a closed request: Internal Team threads only. Recorded messages are
 * allowed in any thread (they document what was received).
 */
export function canPostWhenClosed(thread: Pick<ThreadSummary, 'audience'>): boolean {
  return thread.audience === 'InternalTeam'
}

/** The notes a filter shows: open actions first by due date, then everything else newest first. */
export function visibleNotes(items: readonly NoteItem[], filter: NoteKind | 'all'): NoteItem[] {
  return items
    .filter((item) => filter === 'all' || item.kind === filter)
    .slice()
    .sort((a, b) => {
      const openA = a.kind === 'Action' && !a.done
      const openB = b.kind === 'Action' && !b.done
      if (openA !== openB) {
        return openA ? -1 : 1
      }
      if (openA && openB && (a.dueDate ?? '') !== (b.dueDate ?? '')) {
        // Undated actions after dated ones.
        return !a.dueDate ? 1 : !b.dueDate ? -1 : a.dueDate.localeCompare(b.dueDate)
      }
      return b.createdAt.localeCompare(a.createdAt) || b.id - a.id
    })
}

/** An open action past its due date, judged by the viewer's calendar day (`today` is YYYY-MM-DD). */
export function isOverdue(item: Pick<NoteItem, 'kind' | 'done' | 'dueDate'>, today: string): boolean {
  return item.kind === 'Action' && !item.done && item.dueDate != null && item.dueDate < today
}

/** The local calendar day, YYYY-MM-DD. */
export function localToday(now: Date = new Date()): string {
  const pad = (value: number) => String(value).padStart(2, '0')
  return `${now.getFullYear()}-${pad(now.getMonth() + 1)}-${pad(now.getDate())}`
}

/** A `datetime-local` value for now, to the minute. */
export function localDateTimeNow(now: Date = new Date()): string {
  const pad = (value: number) => String(value).padStart(2, '0')
  return `${localToday(now)}T${pad(now.getHours())}:${pad(now.getMinutes())}`
}

/** A `datetime-local` value as an ISO moment with the viewer's offset; null when it is empty, invalid or in the future. */
export function receivedAtIso(local: string, now: Date = new Date()): string | null {
  if (!/^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}$/.test(local)) {
    return null
  }
  const moment = new Date(local)
  if (Number.isNaN(moment.getTime()) || moment.getTime() > now.getTime() + 60_000) {
    return null
  }
  return moment.toISOString()
}
