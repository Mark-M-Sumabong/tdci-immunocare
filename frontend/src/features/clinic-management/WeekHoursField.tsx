import { Plus, X } from 'lucide-react'
import { useId } from 'react'
import { FieldLabel, FieldMessages } from '../../components/form/FieldMessages.tsx'
import { describedBy, useFieldIds } from '../../components/form/fieldIds.ts'
import { codeText, ct } from './clinicText.ts'
import { WEEKDAYS, type Weekday } from './types.ts'
import { addPeriod, MAX_PERIODS, removePeriod, setPeriod, toggleDay, type Week } from './weekForm.ts'

type WeekHoursFieldProps = {
  week: Week
  onChange: (week: Week) => void
  error?: string
  disabled?: boolean
}

/** The week's opening hours: tick a day to open it, with more periods for a day with a break. */
export function WeekHoursField({ week, onChange, error, disabled }: WeekHoursFieldProps) {
  const ids = useFieldIds(undefined)
  const hint = ct('hours.hint')
  return (
    <div className="field" role="group" aria-labelledby={ids.label} aria-describedby={describedBy(ids, hint, error)}>
      <FieldLabel ids={ids} asText>
        {ct('hours.label')}
      </FieldLabel>
      <ul className="week-hours">
        {WEEKDAYS.map((day) => (
          <Day key={day} day={day} week={week} onChange={onChange} disabled={disabled} />
        ))}
      </ul>
      <FieldMessages ids={ids} hint={hint} error={error} />
    </div>
  )
}

function Day({ day, week, onChange, disabled }: { day: Weekday; week: Week; onChange: (week: Week) => void; disabled?: boolean }) {
  const id = useId()
  const name = codeText('day', day)
  const periods = week[day]
  return (
    <li className="week-hours__day">
      <label className="week-hours__name" htmlFor={id}>
        <input id={id} type="checkbox" checked={periods.length > 0} disabled={disabled} onChange={() => onChange(toggleDay(week, day))} />
        {name}
      </label>
      {periods.length === 0 ? (
        <span className="hub__muted">{ct('hours.closed')}</span>
      ) : (
        <div className="week-hours__periods">
          {periods.map((period, index) => (
            // The periods have no identity of their own; every value comes from the week.
            <span key={index} className="week-hours__period">
              {(['opensAt', 'closesAt'] as const).map((end) => (
                <input
                  key={end}
                  type="time"
                  className="field__control"
                  aria-label={ct(`hours.${end}`, { day: name, number: index + 1 })}
                  value={period[end]}
                  disabled={disabled}
                  onChange={(event) => onChange(setPeriod(week, day, index, { [end]: event.target.value }))}
                />
              ))}
              {index > 0 ? (
                <button
                  type="button"
                  className="week-hours__button"
                  aria-label={ct('hours.remove', { day: name, number: index + 1 })}
                  disabled={disabled}
                  onClick={() => onChange(removePeriod(week, day, index))}
                >
                  <X size={16} aria-hidden="true" />
                </button>
              ) : periods.length < MAX_PERIODS ? (
                <button type="button" className="week-hours__button" aria-label={ct('hours.add', { day: name })} title={ct('hours.addShort')} disabled={disabled} onClick={() => onChange(addPeriod(week, day))}>
                  <Plus size={16} aria-hidden="true" />
                </button>
              ) : null}
            </span>
          ))}
        </div>
      )}
    </li>
  )
}
