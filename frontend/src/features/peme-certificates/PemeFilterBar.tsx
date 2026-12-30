import { RotateCcw } from 'lucide-react'
import { useCallback } from 'react'
import '../../components/form/form.css'
import '../../components/data/FilterBar.css'
import { SearchBox } from '../medical-requests/tracking/hub/RequestFilters.tsx'
import { Choice, PeriodDates } from '../workforce-readiness/filterParts.tsx'
import { pt } from './certificateText.ts'
import { APPOINTMENT_PERIODS, appointmentDays, isPemeNarrowed, PEME_GROUPS, visibleWaits, type AppointmentPeriod, type PemeGroup, type PemeQuery, type PemeStep } from './pemeQuery.ts'
import type { CertificateOptions } from './types.ts'

type PemeFilterBarProps = {
  query: PemeQuery
  today: string
  canSeeOutcome: boolean
  /** Null while loading. */
  options: CertificateOptions | null
  optionsError: boolean
  /** Every change starts again on the first page. */
  onChange: (patch: Partial<PemeQuery>) => void
  onReset: () => void
}

const PERIODS = [...(Object.keys(APPOINTMENT_PERIODS) as AppointmentPeriod[]), 'custom'] as const

export function PemeFilterBar({ query, today, canSeeOutcome, options, optionsError, onChange, onReset }: PemeFilterBarProps) {
  const search = useCallback((q: string) => onChange({ q }), [onChange])
  const steps: PemeStep[] = [...(Object.keys(PEME_GROUPS) as PemeGroup[]), ...visibleWaits(canSeeOutcome)]
  const clinic = query.clinicId ? String(query.clinicId) : ''
  const clinics = (options?.clinics ?? []).map(({ id, name }) => ({ value: String(id), label: name }))
  return (
    <form role="search" aria-label={pt('requests.filters.label')} className="filter-bar hub__filters" onSubmit={(event) => event.preventDefault()}>
      <SearchBox value={query.q} onSearch={search} placeholder={pt('requests.filters.searchPlaceholder')} />
      <Choice
        label={pt('requests.filters.show')}
        all={pt('requests.filters.open')}
        value={query.completed ? 'completed' : ''}
        options={[{ value: 'completed', label: pt('requests.filters.completed') }]}
        onChange={(value) => onChange({ completed: value === 'completed' })}
      />
      <Choice
        label={pt('requests.filters.waiting')}
        all={pt('requests.filters.anyStep')}
        value={query.step}
        options={steps.map((value) => ({ value, label: pt(`requests.waiting.${value}`) }))}
        onChange={(step) => onChange({ step })}
      />
      <Choice
        label={pt('requests.filters.target')}
        all={pt('requests.filters.anyTarget')}
        value={query.late ? 'late' : ''}
        options={[{ value: 'late', label: pt('requests.late') }]}
        onChange={(value) => onChange({ late: value === 'late' })}
      />
      <Choice
        label={pt('requests.filters.clinic')}
        all={pt('requests.filters.allClinics')}
        value={clinic}
        // A clinic from an address whose name isn't known keeps its place in the list.
        options={clinic && !clinics.some(({ value }) => value === clinic) ? [...clinics, { value: clinic, label: clinic }] : clinics}
        onChange={(value) => onChange({ clinicId: value ? Number(value) : null })}
      />
      <Choice
        label={pt('requests.filters.appointment')}
        all={pt('requests.filters.anyDay')}
        value={query.appointment}
        options={PERIODS.map((value) => ({ value, label: pt(`requests.filters.appointmentChoice.${value}`) }))}
        onChange={(appointment) => {
          // Choosing dates starts from the days shown now.
          const days = appointment === 'custom' ? (appointmentDays(query, today) ?? appointmentDays({ appointment: '30d', from: '', to: '' }, today)) : null
          onChange({ appointment, from: days?.from ?? '', to: days?.to ?? '' })
        }}
      />
      {query.appointment === 'custom' ? (
        <PeriodDates
          from={query.from}
          to={query.to}
          onChange={(from, to) => onChange({ from, to })}
          label={(end) => pt(`requests.filters.${end}`)}
          invalidText={pt('filters.datesInvalid')}
        />
      ) : null}
      <button type="button" className="button" disabled={!isPemeNarrowed(query)} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {pt('filters.reset')}
      </button>
      {optionsError ? (
        <p className="field__hint" role="status">
          {pt('requests.filters.optionsFailed')}
        </p>
      ) : null}
    </form>
  )
}
