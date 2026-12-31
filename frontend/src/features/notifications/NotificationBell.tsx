import { useEffect, useId, useRef, useState } from 'react'
import { Bell } from 'lucide-react'
import { t } from '../../i18n/i18n.ts'
import { navigate } from '../../routes/appRoute.ts'
import { formatMoment } from '../medical-requests/create/format.ts'
import { inboxPath, inboxText, type InboxItem } from './inbox.ts'
import { apiInboxService, type InboxService } from './inboxService.ts'
import { useInbox } from './useInbox.ts'
import './notifications.css'

const text = (key: string, options?: Record<string, unknown>) => t(`notifications.${key}`, options)

/** Above this the badge shows "99+". */
const MAX_COUNT = 99

/**
 * The header's bell (medical-request-actions.md, Part 2, Module F1): how many notices are unread, and a panel with them,
 * newest first. Opening one marks it read and leads to what it is about.
 */
export function NotificationBell({ service = apiInboxService }: { service?: InboxService }) {
  const { inbox, error, markFailed, loadingMore, refresh, loadMore, markRead } = useInbox(service)
  const [open, setOpen] = useState(false)
  const container = useRef<HTMLDivElement>(null)
  const toggle = useRef<HTMLButtonElement>(null)
  const panelId = useId()

  useEffect(() => {
    if (!open) {
      return
    }
    const onPointerDown = (event: PointerEvent) => {
      if (!container.current?.contains(event.target as Node)) {
        setOpen(false)
      }
    }
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') {
        setOpen(false)
        toggle.current?.focus()
      }
    }
    document.addEventListener('pointerdown', onPointerDown)
    document.addEventListener('keydown', onKeyDown)
    return () => {
      document.removeEventListener('pointerdown', onPointerDown)
      document.removeEventListener('keydown', onKeyDown)
    }
  }, [open])

  const unread = inbox?.unread ?? 0
  const items = inbox?.items ?? []

  const follow = (item: InboxItem) => {
    if (!item.read) {
      void markRead({ id: item.id })
    }
    setOpen(false)
    const path = inboxPath(item)
    if (path) {
      navigate(path)
    }
  }

  return (
    <div className="notifications" ref={container}>
      <button
        ref={toggle}
        type="button"
        className="icon-button"
        aria-label={inbox ? text('open', { count: unread }) : text('openUnknown')}
        aria-expanded={open}
        aria-controls={open ? panelId : undefined}
        onClick={() => {
          if (!open) {
            refresh()
          }
          setOpen(!open)
        }}
      >
        <Bell size={20} aria-hidden="true" />
        {unread > 0 ? (
          <span className="badge" aria-hidden="true">
            {unread > MAX_COUNT ? `${MAX_COUNT}+` : unread}
          </span>
        ) : null}
      </button>

      {open ? (
        <section id={panelId} className="notifications__panel" aria-label={text('title')}>
          <header className="notifications__header">
            <h2 className="notifications__title">{text('title')}</h2>
            {unread > 0 && items.length > 0 ? (
              <button type="button" className="button button--small" onClick={() => void markRead({ upTo: items[0].id })}>
                {text('markAll')}
              </button>
            ) : null}
          </header>
          {markFailed ? (
            <p className="notifications__problem" role="alert">
              {text('markFailed')}
            </p>
          ) : null}
          {error ? (
            <div className="notifications__problem" role="alert">
              <p>{text('failed', { message: error })}</p>
              <button type="button" className="button button--small" onClick={refresh}>
                {text('retry')}
              </button>
            </div>
          ) : null}
          {!inbox ? (
            error ? null : (
              <p className="notifications__status" role="status">
                {text('loading')}
              </p>
            )
          ) : items.length === 0 ? (
            <p className="notifications__status">{text('none')}</p>
          ) : (
            <ul className="notifications__list">
              {items.map((item) => (
                <li key={item.id}>
                  <button type="button" className={`notifications__item${item.read ? '' : ' notifications__item--unread'}`} onClick={() => follow(item)}>
                    {item.read ? null : <span className="visually-hidden">{text('unread')}</span>}
                    <span className="notifications__text">{inboxText(item)}</span>
                    <span className="notifications__meta">
                      <span>{item.requestNumber ?? item.summary?.number ?? item.crewRecord?.employeeNumber}</span>
                      <time dateTime={item.createdAt}>{formatMoment(item.createdAt)}</time>
                    </span>
                  </button>
                </li>
              ))}
            </ul>
          )}
          {inbox?.nextBefore ? (
            <button type="button" className="button button--small notifications__more" disabled={loadingMore} onClick={() => void loadMore()}>
              {text(loadingMore ? 'loadingMore' : 'more')}
            </button>
          ) : null}
        </section>
      ) : null}
    </div>
  )
}
