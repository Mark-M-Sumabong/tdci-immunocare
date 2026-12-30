import { useId, useState } from 'react'
import '../../components/form/form.css'
import { CustomDates } from '../medical-requests/tracking/hub/RequestFilters.tsx'
import { isValidPeriod } from './workforceQuery.ts'

// Parts the filter bars of Workforce Readiness and PEME & Certificates share.

type PeriodDatesProps = {
  from: string
  to: string
  onChange: (from: string, to: string) => void
  label: (end: 'from' | 'to') => string
  invalidText: string
}

/** The two days. They hold what is being typed, so a period chosen on a chart starts them again with its own days. */
export function PeriodDates({ from, to, onChange, label, invalidText }: PeriodDatesProps) {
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
      label={label}
      isValid={isValidPeriod}
      invalidText={invalidText}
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

/** One drop-down of a filter bar. */
export function Choice<Value extends string>({ label, all, value, options, onChange }: ChoiceProps<Value>) {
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
