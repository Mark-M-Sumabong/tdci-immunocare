import { CalendarCheck, RotateCcw, X } from 'lucide-react'
import { useCallback, useId } from 'react'
import '../../../components/form/form.css'
import '../../../components/data/FilterBar.css'
import { SearchBox } from '../../medical-requests/tracking/hub/RequestFilters.tsx'
import { COMPLIANCE_RESULTS, EXPIRY_CHOICES, MEDICAL_STATUSES, type RecordFilterOptions, type RecordPreset } from '../types.ts'
import { hasFilters, type RecordsQuery } from './recordsQuery.ts'
import { ht, rt } from './recordsText.ts'

type RecordsFiltersProps = {
  query: RecordsQuery
  /** Null while loading. */
  options: RecordFilterOptions | null
  optionsError: boolean
  /** Every change starts again on the first page. */
  onChange: (patch: Partial<RecordsQuery>) => void
  onReset: () => void
}

const PRESET_NAMES: Record<RecordPreset, string> = {
  'valid-clearances': 'tiles.validClearances',
  'expiring-soon': 'tiles.expiringSoon',
  'pending-updates': 'tiles.pendingUpdates',
  'fit-to-work': 'tiles.fitToWork',
  'review-due': 'table.reviewDue',
}

export function RecordsFilters({ query, options, optionsError, onChange, onReset }: RecordsFiltersProps) {
  const search = useCallback((q: string) => onChange({ q }), [onChange])
  // A choice from an address whose name isn't known (still loading, or gone) keeps its place in the list.
  const named = (items: readonly { value: string; label: string }[], current: string) =>
    current && !items.some((item) => item.value === current) ? [...items, { value: current, label: current }] : items
  const vessels = (options?.vessels ?? []).map((vessel) => ({ value: String(vessel.id), label: vessel.name }))
  const types = (options?.certificateTypes ?? []).map((type) => ({ value: type.code, label: type.name }))
  const presetName = query.preset ? ht(PRESET_NAMES[query.preset]) : null
  return (
    <form role="search" aria-label={ht('filters.label')} className="filter-bar hub__filters print-hidden" onSubmit={(event) => event.preventDefault()}>
      <SearchBox value={query.q} onSearch={search} placeholder={ht('filters.searchPlaceholder')} />
      <Choice
        label={ht('filters.status')}
        all={ht('filters.allStatuses')}
        value={query.status}
        options={MEDICAL_STATUSES.map((value) => ({ value, label: rt(`medicalStatus.${value}`) }))}
        onChange={(status) => onChange({ status })}
      />
      <Choice
        label={ht('filters.vessel')}
        all={ht('filters.allVessels')}
        value={query.vesselId ? String(query.vesselId) : ''}
        options={named(vessels, query.vesselId ? String(query.vesselId) : '')}
        onChange={(vessel) => onChange({ vesselId: vessel ? Number(vessel) : null })}
      />
      <Choice
        label={ht('filters.certificate')}
        all={ht('filters.allCertificates')}
        value={query.certificate}
        options={named(types, query.certificate)}
        onChange={(certificate) => onChange({ certificate })}
      />
      <Choice
        label={ht('filters.expiry')}
        all={ht('filters.allExpiry')}
        value={query.expiry}
        options={EXPIRY_CHOICES.map((value) => ({ value, label: ht(`filters.expiryChoice.${value}`) }))}
        onChange={(expiry) => onChange({ expiry })}
      />
      <Choice
        label={ht('filters.compliance')}
        all={ht('filters.allCompliance')}
        value={query.compliance}
        options={COMPLIANCE_RESULTS.map((value) => ({ value, label: rt(`compliance.${value}`) }))}
        onChange={(compliance) => onChange({ compliance })}
      />
      <button type="button" className="button" aria-pressed={query.preset === 'review-due'} onClick={() => onChange({ preset: query.preset === 'review-due' ? '' : 'review-due' })}>
        <CalendarCheck size={15} aria-hidden="true" />
        {ht('table.reviewDue')}
      </button>
      <button type="button" className="button" disabled={!hasFilters(query)} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {ht('filters.reset')}
      </button>
      {presetName ? (
        <p className="records__preset">
          {ht('filters.preset', { name: presetName })}
          <button type="button" aria-label={ht('filters.removePreset', { name: presetName })} onClick={() => onChange({ preset: '' })}>
            <X size={14} aria-hidden="true" />
          </button>
        </p>
      ) : null}
      {optionsError ? (
        <p className="field__hint" role="status">
          {ht('filters.optionsFailed')}
        </p>
      ) : null}
    </form>
  )
}

type ChoiceProps<Value extends string> = {
  label: string
  /** The first choice: no filter. */
  all: string
  value: Value | ''
  options: readonly { value: Value; label: string }[]
  onChange: (value: Value | '') => void
}

function Choice<Value extends string>({ label, all, value, options, onChange }: ChoiceProps<Value>) {
  const id = useId()
  return (
    <div className="field hub__filter">
      <label className="field__label" htmlFor={id}>
        {label}
      </label>
      <select id={id} className="field__control" value={value} onChange={(event) => onChange(event.target.value as Value | '')}>
        <option value="">{all}</option>
        {options.map((option) => (
          <option key={option.value} value={option.value}>
            {option.label}
          </option>
        ))}
      </select>
    </div>
  )
}
