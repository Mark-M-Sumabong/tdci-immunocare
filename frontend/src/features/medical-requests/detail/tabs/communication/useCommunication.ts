import { useCallback, useEffect, useRef, useState } from 'react'
import { useRefreshOnReturn } from '../../../../../hooks/useRefreshOnReturn.ts'
import { problemCode, problemText } from './communicationText.ts'
import {
  firstMessageId,
  lastMessageId,
  markThreadRead,
  mergeMessages,
  replaceThread,
  type PendingMessage,
} from './conversation.ts'
import type { CommunicationServices } from './services/index.ts'
import { CommunicationProblem, newIdempotencyKey } from './services/shared.ts'
import {
  POLL_INTERVAL_MS,
  type AudienceFilter,
  type CreateThreadInput,
  type Message,
  type MessageFile,
  type NoteItemInput,
  type NoteItemsData,
  type Notification,
  type OutgoingKind,
  type PostMessageInput,
  type SystemNotification,
  type ThreadsData,
  type UpdateNoteItemInput,
  type UpdateThreadInput,
} from './types.ts'

/** A part of the tab that loads on its own, so one failing leaves the others on screen. */
export type Load<T> = { kind: 'loading' } | { kind: 'loaded'; value: T } | { kind: 'error'; message: string }

/** The open thread's messages. */
export type Conversation = {
  threadId: number
  status: 'loading' | 'loaded' | 'error'
  error: string | null
  messages: Message[]
  hasOlder: boolean
  older: 'idle' | 'loading' | 'error'
  /** Being sent, shown after the messages until the server's copy arrives. */
  pending: PendingMessage[]
  /** Raised when messages arrive at the end (a send, a poll): the view scrolls to the newest. */
  arrivals: number
}

/** A command's result: null when it worked, else the sentence to show. */
export type Outcome = string | null

export type CommunicationTabState = {
  threads: Load<ThreadsData>
  filter: AudienceFilter
  setFilter: (filter: AudienceFilter) => void
  selectedId: number | null
  select: (threadId: number | null) => void
  conversation: Conversation | null
  loadOlder: () => void
  notes: Load<NoteItemsData>
  mentions: Load<Notification[]>
  system: Load<SystemNotification[]>
  /** The message to scroll to and highlight (from a note or a notification), once its thread is open. */
  focusMessageId: number | null
  openMessage: (threadId: number, messageId: number | null) => void
  clearFocus: () => void
  send: (input: PostMessageInput, display: { files: readonly MessageFile[]; recordedFrom: string | null }) => Promise<Outcome>
  edit: (message: Message, body: string) => Promise<Outcome>
  retract: (message: Message) => Promise<Outcome>
  createThread: (input: CreateThreadInput, key: string) => Promise<Outcome>
  updateThread: (threadId: number, input: UpdateThreadInput) => Promise<Outcome>
  saveNote: (input: NoteItemInput, key: string) => Promise<Outcome>
  updateNote: (itemId: number, input: UpdateNoteItemInput) => Promise<Outcome>
  sendOutgoing: (kind: OutgoingKind, body: string, key: string) => Promise<Outcome>
  openNotification: (notification: Notification) => void
  retry: () => void
  retryNotes: () => void
  retryMentions: () => void
  retrySystem: () => void
}

/**
 * The Notes & Communication tab's state (section 19, B7). It loads the threads, the notes and the viewer's mentions;
 * the open thread's newest page, older pages on request, and new messages every 30 seconds while the thread is open and
 * the browser tab is visible (only `after` the newest, so most polls are empty). Coming back to the window refreshes
 * everything; sending refreshes the thread at once. A message being sent shows straight away and is taken back if
 * sending fails.
 */
