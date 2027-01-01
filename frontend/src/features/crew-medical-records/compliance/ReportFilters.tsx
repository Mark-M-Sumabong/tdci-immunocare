import { RotateCcw } from 'lucide-react'
import '../../../components/data/FilterBar.css'
import { Choice } from '../../workforce-readiness/filterParts.tsx'
import { TrendRangePicker } from '../hub/TrendRangePicker.tsx'
import { hasScope, type ComplianceQuery } from './complianceQuery.ts'
import { choices, ct } from './complianceText.ts'
import type { ComplianceFilterOptions } from './types.ts'

type ReportFiltersProps = {
  query: ComplianceQuery
  today: string
  shown: { from: string; to: string } | null
  /** Null while loading. */
  options: ComplianceFilterOptions | null
  optionsError: boolean
  onChange: (patch: Partial<ComplianceQuery>) => void
  onReset: () => void
}

export function ReportFilters({ query, today, shown, options, optionsError, onChange, onReset }: ReportFiltersProps) {
  const { vessels, types, clinics, categories } = choices(options)
  // A choice from an address whose name isn't known (still loading, or gone) keeps its place in the list.
  const named = (items: readonly { value: string; label: string }[], current: string) =>
    current && !items.some((item) => item.value === current) ? [...items, { value: current, label: current }] : items
  const clinic = query.clinicId ? String(query.clinicId) : ''
  return (
    <form role="search" aria-label={ct('filters.label')} className="filter-bar hub__filters print-hidden" onSubmit={(event) => event.preventDefault()}>
      <TrendRangePicker query={query} today={today} shown={shown} onChange={onChange} />
      <Choice label={ct('filters.vessel')} all={ct('filters.allVessels')} value={query.vessel} options={named(vessels, query.vessel)} onChange={(vessel) => onChange({ vessel })} />
      <Choice label={ct('filters.type')} all={ct('filters.allTypes')} value={query.certificate} options={named(types, query.certificate)} onChange={(certificate) => onChange({ certificate })} />
      <Choice label={ct('filters.clinic')} all={ct('filters.allClinics')} value={clinic} options={named(clinics, clinic)} onChange={(id) => onChange({ clinicId: id ? Number(id) : null })} />
      <Choice label={ct('filters.category')} all={ct('filters.allCategories')} value={query.category} options={categories} onChange={(category) => onChange({ category })} />
      <button type="button" className="button" disabled={!hasScope(query)} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {ct('filters.reset')}
      </button>
      {optionsError ? (
        <p className="field__hint" role="status">
          {ct('filters.optionsFailed')}
        </p>
      ) : null}
    </form>
  )
}
