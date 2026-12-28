import { RotateCcw } from 'lucide-react'
import { useId } from 'react'
import '../../../../components/form/form.css'
import '../../../../components/data/FilterBar.css'
import { ht } from '../../tracking/hub/hubText.ts'
import { CustomDates, SearchBox } from '../../tracking/hub/RequestFilters.tsx'
import { priorityLabel } from '../../detail/detailText.ts'
import type { ApprovalsFilterOptions } from '../types.ts'
import {
  hasQueueFilters,
  NO_FILTERS,
  QUEUE_PRIORITIES,
  QUEUE_RANGES,
  queueDates,
  URGENT_OR_CRITICAL,
  type QueueFilters,
  type QueuePriority,
  type QueueRange,
} from './queueQuery.ts'
import { qt } from './queueText.ts'

const PRIORITY_NAMES = { critical: 'Critical', urgent: 'Urgent', standard: 'Standard' } as const

const priorityText = (priority: QueuePriority) => (priority === URGENT_OR_CRITICAL ? qt(`filters.${priority}`) : priorityLabel(PRIORITY_NAMES[priority]))

type ApprovalFiltersProps = {
  query: QueueFilters
  /** The dates are of the decision, not of the submission. */
  decided?: boolean
  /** The list's orders; left out for a list with only one. */
  sort?: { value: string; options: readonly string[]; onChange: (sort: string) => void }
  today: string
  /** Null while loading; the filters then hold only what the address says. */
  options: ApprovalsFilterOptions | null
  optionsError: boolean
  /** Every change starts again on the first page. */
  onChange: (patch: Partial<QueueFilters>) => void
}

/** The filters of the queue and of the clarifications, and the queue's order. The search and the dates are the hub's own controls. */
export function ApprovalFilters({ query, decided = false, sort, today, options, optionsError, onChange }: ApprovalFiltersProps) {
  const what = qt(decided ? 'filters.decided' : 'filters.submitted')
  return (
    <form role="search" aria-label={qt('filters.label')} className="filter-bar hub__filters print-hidden" onSubmit={(event) => event.preventDefault()}>
      <SearchBox value={query.q} onSearch={(q) => onChange({ q })} />
      <Choice label={qt('filters.department')} all={qt('filters.allDepartments')} items={options?.departments} value={query.department} onChange={(department) => onChange({ department })} />
      <Select
        label={what}
        value={query.range}
        options={QUEUE_RANGES.map((range) => ({ value: range, label: range === 'any' ? qt('filters.anyTime') : ht(`filters.ranges.${range}`) }))}
        onChange={(range: QueueRange) => {
          // Choosing dates starts from the ones shown now.
          const shown = queueDates(query, today)
          onChange(range === 'custom' ? { range, from: shown.from ?? today, to: shown.to ?? today } : { range, from: '', to: '' })
        }}
      />
      {query.range === 'custom' ? (
        <CustomDates from={query.from} to={query.to} onChange={(from, to) => onChange({ from, to })} label={(end) => qt(`filters.dates.${end}`, { what })} />
      ) : null}
      <Choice label={ht('filters.serviceType')} all={ht('filters.allServiceTypes')} items={options?.serviceTypes} value={query.serviceType} onChange={(serviceType) => onChange({ serviceType })} />
      <Select
        label={qt('filters.priority')}
        value={query.priority}
        options={[{ value: '' as const, label: qt('filters.allPriorities') }, ...QUEUE_PRIORITIES.map((value) => ({ value, label: priorityText(value) }))]}
        onChange={(priority: QueuePriority | '') => onChange({ priority })}
      />
      <Choice label={ht('filters.clinic')} all={ht('filters.allClinics')} items={options?.clinics} value={query.clinicId} onChange={(clinicId) => onChange({ clinicId })} />
      {sort ? (
        <Select label={qt('filters.sort')} value={sort.value} options={sort.options.map((value) => ({ value, label: qt(`filters.sorts.${value}`) }))} onChange={sort.onChange} />
      ) : null}
      <button type="button" className="button" disabled={!hasQueueFilters(query)} onClick={() => onChange(NO_FILTERS)}>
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

type SelectProps<Value extends string> = {
  label: string
  value: Value
  options: readonly { value: Value; label: string }[]
  onChange: (value: Value) => void
}

function Select<Value extends string>({ label, value, options, onChange }: SelectProps<Value>) {
  const id = useId()
  return (
    <div className="field hub__filter">
      <label className="field__label" htmlFor={id}>
        {label}
      </label>
      <select id={id} className="field__control" value={value} onChange={(event) => onChange(event.target.value as Value)}>
        {options.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>
    </div>
  )
}

type ChoiceProps = {
  label: string
  all: string
  items: readonly { id: number; name: string }[] | undefined
  value: number | null
  onChange: (id: number | null) => void
}

/** One of the names the user's requests have. One from an address whose name isn't known yet keeps its place in the list. */
function Choice({ label, all, items = [], value, onChange }: ChoiceProps) {
  const known = value === null || items.some((item) => item.id === value) ? items : [...items, { id: value, name: `#${value}` }]
  return (
    <Select
      label={label}
      value={value === null ? '' : String(value)}
      options={[{ value: '', label: all }, ...known.map((item) => ({ value: String(item.id), label: item.name }))]}
      onChange={(id) => onChange(id ? Number(id) : null)}
    />
  )
}
