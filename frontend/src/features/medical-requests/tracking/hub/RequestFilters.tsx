import { RotateCcw, Search, X } from 'lucide-react'
import { useEffect, useId, useState } from 'react'
// The search box's padding must come after the text control's.
import '../../../../components/form/form.css'
import '../../../../components/data/FilterBar.css'
import type { TrackingFilterOptions } from '../types.ts'
import {
  datesOf,
  hasHubFilters,
  HUB_MAX_SEARCH,
  HUB_MIN_SEARCH,
  HUB_RANGES,
  HUB_STATUSES,
  HUB_STATUS_GROUPS,
  isValidRange,
  type HubQuery,
  type HubRange,
  type HubStatus,
} from './hubQuery.ts'
import { ht, hubStatusLabel } from './hubText.ts'

/** Waits this long after the last keystroke before searching. */
const SEARCH_DELAY_MS = 300

type RequestFiltersProps = {
  query: HubQuery
  today: string
  /** Null while loading; the filters then hold only what the address says. */
  options: TrackingFilterOptions | null
  optionsError: boolean
  /** Every change starts again on the first page. */
  onChange: (patch: Partial<HubQuery>) => void
  onReset: () => void
}

/** The hub's filters: a search applied after a pause in typing, a date range, the service type, the clinic and the status. */
export function RequestFilters({ query, today, options, optionsError, onChange, onReset }: RequestFiltersProps) {
  const id = useId()
  const number = (value: string) => (value ? Number(value) : null)
  // A filter from an address whose name isn't known (still loading, or no longer the user's) keeps its place in the list.
  const withCurrent = (items: readonly { id: number; name: string }[], current: number | null) =>
    current !== null && !items.some((item) => item.id === current) ? [...items, { id: current, name: `#${current}` }] : items

  return (
    <form role="search" aria-label={ht('filters.label')} className="filter-bar hub__filters print-hidden" onSubmit={(event) => event.preventDefault()}>
      <SearchBox value={query.q} onSearch={(q) => onChange({ q })} />

      <div className="field hub__filter">
        <label className="field__label" htmlFor={`${id}-range`}>
          {ht('filters.range')}
        </label>
        <select
          id={`${id}-range`}
          className="field__control"
          value={query.range}
          onChange={(event) => {
            const range = event.target.value as HubRange
            // Choosing dates starts from the ones shown now.
            onChange(range === 'custom' ? { range, ...datesOf(query, today) } : { range, from: '', to: '' })
          }}
        >
          {[...Object.keys(HUB_RANGES), 'custom'].map((range) => (
            <option key={range} value={range}>
              {ht(`filters.ranges.${range}`)}
            </option>
          ))}
        </select>
      </div>
      {query.range === 'custom' ? <CustomDates from={query.from} to={query.to} onChange={(from, to) => onChange({ from, to })} /> : null}

      <div className="field hub__filter">
        <label className="field__label" htmlFor={`${id}-service`}>
          {ht('filters.serviceType')}
        </label>
        <select id={`${id}-service`} className="field__control" value={query.serviceType ?? ''} onChange={(event) => onChange({ serviceType: number(event.target.value) })}>
          <option value="">{ht('filters.allServiceTypes')}</option>
          {withCurrent(options?.serviceTypes ?? [], query.serviceType).map((option) => (
            <option key={option.id} value={option.id}>
              {option.name}
            </option>
          ))}
        </select>
      </div>

      <div className="field hub__filter">
        <label className="field__label" htmlFor={`${id}-clinic`}>
          {ht('filters.clinic')}
        </label>
        <select id={`${id}-clinic`} className="field__control" value={query.clinicId ?? ''} onChange={(event) => onChange({ clinicId: number(event.target.value) })}>
          <option value="">{ht('filters.allClinics')}</option>
          {withCurrent(options?.clinics ?? [], query.clinicId).map((option) => (
            <option key={option.id} value={option.id}>
              {option.name}
            </option>
          ))}
        </select>
      </div>

      <div className="field hub__filter">
        <label className="field__label" htmlFor={`${id}-status`}>
          {ht('filters.status')}
        </label>
        <select id={`${id}-status`} className="field__control" value={query.status} onChange={(event) => onChange({ status: event.target.value as HubStatus | '' })}>
          <option value="">{ht('filters.allStatuses')}</option>
          <optgroup label={ht('filters.statusGroups')}>
            {HUB_STATUS_GROUPS.map((status) => (
              <option key={status} value={status}>
                {hubStatusLabel(status)}
              </option>
            ))}
          </optgroup>
          <optgroup label={ht('filters.statuses')}>
            {HUB_STATUSES.map((status) => (
              <option key={status} value={status}>
                {hubStatusLabel(status)}
              </option>
            ))}
          </optgroup>
        </select>
      </div>

      <button type="button" className="button" disabled={!hasHubFilters(query)} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {ht('filters.reset')}
      </button>
      {optionsError ? (
        <p className="field__hint" role="status">
          {ht('filters.optionsFailed')}
        </p>
      ) : null}
    </form>
  )
}

