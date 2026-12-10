import './FilterTabs.css'

/** One filter, with the number of records it holds (left out when unknown). */
export type FilterTab<Id extends string> = {
  id: Id
  label: string
  count?: number
}

type FilterTabsProps<Id extends string> = {
  tabs: readonly FilterTab<Id>[]
  activeId: Id
  onChange: (id: Id) => void
  /** Names the group, e.g. "Filter by status". */
  label: string
  /** How a count is read out, e.g. (n) => `${n} requests`; the number alone is shown. */
  countText?: (count: number) => string
  className?: string
}

/**
 * Filters over one list, as a row of toggle buttons with counts (aria-pressed on the active one). They filter the
 * same page rather than switching pages, so they are buttons, not links or an ARIA tablist. The row scrolls sideways
 * when it does not fit.
 */
export function FilterTabs<Id extends string>({ tabs, activeId, onChange, label, countText, className }: FilterTabsProps<Id>) {
  return (
    <div className={`filter-tabs${className ? ` ${className}` : ''}`} role="group" aria-label={label}>
      {tabs.map((tab) => {
        const active = tab.id === activeId
        return (
          <button
            key={tab.id}
            type="button"
            className={`filter-tabs__tab${active ? ' filter-tabs__tab--active' : ''}`}
            aria-pressed={active}
            onClick={() => onChange(tab.id)}
          >
            {tab.label}
            {tab.count !== undefined ? (
              <span className="filter-tabs__count">
                <span aria-hidden="true">{tab.count}</span>
                <span className="visually-hidden">{countText ? countText(tab.count) : String(tab.count)}</span>
              </span>
            ) : null}
          </button>
        )
      })}
    </div>
  )
}
