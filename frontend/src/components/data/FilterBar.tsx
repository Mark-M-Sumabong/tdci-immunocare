import { Search, X } from 'lucide-react'
import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import type { SelectOption } from '../form/SelectField.tsx'
import { hasFilters, isDay, type FilterQuery } from './filterQuery.ts'
import '../form/form.css'
import './FilterBar.css'

export type FilterBarTexts = {
  /** Names the search region, e.g. "Filter the audit trail". */
  label: string
  category: string
  /** The first choice, no category, e.g. "All Actions". */
  allCategories: string
  from: string
  to: string
  search: string
  searchPlaceholder: string
  clearSearch: string
  clearFilters: string
}

type FilterBarProps = {
  value: FilterQuery
  /** Every change starts again on the first page. */
  onChange: (value: FilterQuery) => void
  /** The categories to choose from (value and translated label); the server decides which a viewer gets. */
  categories: readonly SelectOption[]
  texts: FilterBarTexts
  /** The pause after typing before the search is applied. */
  searchDelayMs?: number
  maxSearchLength?: number
  disabled?: boolean
  className?: string
}

/**
 * A list's filters: a category, a date range and a search. The search is applied after a pause in typing (or at once
 * with Enter); the other filters at once. It holds no list state of its own beyond the text being typed: the caller
 * keeps `value` (for example in the address, with `useFilterQuery`) and loads the list.
 */
export function FilterBar({
  value,
  onChange,
  categories,
  texts,
  searchDelayMs = 300,
  maxSearchLength = 100,
  disabled = false,
  className,
}: FilterBarProps) {
  const id = useId()
  const [searchInput, setSearchInput] = useState(value.search)
  const latest = useRef(value)

  useEffect(() => {
    latest.current = value
  }, [value])

  // A search changed from outside (a cleared filter, Back) shows in the box; adjusted while rendering, as React advises.
  const [shownSearch, setShownSearch] = useState(value.search)
  if (value.search !== shownSearch) {
    setShownSearch(value.search)
    if (searchInput.trim() !== value.search) setSearchInput(value.search)
  }

  useEffect(() => {
    const text = searchInput.trim()
    if (text === latest.current.search) return undefined
    const timer = window.setTimeout(() => onChange({ ...latest.current, search: text, page: 1 }), searchDelayMs)
    return () => window.clearTimeout(timer)
  }, [searchInput, searchDelayMs, onChange])

  const change = (patch: Partial<FilterQuery>) => onChange({ ...value, ...patch, page: 1 })
  const day = (text: string) => (isDay(text) ? text : '')

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (searchInput.trim() !== value.search) change({ search: searchInput.trim() })
  }

  const clearAll = () => {
    setSearchInput('')
    onChange({ category: '', from: '', to: '', search: '', page: 1 })
  }

  return (
    <form role="search" aria-label={texts.label} className={`filter-bar${className ? ` ${className}` : ''}`} onSubmit={submit}>
      <div className="field filter-bar__category">
        <label className="field__label" htmlFor={`${id}-category`}>
          {texts.category}
        </label>
        <select
          id={`${id}-category`}
          className="field__control"
          value={value.category}
          disabled={disabled}
          onChange={(event) => change({ category: event.target.value })}
        >
          <option value="">{texts.allCategories}</option>
          {categories.map((option) => (
            <option key={option.value} value={option.value}>
              {option.label}
            </option>
          ))}
        </select>
      </div>

      <div className="field filter-bar__date">
        <label className="field__label" htmlFor={`${id}-from`}>
          {texts.from}
        </label>
        <input
          id={`${id}-from`}
          type="date"
          className="field__control"
          value={value.from}
          max={value.to || undefined}
          disabled={disabled}
          onChange={(event) => change({ from: day(event.target.value) })}
        />
      </div>

      <div className="field filter-bar__date">
        <label className="field__label" htmlFor={`${id}-to`}>
          {texts.to}
        </label>
        <input
          id={`${id}-to`}
          type="date"
          className="field__control"
          value={value.to}
          min={value.from || undefined}
          disabled={disabled}
          onChange={(event) => change({ to: day(event.target.value) })}
        />
      </div>

      <div className="field filter-bar__search">
        <label className="field__label" htmlFor={`${id}-search`}>
          {texts.search}
        </label>
        <div className="filter-bar__search-box">
          <Search size={16} className="filter-bar__search-icon" aria-hidden="true" />
          <input
            id={`${id}-search`}
            type="search"
            className="field__control filter-bar__search-input"
            value={searchInput}
            maxLength={maxSearchLength}
            placeholder={texts.searchPlaceholder}
            disabled={disabled}
            onChange={(event) => setSearchInput(event.target.value)}
          />
          {searchInput ? (
            <button
              type="button"
              className="filter-bar__search-clear"
              aria-label={texts.clearSearch}
              disabled={disabled}
              onClick={() => {
                setSearchInput('')
                change({ search: '' })
              }}
            >
              <X size={14} aria-hidden="true" />
            </button>
          ) : null}
        </div>
      </div>

      {hasFilters(value) ? (
        <button type="button" className="button button--small filter-bar__clear" disabled={disabled} onClick={clearAll}>
          {texts.clearFilters}
        </button>
      ) : null}
    </form>
  )
}
