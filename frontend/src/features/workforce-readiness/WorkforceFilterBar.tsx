import { RotateCcw, X } from 'lucide-react'
import { useCallback, useId, useState } from 'react'
import '../../components/form/form.css'
import '../../components/data/FilterBar.css'
import { CustomDates, SearchBox } from '../medical-requests/tracking/hub/RequestFilters.tsx'
import { BLOCKERS, JOINING_READINESS, PROGRESS, READINESS, type WorkforceFilterOptions } from './types.ts'
import { hasFilters, isValidPeriod, joiningDays, JOINING_PERIODS, type JoiningPeriod, type WorkforceQuery } from './workforceQuery.ts'
import { codeText, wt } from './workforceText.ts'

type WorkforceFilterBarProps = {
  query: WorkforceQuery
  /** The company's today. */
  today: string
  /** Null while loading. */
  options: WorkforceFilterOptions | null
  optionsError: boolean
  /** Every change starts again on the first page. */
  onChange: (patch: Partial<WorkforceQuery>) => void
  onReset: () => void
}

const PERIODS = [...(Object.keys(JOINING_PERIODS) as JoiningPeriod[]), 'custom'] as const

export function WorkforceFilterBar({ query, today, options, optionsError, onChange, onReset }: WorkforceFilterBarProps) {
  const search = useCallback((q: string) => onChange({ q }), [onChange])
  const choices = <Value extends string>(group: string, codes: readonly Value[]) => codes.map((value) => ({ value, label: codeText(group, value) }))
  // A choice from an address whose name isn't known (still loading, or gone) keeps its place in the list.
  const named = (items: { value: string; label: string }[], current: string) =>
    current && !items.some((item) => item.value === current) ? [...items, { value: current, label: current }] : items
  const vessels = (options?.vessels ?? []).map((vessel) => ({ value: String(vessel.id), label: vessel.name }))
  const vessel = query.vesselId ? String(query.vesselId) : ''
  const positions = (options?.positions ?? []).map((value) => ({ value, label: value }))

  const applied: { name: string; remove: Partial<WorkforceQuery> }[] = []
  if (query.preset) {
    applied.push({ name: wt(`tiles.${query.preset}`), remove: { preset: '' } })
  }
  if (query.joiningVesselId) {
    const name = options?.vessels.find((item) => item.id === query.joiningVesselId)?.name ?? wt('filters.oneVessel')
    applied.push({ name: wt('filters.joiningVessel', { name }), remove: { joiningVesselId: null } })
  }

  return (
    <form role="search" aria-label={wt('filters.label')} className="filter-bar hub__filters" onSubmit={(event) => event.preventDefault()}>
      <SearchBox value={query.q} onSearch={search} placeholder={wt('filters.searchPlaceholder')} />
      <Choice
        label={wt('filters.vessel')}
        all={wt('filters.allVessels')}
        value={vessel}
        options={named(vessels, vessel)}
        onChange={(value) => onChange({ vesselId: value ? Number(value) : null })}
      />
      <Choice
        label={wt('filters.position')}
        all={wt('filters.allPositions')}
        value={query.position}
        options={named(positions, query.position)}
        onChange={(position) => onChange({ position })}
      />
      <Choice
        label={wt('filters.readiness')}
        all={wt('filters.anyReadiness')}
        value={query.readiness}
        options={choices('readiness', READINESS)}
        onChange={(readiness) => onChange({ readiness })}
      />
      <Choice
        label={wt('filters.onJoining')}
        all={wt('filters.anyReadiness')}
        value={query.onJoining}
        options={choices('onJoining', JOINING_READINESS)}
        onChange={(onJoining) => onChange({ onJoining })}
      />
      <Choice
        label={wt('filters.blocker')}
        all={wt('filters.anyBlocker')}
        value={query.blocker}
        options={choices('blocker', BLOCKERS)}
        onChange={(blocker) => onChange({ blocker })}
      />
      <Choice
        label={wt('filters.progress')}
        all={wt('filters.anyProgress')}
        value={query.progress}
        options={choices('progress', PROGRESS)}
        onChange={(progress) => onChange({ progress })}
      />
      <Choice
        label={wt('filters.joining')}
        all={wt('filters.anyJoining')}
        value={query.joining}
        options={PERIODS.map((value) => ({ value, label: wt(`filters.joiningChoice.${value}`) }))}
        onChange={(joining) => {
          // Choosing dates starts from the days shown now.
          const days = joining === 'custom' ? (joiningDays(query, today) ?? joiningDays({ joining: '30d', from: '', to: '' }, today)) : null
          onChange({ joining, from: days?.from ?? '', to: days?.to ?? '' })
        }}
      />
      {query.joining === 'custom' ? <JoiningDates from={query.from} to={query.to} onChange={(from, to) => onChange({ from, to })} /> : null}
      <button type="button" className="button" disabled={!hasFilters(query)} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {wt('filters.reset')}
      </button>
      {applied.map(({ name, remove }) => (
        <p key={name} className="workforce__applied">
          {wt('filters.showing', { name })}
          <button type="button" aria-label={wt('filters.remove', { name })} onClick={() => onChange(remove)}>
            <X size={14} aria-hidden="true" />
          </button>
        </p>
      ))}
      {optionsError ? (
        <p className="field__hint" role="status">
          {wt('filters.optionsFailed')}
        </p>
      ) : null}
    </form>
  )
}

/** The two days. They hold what is being typed, so a week chosen on the chart starts them again with its own days. */
function JoiningDates({ from, to, onChange }: { from: string; to: string; onChange: (from: string, to: string) => void }) {
  const days = `${from}|${to}`
  const [held, setHeld] = useState({ days, version: 0 })
  if (held.days !== days) {
    setHeld({ days, version: held.version + 1 })
  }
  return (
    <CustomDates
      key={held.version}
      from={from}
      to={to}
      onChange={(nextFrom, nextTo) => {
        setHeld({ ...held, days: `${nextFrom}|${nextTo}` })
        onChange(nextFrom, nextTo)
      }}
      label={(end) => wt(`filters.${end}`)}
      isValid={isValidPeriod}
      invalidText={wt('filters.datesInvalid')}
    />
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