type SearchBoxProps = {
  value: string
  onSearch: (text: string) => void
  /** What is searched, when it isn't requests. */
  placeholder?: string
}

/** Also the Approvals queue's and Crew Medical Records' search. */
export function SearchBox({ value, onSearch, placeholder = ht('filters.searchPlaceholder') }: SearchBoxProps) {
  const id = useId()
  const [input, setInput] = useState(value)
  // A search changed from outside (Reset, a tile, Back) shows in the box; adjusted while rendering, as React advises.
  const [shown, setShown] = useState(value)
  if (value !== shown) {
    setShown(value)
    if (input.trim() !== value) setInput(value)
  }

  useEffect(() => {
    const text = input.trim()
    if (text === value) {
      return undefined
    }
    const timer = window.setTimeout(() => onSearch(text), SEARCH_DELAY_MS)
    return () => window.clearTimeout(timer)
  }, [input, value, onSearch])

  const length = input.trim().length
  const tooShort = length > 0 && length < HUB_MIN_SEARCH
  return (
    <div className="field hub__search">
      <label className="field__label" htmlFor={id}>
        {ht('filters.search')}
      </label>
      <div className="filter-bar__search-box">
        <Search size={16} className="filter-bar__search-icon" aria-hidden="true" />
        <input
          id={id}
          type="search"
          className="field__control filter-bar__search-input"
          value={input}
          maxLength={HUB_MAX_SEARCH}
          placeholder={placeholder}
          autoComplete="off"
          aria-describedby={tooShort ? `${id}-hint` : undefined}
          onChange={(event) => setInput(event.target.value)}
        />
        {input ? (
          <button
            type="button"
            className="filter-bar__search-clear"
            aria-label={ht('filters.clearSearch')}
            onClick={() => {
              setInput('')
              onSearch('')
            }}
          >
            <X size={14} aria-hidden="true" />
          </button>
        ) : null}
      </div>
      {tooShort ? (
        <p id={`${id}-hint`} className="field__hint">
          {ht('filters.searchTooShort', { count: HUB_MIN_SEARCH })}
        </p>
      ) : null}
    </div>
  )
}

type CustomDatesProps = {
  from: string
  to: string
  onChange: (from: string, to: string) => void
  /** What the days are of; when the request was made, unless given. */
  label?: (end: 'from' | 'to') => string
  /** Which days can be asked for, and what to say about others; the hub's two years unless given. */
  isValid?: (from: string, to: string) => boolean
  invalidText?: string
}

/** Two days, applied once both are real and in order: a date being typed isn't asked for. */
export function CustomDates({ from, to, onChange, label = (end) => ht(`filters.${end}`), isValid = isValidRange, invalidText = ht('filters.rangeInvalid') }: CustomDatesProps) {
  const id = useId()
  const [dates, setDates] = useState({ from, to })
  const valid = isValid(dates.from, dates.to)
  const change = (patch: Partial<typeof dates>) => {
    const next = { ...dates, ...patch }
    setDates(next)
    if (isValid(next.from, next.to)) {
      onChange(next.from, next.to)
    }
  }
  return (
    <>
      {(['from', 'to'] as const).map((end) => (
        <div key={end} className="field hub__date">
          <label className="field__label" htmlFor={`${id}-${end}`}>
            {label(end)}
          </label>
          <input
            id={`${id}-${end}`}
            type="date"
            className="field__control"
            value={dates[end]}
            aria-invalid={valid ? undefined : true}
            aria-describedby={valid ? undefined : `${id}-error`}
            onChange={(event) => change({ [end]: event.target.value })}
          />
        </div>
      ))}
      {valid ? null : (
        <p id={`${id}-error`} className="field__error hub__date-error" role="alert">
          {invalidText}
        </p>
      )}
    </>
  )
}