export function useCommunicationTab(requestId: number, services: CommunicationServices): CommunicationTabState {
  const [threads, setThreads] = useState<Load<ThreadsData>>({ kind: 'loading' })
  const [filter, setFilterState] = useState<AudienceFilter>('all')
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const [conversation, setConversation] = useState<Conversation | null>(null)
  const [notes, setNotes] = useState<Load<NoteItemsData>>({ kind: 'loading' })
  const [mentions, setMentions] = useState<Load<Notification[]>>({ kind: 'loading' })
  const [system, setSystem] = useState<Load<SystemNotification[]>>({ kind: 'loading' })
  const [focusMessageId, setFocusMessageId] = useState<number | null>(null)
  const lastLoadedAt = useRef(0)
  // The latest conversation, for callbacks that must not restart when it changes.
  const conversationRef = useRef<Conversation | null>(null)
  useEffect(() => {
    conversationRef.current = conversation
  }, [conversation])
  // The newest message the server knows this viewer read, per thread: marking read again is skipped.
  const markedRead = useRef(new Map<number, number>())
  const systemLoaded = useRef(false)

  const loadThreads = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const value = await services.threads.list(requestId, signal)
        if (!signal?.aborted) {
          setThreads({ kind: 'loaded', value })
          lastLoadedAt.current = Date.now()
        }
      } catch (error) {
        if (!signal?.aborted) {
          setThreads((current) => (current.kind === 'loaded' ? current : { kind: 'error', message: problemText(error) }))
        }
      }
    },
    [requestId, services],
  )

  const loadNotes = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const value = await services.noteItems.list(requestId, signal)
        if (!signal?.aborted) setNotes({ kind: 'loaded', value })
      } catch (error) {
        if (!signal?.aborted) setNotes((current) => (current.kind === 'loaded' ? current : { kind: 'error', message: problemText(error) }))
      }
    },
    [requestId, services],
  )

  const loadMentions = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const value = await services.notifications.mine(requestId, signal)
        if (!signal?.aborted) setMentions({ kind: 'loaded', value })
      } catch (error) {
        if (!signal?.aborted) setMentions((current) => (current.kind === 'loaded' ? current : { kind: 'error', message: problemText(error) }))
      }
    },
    [requestId, services],
  )

  const loadSystem = useCallback(
    async (signal?: AbortSignal) => {
      try {
        const value = await services.notifications.system(requestId, signal)
        if (!signal?.aborted) setSystem({ kind: 'loaded', value })
      } catch (error) {
        if (!signal?.aborted) setSystem((current) => (current.kind === 'loaded' ? current : { kind: 'error', message: problemText(error) }))
      }
    },
    [requestId, services],
  )

  // First load: the threads, notes and mentions together.
  useEffect(() => {
    const controller = new AbortController()
    void loadThreads(controller.signal)
    void loadNotes(controller.signal)
    void loadMentions(controller.signal)
    return () => controller.abort()
  }, [loadThreads, loadNotes, loadMentions])

  // The System Notifications load when first shown.
  useEffect(() => {
    if (filter !== 'system' || systemLoaded.current) {
      return
    }
    systemLoaded.current = true
    const controller = new AbortController()
    void loadSystem(controller.signal)
    return () => controller.abort()
  }, [filter, loadSystem])

  /** Marks the thread read up to its newest message, once per newest message. */
  const markRead = useCallback(
    (threadId: number, messages: readonly Message[]) => {
      const last = lastMessageId(messages)
      if (last === null || (markedRead.current.get(threadId) ?? 0) >= last) {
        return
      }
      markedRead.current.set(threadId, last)
      services.messages.markRead(threadId, last).then(
        () => setThreads((current) => (current.kind === 'loaded' ? { kind: 'loaded', value: markThreadRead(current.value, threadId) } : current)),
        // Not fatal: the next visit marks it again.
        () => markedRead.current.delete(threadId),
      )
    },
    [services],
  )

  // Opening a thread loads its newest page.
  useEffect(() => {
    if (selectedId === null) {
      setConversation(null)
      return
    }
    const controller = new AbortController()
    setConversation({ threadId: selectedId, status: 'loading', error: null, messages: [], hasOlder: false, older: 'idle', pending: [], arrivals: 0 })
    services.messages.list(selectedId, {}, controller.signal).then(
      (page) => {
        if (controller.signal.aborted) return
        setConversation((current) =>
          current && current.threadId === selectedId
            ? { ...current, status: 'loaded', messages: mergeMessages([], page.items), hasOlder: page.hasOlder, arrivals: current.arrivals + 1 }
            : current,
        )
        markRead(selectedId, page.items)
      },
      (error) => {
        if (controller.signal.aborted) return
        setConversation((current) => (current && current.threadId === selectedId ? { ...current, status: 'error', error: problemText(error) } : current))
      },
    )
    return () => controller.abort()
  }, [selectedId, services, markRead])

  /** Fetches what is new in the open thread (`after` its newest message) and adds it at the end. */
  const pollThread = useCallback(async () => {
    const current = conversationRef.current
    if (!current || current.status !== 'loaded') {
      return
    }
    const after = lastMessageId(current.messages)
    try {
      const page = await services.messages.list(current.threadId, after === null ? {} : { after })
      if (page.items.length === 0) {
        return
      }
      setConversation((latest) =>
        latest && latest.threadId === current.threadId
          ? { ...latest, messages: mergeMessages(latest.messages, page.items), arrivals: latest.arrivals + 1 }
          : latest,
      )
      markRead(current.threadId, mergeMessages(current.messages, page.items))
    } catch {
      // A failed poll is retried at the next tick; the screen keeps what it has.
    }
  }, [services, markRead])

  /** Reloads one message's thread page from the start (after an edit or a retraction changed it). */
  const reloadThread = useCallback(async () => {
    const current = conversationRef.current
    if (!current) {
      return
    }
    try {
      const page = await services.messages.list(current.threadId, {})
      setConversation((latest) =>
        latest && latest.threadId === current.threadId ? { ...latest, messages: mergeMessages(latest.messages, page.items) } : latest,
      )
    } catch {
      // Kept as it is; the next poll or visit catches up.
    }
  }, [services])

  // B7: the open thread is polled every 30 seconds while the browser tab is visible.
  useEffect(() => {
    if (selectedId === null) {
      return
    }
    const timer = window.setInterval(() => {
      if (document.visibilityState === 'visible') {
        void pollThread()
      }
    }, POLL_INTERVAL_MS)
    return () => window.clearInterval(timer)
  }, [selectedId, pollThread])

  const refreshAll = useCallback(() => {
    void loadThreads()
    void loadNotes()
    void loadMentions()
    void pollThread()
    if (systemLoaded.current) {
      void loadSystem()
    }
  }, [loadThreads, loadNotes, loadMentions, loadSystem, pollThread])

  // Coming back to the window refreshes, debounced and skipped when the last load is recent.
  useRefreshOnReturn(true, refreshAll, lastLoadedAt)

  const loadOlder = useCallback(() => {
    const current = conversationRef.current
    if (!current || !current.hasOlder || current.older === 'loading') {
      return
    }
    const before = firstMessageId(current.messages)
    if (before === null) {
      return
    }
    setConversation({ ...current, older: 'loading' })
    services.messages.list(current.threadId, { before }).then(
      (page) =>
        setConversation((latest) =>
          latest && latest.threadId === current.threadId
            ? { ...latest, messages: mergeMessages(latest.messages, page.items), hasOlder: page.hasOlder, older: 'idle' }
            : latest,
        ),
      () => setConversation((latest) => (latest && latest.threadId === current.threadId ? { ...latest, older: 'error' } : latest)),
    )
  }, [services])

  const select = useCallback((threadId: number | null) => {
    setSelectedId(threadId)
    setFocusMessageId(null)
  }, [])

  const setFilter = useCallback((next: AudienceFilter) => {
    setFilterState(next)
  }, [])

  const openMessage = useCallback((threadId: number, messageId: number | null) => {
    setFilterState((current) => (current === 'system' ? 'all' : current))
    setSelectedId(threadId)
    setFocusMessageId(messageId)
  }, [])

  const send = useCallback(
    async (input: PostMessageInput, display: { files: readonly MessageFile[]; recordedFrom: string | null }): Promise<Outcome> => {
      const current = conversationRef.current
      if (!current) {
        return null
      }
      const pending: PendingMessage = {
        key: newIdempotencyKey(),
        threadId: current.threadId,
        body: input.body,
        files: display.files,
        recordedFrom: display.recordedFrom,
        sentAt: new Date().toISOString(),
      }
      const withPending = (change: (list: PendingMessage[]) => PendingMessage[]) =>
        setConversation((latest) => (latest && latest.threadId === pending.threadId ? { ...latest, pending: change(latest.pending), arrivals: latest.arrivals + 1 } : latest))
      withPending((list) => [...list, pending])
      try {
        await services.messages.post(pending.threadId, input, pending.key)
        await pollThread()
        withPending((list) => list.filter((item) => item.key !== pending.key))
        void loadThreads()
        void loadMentions()
        return null
      } catch (error) {
        // Rolled back: the message leaves the list and the caller puts the text back in the box.
        withPending((list) => list.filter((item) => item.key !== pending.key))
        if (problemCode(error) === CommunicationProblem.ThreadClosed) {
          void loadThreads()
        }
        return problemText(error)
      }
    },
    [services, pollThread, loadThreads, loadMentions],
  )

  const edit = useCallback(
    async (message: Message, body: string): Promise<Outcome> => {
      try {
        await services.messages.edit(message.id, body, message.version)
        await reloadThread()
        return null
      } catch (error) {
        // A stale copy, or a window that closed while the box was open: the message is shown as it is now.
        const code = problemCode(error)
        if (code === CommunicationProblem.Stale || code === CommunicationProblem.EditWindow || code === CommunicationProblem.Retracted) {
          await reloadThread()
        }
        return problemText(error)
      }
    },
    [services, reloadThread],
  )

  const retract = useCallback(
    async (message: Message): Promise<Outcome> => {
      try {
        await services.messages.retract(message.id, message.version)
        await reloadThread()
        void loadNotes()
        return null
      } catch (error) {
        await reloadThread()
        return problemText(error)
      }
    },
    [services, reloadThread, loadNotes],
  )

  const createThread = useCallback(
    async (input: CreateThreadInput, key: string): Promise<Outcome> => {
      try {
        const change = await services.threads.create(requestId, input, key)
        await loadThreads()
        setFilterState((current) => (current === 'all' || current === input.audience ? current : 'all'))
        if (change.threadId != null) {
          setSelectedId(change.threadId)
          setFocusMessageId(null)
        }
        void loadMentions()
        return null
      } catch (error) {
        return problemText(error)
      }
    },
    [services, requestId, loadThreads, loadMentions],
  )

  const updateThread = useCallback(
    async (threadId: number, input: UpdateThreadInput): Promise<Outcome> => {
      try {
        const change = await services.threads.update(threadId, input)
        setThreads((current) =>
          current.kind === 'loaded'
            ? {
                kind: 'loaded',
                value: replaceThread(current.value, threadId, (thread) => ({
                  ...thread,
                  subject: input.subject ?? thread.subject,
                  status: input.status ?? thread.status,
                  sensitivity: input.sensitivity ?? thread.sensitivity,
                  version: change.version ?? thread.version,
                })),
              }
            : current,
        )
        void loadThreads()
        return null
      } catch (error) {
        void loadThreads()
        return problemText(error)
      }
    },
    [services, loadThreads],
  )

  const saveNote = useCallback(
    async (input: NoteItemInput, key: string): Promise<Outcome> => {
      try {
        await services.noteItems.create(requestId, input, key)
        await loadNotes()
        return null
      } catch (error) {
        return problemText(error)
      }
    },
    [services, requestId, loadNotes],
  )

  const updateNote = useCallback(
    async (itemId: number, input: UpdateNoteItemInput): Promise<Outcome> => {
      try {
        await services.noteItems.update(itemId, input)
        await loadNotes()
        return null
      } catch (error) {
        void loadNotes()
        return problemText(error)
      }
    },
    [services, loadNotes],
  )

  const sendOutgoing = useCallback(
    async (kind: OutgoingKind, body: string, key: string): Promise<Outcome> => {
      try {
        const change = await services.outgoing.send(requestId, kind, body, key)
        await loadThreads()
        if (change.threadId != null) {
          setFilterState('all')
          setSelectedId(change.threadId)
          setFocusMessageId(change.messageId ?? null)
          if (change.threadId === conversationRef.current?.threadId) {
            await pollThread()
          }
        }
        void loadMentions()
        return null
      } catch (error) {
        return problemText(error)
      }
    },
    [services, requestId, loadThreads, loadMentions, pollThread],
  )

  const openNotification = useCallback(
    (notification: Notification) => {
      if (notification.threadId != null) {
        openMessage(notification.threadId, notification.messageId ?? null)
      }
      if (!notification.read) {
        setMentions((current) =>
          current.kind === 'loaded' ? { kind: 'loaded', value: current.value.map((item) => (item.id === notification.id ? { ...item, read: true } : item)) } : current,
        )
        services.notifications.markRead(notification.id).catch(() => void loadMentions())
      }
    },
    [services, openMessage, loadMentions],
  )

  const retry = useCallback(() => {
    setThreads({ kind: 'loading' })
    void loadThreads()
  }, [loadThreads])

  return {
    threads,
    filter,
    setFilter,
    selectedId,
    select,
    conversation,
    loadOlder,
    notes,
    mentions,
    system,
    focusMessageId,
    openMessage,
    clearFocus: () => setFocusMessageId(null),
    send,
    edit,
    retract,
    createThread,
    updateThread,
    saveNote,
    updateNote,
    sendOutgoing,
    openNotification,
    retry,
    retryNotes: () => {
      setNotes({ kind: 'loading' })
      void loadNotes()
    },
    retryMentions: () => {
      setMentions({ kind: 'loading' })
      void loadMentions()
    },
    retrySystem: () => {
      setSystem({ kind: 'loading' })
      void loadSystem()
    },
  }
}
