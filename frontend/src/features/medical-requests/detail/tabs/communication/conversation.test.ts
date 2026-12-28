import { describe, expect, it } from 'vitest'
import {
  contactKey,
  isOverdue,
  markThreadRead,
  mergeMessages,
  receivedAtIso,
  recordableContacts,
  visibleNotes,
  visibleThreads,
} from './conversation.ts'
import type { Message, NoteItem, Person, ThreadsData, ThreadSummary } from './types.ts'

const person = (over: Partial<Person> = {}): Person => ({ kind: 'User', name: 'Ana Reyes', detail: null, userId: 7, contactId: null, ...over })

const thread = (id: number, over: Partial<ThreadSummary> = {}): ThreadSummary =>
  ({
    id,
    subject: `Thread ${id}`,
    audience: 'InternalTeam',
    sensitivity: 'Standard',
    status: 'Open',
    createdBy: person(),
    createdAt: '2026-12-01T08:00:00Z',
    lastActivityAt: `2026-12-0${id}T08:00:00Z`,
    unread: 0,
    participants: [],
    version: 1,
    ...over,
  }) as ThreadSummary

const message = (id: number, over: Partial<Message> = {}): Message =>
  ({
    id,
    author: person(),
    recordedBy: null,
    source: 'Portal',
    receivedAt: null,
    postedAt: '2026-12-01T08:00:00Z',
    editedAt: null,
    retracted: false,
    body: { blocks: [] },
    attachments: [],
    looksClinical: false,
    delivery: null,
    mine: false,
    editable: false,
    retractable: false,
    version: 1,
    ...over,
  }) as Message

const note = (id: number, over: Partial<NoteItem> = {}): NoteItem =>
  ({
    id,
    kind: 'KeyNote',
    text: { blocks: [] },
    sourceMessageId: null,
    sourceThreadId: null,
    assignee: null,
    dueDate: null,
    done: false,
    doneAt: null,
    createdBy: person(),
    createdAt: `2026-12-0${id}T08:00:00Z`,
    version: 1,
    ...over,
  }) as NoteItem

describe('visibleThreads', () => {
  it('shows one audience, most recent first, and nothing under System Notifications', () => {
    const threads = [thread(1), thread(3, { audience: 'Clinic' }), thread(2)]
    expect(visibleThreads(threads, 'all').map((item) => item.id)).toEqual([3, 2, 1])
    expect(visibleThreads(threads, 'InternalTeam').map((item) => item.id)).toEqual([2, 1])
    expect(visibleThreads(threads, 'system')).toEqual([])
  })
})

describe('mergeMessages', () => {
  it('adds older pages and polled messages in order, and keeps the newer copy of a changed one', () => {
    const merged = mergeMessages([message(5), message(6)], [message(3), message(6, { retracted: true }), message(7)])
    expect(merged.map((item) => item.id)).toEqual([3, 5, 6, 7])
    expect(merged.find((item) => item.id === 6)?.retracted).toBe(true)
  })
})

describe('markThreadRead', () => {
  it('clears the thread and takes its unread off the audience and the total', () => {
    const data = {
      items: [thread(1, { unread: 2, audience: 'Clinic' }), thread(2, { unread: 1 })],
      unread: { all: 3, internalTeam: 1, clinic: 2, crew: 0, approver: 0 },
      systemNotifications: 0,
      clinicalKeywords: [],
    } as ThreadsData
    const read = markThreadRead(data, 1)
    expect(read.items[0].unread).toBe(0)
    expect(read.unread).toEqual({ all: 1, internalTeam: 1, clinic: 0, crew: 0, approver: 0 })
    expect(markThreadRead(read, 1)).toBe(read)
  })
})

describe('recordableContacts', () => {
  it('offers the thread’s contacts, or the request’s by audience when the thread has none', () => {
    const maria = person({ kind: 'ClinicContact', name: 'Maria Santos', userId: null, contactId: 31 })
    const crew = person({ kind: 'CrewMember', name: 'Jhiron Santos', userId: null, contactId: 458 })
    expect(recordableContacts(thread(1, { audience: 'Clinic', participants: [person(), maria] }), [maria, crew])).toEqual([maria])
    expect(recordableContacts(thread(1, { audience: 'Crew' }), [maria, crew])).toEqual([crew])
    expect(recordableContacts(thread(1, { audience: 'InternalTeam' }), [maria, crew])).toEqual([])
    expect(contactKey(maria)).not.toBe(contactKey({ kind: 'CrewMember', contactId: 31 }))
  })
})

describe('visibleNotes and isOverdue', () => {
  it('puts open actions first by due date, then the rest newest first', () => {
    const items = [
      note(1),
      note(2, { kind: 'Action', dueDate: '2026-12-20' }),
      note(3, { kind: 'Action', dueDate: '2026-12-10' }),
      note(4, { kind: 'Action', done: true }),
      note(5, { kind: 'Decision' }),
      note(6, { kind: 'Action' }),
    ]
    expect(visibleNotes(items, 'all').map((item) => item.id)).toEqual([3, 2, 6, 5, 4, 1])
    expect(visibleNotes(items, 'Decision').map((item) => item.id)).toEqual([5])
  })

  it('marks only an open action past its due date', () => {
    expect(isOverdue({ kind: 'Action', done: false, dueDate: '2026-12-22' }, '2026-12-23')).toBe(true)
    expect(isOverdue({ kind: 'Action', done: false, dueDate: '2026-12-23' }, '2026-12-23')).toBe(false)
    expect(isOverdue({ kind: 'Action', done: true, dueDate: '2026-12-01' }, '2026-12-23')).toBe(false)
    expect(isOverdue({ kind: 'Decision', done: false, dueDate: '2026-12-01' }, '2026-12-23')).toBe(false)
  })
})

describe('receivedAtIso', () => {
  it('turns a past local time into an ISO moment, and refuses a future or malformed one', () => {
    const now = new Date('2026-12-23T12:00:00')
    expect(receivedAtIso('2026-12-23T09:30', now)).toBe(new Date('2026-12-23T09:30').toISOString())
    expect(receivedAtIso('2026-12-24T09:30', now)).toBeNull()
    expect(receivedAtIso('yesterday', now)).toBeNull()
  })
})
