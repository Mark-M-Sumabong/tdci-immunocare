import type { MouseEvent, ReactNode } from 'react'
import { ChevronLeft, ChevronRight, Lock } from 'lucide-react'
import './PageHeader.css'

/** One breadcrumb. The last one is the current page; earlier ones with an href are links. */
export type Breadcrumb = {
  id: string
  label: string
  href?: string
}

type PageHeaderProps = {
  title: string
  /** A decorative icon before the title. */
  icon?: ReactNode
  breadcrumbs?: readonly Breadcrumb[]
  /** Names the breadcrumb navigation, e.g. "Breadcrumb". */
  breadcrumbLabel?: string
  /**
   * Called for a breadcrumb link instead of a full page load (an in-app router). Plain clicks only: Ctrl/Cmd-click
   * and middle-click still open the link in a new tab.
   */
  onNavigate?: (href: string) => void
  /** Shown after the title on the same line, e.g. the record's number and status badge. */
  meta?: ReactNode
  /**
   * Marks the record as closed or read-only, e.g. "Closed": a lock chip after the meta, printed too. `description`
   * is read with it by screen readers and shown as its tooltip, e.g. "No further changes can be made".
   */
  readOnly?: { label: string; description?: string }
  /** Buttons at the end of the row. Hidden when printing. */
  actions?: ReactNode
  className?: string
}

/**
 * The top of a page: breadcrumbs, the page's only h1 with an optional icon, details next to it and the page's
 * actions. Knows nothing about what the page shows; every text comes from the caller (translated).
 */
export function PageHeader({ title, icon, breadcrumbs, breadcrumbLabel, onNavigate, meta, readOnly, actions, className }: PageHeaderProps) {
  const follow = (event: MouseEvent<HTMLAnchorElement>, href: string) => {
    if (!onNavigate || event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
      return
    }
    event.preventDefault()
    onNavigate(href)
  }

  return (
    <header className={`detail-header${className ? ` ${className}` : ''}`}>
      {breadcrumbs && breadcrumbs.length > 0 ? (
        <nav className="detail-header__breadcrumbs print-hidden" aria-label={breadcrumbLabel}>
          <ol>
            {breadcrumbs.map((crumb, index) => {
              const last = index === breadcrumbs.length - 1
              return (
                <li key={crumb.id}>
                  {index === 0 && !last ? <ChevronLeft size={14} aria-hidden="true" /> : null}
                  {index > 0 ? <ChevronRight className="detail-header__separator" size={14} aria-hidden="true" /> : null}
                  {crumb.href && !last ? (
                    <a href={crumb.href} onClick={(event) => follow(event, crumb.href!)}>
                      {crumb.label}
                    </a>
                  ) : (
                    <span aria-current={last ? 'page' : undefined}>{crumb.label}</span>
                  )}
                </li>
              )
            })}
          </ol>
        </nav>
      ) : null}
      <div className="detail-header__row">
        <div className="detail-header__heading">
          <h1 className="detail-header__title">
            {icon ? (
              <span className="detail-header__icon" aria-hidden="true">
                {icon}
              </span>
            ) : null}
            {title}
          </h1>
          {meta ? <div className="detail-header__meta">{meta}</div> : null}
          {readOnly ? (
            <span className="detail-header__read-only" title={readOnly.description}>
              <Lock size={14} aria-hidden="true" />
              {readOnly.label}
              {readOnly.description ? <span className="visually-hidden">: {readOnly.description}</span> : null}
            </span>
          ) : null}
        </div>
        {actions ? <div className="detail-header__actions print-hidden">{actions}</div> : null}
      </div>
    </header>
  )
}
