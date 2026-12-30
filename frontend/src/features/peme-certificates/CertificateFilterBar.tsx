import { RotateCcw, X } from 'lucide-react'
import { useCallback } from 'react'
import '../../components/form/form.css'
import '../../components/data/FilterBar.css'
import { SearchBox } from '../medical-requests/tracking/hub/RequestFilters.tsx'
import { Choice, PeriodDates } from '../workforce-readiness/filterParts.tsx'
import { DEFAULT_PRESET, EXPIRY_PERIODS, expiryDays, isNarrowed, type CertificateQuery, type ExpiryPeriod } from './certificateQuery.ts'
import { codeText, pt } from './certificateText.ts'
import { CERTIFICATE_STATUSES, RENEWALS, type CertificateOptions } from './types.ts'

type CertificateFilterBarProps = {
  query: CertificateQuery
  /** The company's today. */
  today: string
  /** Null while loading. */
  options: CertificateOptions | null
  optionsError: boolean
  /** Every change starts again on the first page. */
  onChange: (patch: Partial<CertificateQuery>) => void
  onReset: () => void
}

const PERIODS = [...(Object.keys(EXPIRY_PERIODS) as ExpiryPeriod[]), 'custom'] as const

export function CertificateFilterBar({ query, today, options, optionsError, onChange, onReset }: CertificateFilterBarProps) {
  const search = useCallback((q: string) => onChange({ q }), [onChange])
  const choices = <Value extends string>(group: string, codes: readonly Value[]) => codes.map((value) => ({ value, label: codeText(group, value) }))
  // A choice from an address whose name isn't known (still loading, or gone) keeps its place in the list.
  const named = (items: { value: string; label: string }[], current: string) =>
    current && !items.some((item) => item.value === current) ? [...items, { value: current, label: current }] : items
  const vessel = query.vesselId ? String(query.vesselId) : ''

  const applied: { name: string; remove: Partial<CertificateQuery> }[] = []
  if (query.preset !== 'all') {
    applied.push({ name: pt(`tiles.${query.preset}`), remove: { preset: 'all' } })
  }
  if (query.required) {
    applied.push({ name: pt('filters.requiredOnly'), remove: { required: false } })
  }

  return (
    <form role="search" aria-label={pt('filters.label')} className="filter-bar hub__filters" onSubmit={(event) => event.preventDefault()}>
      <SearchBox value={query.q} onSearch={search} placeholder={pt('filters.searchPlaceholder')} />
      <Choice
        label={pt('filters.type')}
        all={pt('filters.allTypes')}
        value={query.type}
        options={named((options?.types ?? []).map(({ type, name }) => ({ value: type, label: name })), query.type)}
        onChange={(type) => onChange({ type })}
      />
      <Choice label={pt('filters.status')} all={pt('filters.anyStatus')} value={query.status} options={choices('status', CERTIFICATE_STATUSES)} onChange={(status) => onChange({ status })} />
      <Choice label={pt('filters.renewal')} all={pt('filters.anyRenewal')} value={query.renewal} options={choices('renewal', RENEWALS)} onChange={(renewal) => onChange({ renewal })} />
      <Choice
        label={pt('filters.expires')}
        all={pt('filters.anyExpiry')}
        value={query.expires}
        options={PERIODS.map((value) => ({ value, label: pt(`filters.expiresChoice.${value}`) }))}
        onChange={(expires) => {
          // Choosing dates starts from the days shown now.
          const days = expires === 'custom' ? (expiryDays(query, today) ?? expiryDays({ expires: '90d', from: '', to: '' }, today)) : null
          onChange({ expires, from: days?.from ?? '', to: days?.to ?? '' })
        }}
      />
      {query.expires === 'custom' ? (
        <PeriodDates
          from={query.from}
          to={query.to}
          onChange={(from, to) => onChange({ from, to })}
          label={(end) => pt(`filters.${end}`)}
          invalidText={pt('filters.datesInvalid')}
        />
      ) : null}
      <Choice
        label={pt('filters.vessel')}
        all={pt('filters.allVessels')}
        value={vessel}
        options={named((options?.vessels ?? []).map(({ id, name }) => ({ value: String(id), label: name })), vessel)}
        onChange={(value) => onChange({ vesselId: value ? Number(value) : null })}
      />
      <Choice
        label={pt('filters.position')}
        all={pt('filters.allPositions')}
        value={query.position}
        options={named((options?.positions ?? []).map((value) => ({ value, label: value })), query.position)}
        onChange={(position) => onChange({ position })}
      />
      <button type="button" className="button" disabled={query.preset === DEFAULT_PRESET && !isNarrowed(query)} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {pt('filters.reset')}
      </button>
      {applied.map(({ name, remove }) => (
        <p key={name} className="workforce__applied">
          {pt('filters.showing', { name })}
          <button type="button" aria-label={pt('filters.remove', { name })} onClick={() => onChange(remove)}>
            <X size={14} aria-hidden="true" />
          </button>
        </p>
      ))}
      {optionsError ? (
        <p className="field__hint" role="status">
          {pt('filters.optionsFailed')}
        </p>
      ) : null}
    </form>
  )
}
