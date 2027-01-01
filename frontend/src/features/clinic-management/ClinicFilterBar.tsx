import { RotateCcw, X } from 'lucide-react'
import { useCallback } from 'react'
import '../../components/form/form.css'
import '../../components/data/FilterBar.css'
import { SearchBox } from '../medical-requests/tracking/hub/RequestFilters.tsx'
import { Choice } from '../workforce-readiness/filterParts.tsx'
import { hasFilters, type ClinicQuery } from './clinicQuery.ts'
import { codeText, ct } from './clinicText.ts'
import { CLINIC_STATUSES, type ClinicOptions } from './types.ts'

type ClinicFilterBarProps = {
  query: ClinicQuery
  /** Null while loading. */
  options: ClinicOptions | null
  optionsError: boolean
  /** Every change starts again on the first page. */
  onChange: (patch: Partial<ClinicQuery>) => void
  onReset: () => void
}

export function ClinicFilterBar({ query, options, optionsError, onChange, onReset }: ClinicFilterBarProps) {
  const search = useCallback((q: string) => onChange({ q }), [onChange])
  // A choice from an address whose name isn't known (still loading, or gone) keeps its place in the list.
  const named = <Value extends string>(items: { value: Value; label: string }[], current: Value | '', label: string = current) =>
    current && !items.some((item) => item.value === current) ? [...items, { value: current, label }] : items
  const service = query.serviceId ? String(query.serviceId) : ''
  return (
    <form role="search" aria-label={ct('filters.label')} className="filter-bar hub__filters" onSubmit={(event) => event.preventDefault()}>
      <SearchBox value={query.q} onSearch={search} placeholder={ct('filters.searchPlaceholder')} />
      <Choice
        label={ct('filters.city')}
        all={ct('filters.allCities')}
        value={query.city}
        options={named((options?.cities ?? []).map((city) => ({ value: city, label: city })), query.city)}
        onChange={(city) => onChange({ city })}
      />
      <Choice
        label={ct('filters.service')}
        all={ct('filters.allServices')}
        value={service}
        options={named((options?.services ?? []).map(({ id, name }) => ({ value: String(id), label: name })), service)}
        onChange={(id) => onChange({ serviceId: id ? Number(id) : null })}
      />
      <Choice
        label={ct('filters.accreditation')}
        all={ct('filters.anyAccreditation')}
        value={query.accreditation}
        options={named((options?.accreditations ?? []).map(({ code, name }) => ({ value: code, label: name })), query.accreditation)}
        onChange={(accreditation) => onChange({ accreditation })}
      />
      <Choice
        label={ct('filters.status')}
        all={ct('filters.anyStatus')}
        value={query.status}
        options={CLINIC_STATUSES.map((value) => ({ value, label: codeText('status', value) }))}
        onChange={(status) => onChange({ status })}
      />
      <Choice
        label={ct('filters.attention')}
        all={ct('filters.anyAttention')}
        value={query.attention}
        options={named((options?.attention ?? []).map((value) => ({ value, label: codeText('attention', value) })), query.attention, codeText('attention', query.attention))}
        onChange={(attention) => onChange({ attention })}
      />
      <button type="button" className="button" disabled={!hasFilters(query)} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {ct('filters.reset')}
      </button>
      {query.preset ? (
        <p className="workforce__applied">
          {ct('filters.showing', { name: ct(`tiles.${query.preset}`) })}
          <button type="button" aria-label={ct('filters.remove', { name: ct(`tiles.${query.preset}`) })} onClick={() => onChange({ preset: '' })}>
            <X size={14} aria-hidden="true" />
          </button>
        </p>
      ) : null}
      {optionsError ? (
        <p className="field__hint" role="status">
          {ct('filters.optionsFailed')}
        </p>
      ) : null}
    </form>
  )
}
