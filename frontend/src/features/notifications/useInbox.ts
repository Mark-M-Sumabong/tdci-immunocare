import { useCallback, useEffect, useRef, useState } from 'react'
import { describeProblem } from '../medical-requests/services/http.ts'
import { appendInbox, markInbox, refreshInbox, type Inbox } from './inbox.ts'
import type { InboxService } from './inboxService.ts'

/** How often the bell looks for new notices while the page is on screen. */
export const INBOX_POLL_MS = 60_000

/**
 * The bell's notices: read at once, every minute while the page is on screen, and when the user comes back to it. A
 * failed check keeps what was loaded; `error` is only for the panel. An answer asked for before a later change (marking
 * read) is dropped, so an old count can't come back.
 */
export function useInbox(service: InboxService) {
  const [inbox, setInbox] = useState<Inbox | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [markFailed, setMarkFailed] = useState(false)
  const [loadingMore, setLoadingMore] = useState(false)
  const latest = useRef(0)

  const refresh = useCallback(() => {
    const mine = ++latest.current
    service.read(null).then(
      (first) => {
        if (mine === latest.current) {
          setInbox((current) => refreshInbox(current, first))
          setError(null)
        }
      },
      (problem: unknown) => {
        if (mine === latest.current) {
          setError(describeProblem(problem))
        }
      },
    )
  }, [service])

  useEffect(() => {
    const check = () => {
      if (document.visibilityState === 'visible') {
        refresh()
      }
    }
    refresh()
    const timer = window.setInterval(check, INBOX_POLL_MS)
    document.addEventListener('visibilitychange', check)
    return () => {
      latest.current += 1
      window.clearInterval(timer)
      document.removeEventListener('visibilitychange', check)
    }
  }, [refresh])

  const loadMore = async () => {
    const before = inbox?.nextBefore
    if (!before || loadingMore) {
      return
    }
    const mine = ++latest.current
    setLoadingMore(true)
    try {
      const next = await service.read(before)
      if (mine === latest.current) {
        setInbox((current) => (current ? appendInbox(current, next) : next))
        setError(null)
      }
    } catch (problem) {
      if (mine === latest.current) {
        setError(describeProblem(problem))
      }
    } finally {
      setLoadingMore(false)
    }
  }

  const markRead = async (which: { id: number } | { upTo: number }) => {
    latest.current += 1
    setMarkFailed(false)
    try {
      const unread = await service.markRead(which)
      // A check started meanwhile may have read the old state.
      latest.current += 1
      setInbox((current) => (current ? markInbox(current, which, unread) : current))
    } catch {
      setMarkFailed(true)
    }
  }

  return { inbox, error, markFailed, loadingMore, refresh, loadMore, markRead }
}
