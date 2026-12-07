import type { MouseEvent, ReactNode } from 'react'
import './RoutedTabs.css'

/** One tab. Each tab is its own address, so it can be bookmarked, shared and reached with Back. */
export type RoutedTab = {
  id: string
  label: string
  href: string
  icon?: ReactNode
}

type RoutedTabsProps = {
  tabs: readonly RoutedTab[]
  activeId: string
  /** Names the navigation, e.g. "Request sections". */
  label: string
  /**
   * Called for a plain click instead of a full page load (an in-app router). Ctrl/Cmd-click and middle-click still
   * open the tab in a new browser tab.
   */
  onNavigate: (href: string) => void
  className?: string
}

/**
 * Tabs that switch between addresses. These are links in a navigation landmark (with aria-current="page" on the
 * active one), not an ARIA tablist: each tab is a separate URL and the page content is replaced, which is what links
 * mean to assistive technology. The row scrolls sideways when the tabs do not fit.
 */
export function RoutedTabs({ tabs, activeId, label, onNavigate, className }: RoutedTabsProps) {
  const follow = (event: MouseEvent<HTMLAnchorElement>, href: string) => {
    if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) {
      return
    }
    event.preventDefault()
    onNavigate(href)
  }

  return (
    <nav className={`routed-tabs print-hidden${className ? ` ${className}` : ''}`} aria-label={label}>
      <ul className="routed-tabs__list">
        {tabs.map((tab) => {
          const active = tab.id === activeId
          return (
            <li key={tab.id}>
              <a
                href={tab.href}
                className={`routed-tabs__tab${active ? ' routed-tabs__tab--active' : ''}`}
                aria-current={active ? 'page' : undefined}
                onClick={(event) => follow(event, tab.href)}
              >
                {tab.icon ? (
                  <span className="routed-tabs__icon" aria-hidden="true">
                    {tab.icon}
                  </span>
                ) : null}
                {tab.label}
              </a>
            </li>
          )
        })}
      </ul>
    </nav>
  )
}
