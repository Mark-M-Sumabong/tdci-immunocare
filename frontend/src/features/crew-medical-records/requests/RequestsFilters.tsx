import { CalendarClock, RotateCcw } from 'lucide-react'
import { useCallback, useId } from 'react'
import '../../../components/form/form.css'
import '../../../components/data/FilterBar.css'
import { SearchBox } from '../../medical-requests/tracking/hub/RequestFilters.tsx'
import { hasFilters, NO_VESSEL, type RequestQuery } from './requestQuery.ts'
import { qt } from './requestText.ts'
import { REQUEST_KINDS, type RecordRequestOptions } from './types.ts'

type RequestsFiltersProps = {
  query: RequestQuery
  /** Null while loading. */
  options: RecordRequestOptions | null
  onChange: (patch: Partial<RequestQuery>) => void
  onReset: () => void
}

export function RequestsFilters({ query, options, onChange, onReset }: RequestsFiltersProps) {
  const search = useCallback((q: string) => onChange({ q }), [onChange])
  const people = (items: readonly { id: number; name: string }[] | undefined) => (items ?? []).map((item) => ({ value: String(item.id), label: item.name }))
  // Without clinical access the API offers one kind only, so there is nothing to choose.
  const kinds = REQUEST_KINDS.filter((kind) => options?.kinds.includes(kind))
  return (
    <form role="search" aria-label={qt('filters.label')} className="filter-bar hub__filters print-hidden" onSubmit={(event) => event.preventDefault()}>
      <SearchBox value={query.q} onSearch={search} placeholder={qt('filters.search')} />
      {kinds.length > 1 ? (
        <Choice
          label={qt('filters.kind')}
          all={qt('filters.allKinds')}
          value={query.kind}
          options={kinds.map((value) => ({ value, label: qt(`kind.${value}`) }))}
          onChange={(value) => onChange({ kind: REQUEST_KINDS.find((kind) => kind === value) ?? '' })}
        />
      ) : null}
      <Choice
        label={qt('filters.reason')}
        all={qt('filters.allReasons')}
        value={query.reason}
        options={(options?.reasons ?? []).map((reason) => ({ value: reason.code, label: reason.name }))}
        onChange={(reason) => onChange({ reason })}
      />
      <Choice
        label={qt('filters.assignee')}
        all={qt('filters.allAssignees')}
        value={query.assigneeId ? String(query.assigneeId) : ''}
        options={people(options?.assignees)}
        onChange={(value) => onChange({ assigneeId: value ? Number(value) : null })}
      />
      <Choice
        label={qt('filters.vessel')}
        all={qt('filters.allVessels')}
        value={query.vessel}
        options={[...people(options?.vessels), { value: NO_VESSEL, label: qt('filters.noVessel') }]}
        onChange={(vessel) => onChange({ vessel })}
      />
      {query.view === 'closed' ? null : (
        <button type="button" className="button" aria-pressed={query.overdue} onClick={() => onChange({ overdue: !query.overdue })}>
          <CalendarClock size={15} aria-hidden="true" />
          {qt('filters.overdue')}
        </button>
      )}
      <button type="button" className="button" disabled={!hasFilters(query)} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {qt('filters.reset')}
      </button>
    </form>
  )
}

type ChoiceProps = {
  label: string
  /** The first choice: no filter. */
  all: string
  value: string
  options: readonly { value: string; label: string }[]
  onChange: (value: string) => void
}

function Choice({ label, all, value, options, onChange }: ChoiceProps) {
  const id = useId()
  // A choice from an address whose name isn't known (still loading, or gone) keeps its place in the list.
  const shown = value && !options.some((option) => option.value === value) ? [...options, { value, label: value }] : options
  return (
    <div className="field hub__filter">
      <label className="field__label" htmlFor={id}>
        {label}
      </label>
      <select id={id} className="field__control" value={value} onChange={(event) => onChange(event.target.value)}>
        <option value="">{all}</option>
        {shown.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>
    </div>
  )
}
