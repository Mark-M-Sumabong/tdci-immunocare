import { useEffect, useRef, useState } from 'react'
import { problemText } from '../../detail/tabs/communication/communicationText.ts'
import { firstMessageId, lastMessageId, mergeMessages } from '../../detail/tabs/communication/conversation.ts'
import type { MessagesService } from '../../detail/tabs/communication/services/messagesService.ts'
import type { Message } from '../../detail/tabs/communication/types.ts'

export type ThreadMessages = {
  status: 'loading' | 'loaded' | 'error'
  messages: readonly Message[]
  error: string | null
  hasOlder: boolean
  loadOlder: () => void
  loadingOlder: boolean
  retry: () => void
  edit: (message: Message, body: string) => Promise<string | null>
  retract: (message: Message) => Promise<string | null>
}

type Loaded = { key: string; messages: readonly Message[]; hasOlder: boolean; error: string | null }

/**
 * One conversation's messages: its newest page, and older ones on request. It is read again when `round` goes up, and
 * marked read up to its newest message. Writing in it goes on in Notes & Communication.
 */
export function useThreadMessages(threadId: number | null, round: number, service: MessagesService): ThreadMessages {
  const [again, setAgain] = useState(0)
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  const [loadingOlder, setLoadingOlder] = useState(false)
  const key = `${threadId}-${round}-${again}`
  const current = useRef(key)

  useEffect(() => {
    current.current = key
    if (threadId === null) {
      return
    }
    const controller = new AbortController()
    service.list(threadId, {}, controller.signal).then(
      (page) => {
        if (controller.signal.aborted) return
        const messages = mergeMessages([], page.items)
        setLoaded({ key, messages, hasOlder: page.hasOlder, error: null })
        const last = lastMessageId(messages)
        if (last !== null) {
          // Not fatal: the next visit marks it again.
          service.markRead(threadId, last).catch(() => undefined)
        }
      },
      (error: unknown) => {
        if (!controller.signal.aborted) setLoaded({ key, messages: [], hasOlder: false, error: problemText(error) })
      },
    )
    return () => controller.abort()
  }, [key, threadId, service])

  // Another conversation never shows the last one's messages; the same one keeps them while it is read again.
  const shown = loaded && loaded.key.startsWith(`${threadId}-`) ? loaded : null

  const loadOlder = () => {
    const before = shown ? firstMessageId(shown.messages) : null
    if (threadId === null || before === null || loadingOlder) {
      return
    }
    const asked = key
    setLoadingOlder(true)
    service
      .list(threadId, { before })
      .then(
        (page) => {
          if (current.current === asked) {
            setLoaded((latest) => (latest ? { ...latest, messages: mergeMessages(latest.messages, page.items), hasOlder: page.hasOlder } : latest))
          }
        },
        // The button stays, to try again.
        () => undefined,
      )
      .finally(() => setLoadingOlder(false))
  }

  /** The conversation is read again either way: after a refusal it shows how the message stands now. */
  const change = async (send: () => Promise<unknown>) => {
    try {
      await send()
      return null
    } catch (error: unknown) {
      return problemText(error)
    } finally {
      setAgain((count) => count + 1)
    }
  }

  return {
    status: !shown ? 'loading' : shown.error ? 'error' : 'loaded',
    messages: shown?.messages ?? [],
    error: shown?.error ?? null,
    hasOlder: shown?.hasOlder ?? false,
    loadOlder,
    loadingOlder,
    retry: () => setAgain((count) => count + 1),
    edit: (message, body) => change(() => service.edit(message.id, body, message.version)),
    retract: (message) => change(() => service.retract(message.id, message.version)),
  }
}
