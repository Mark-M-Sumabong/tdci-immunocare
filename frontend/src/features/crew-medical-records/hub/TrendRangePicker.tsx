import { useId } from 'react'
import { CustomDates } from '../../medical-requests/tracking/hub/RequestFilters.tsx'
import { isValidRange, RECORD_RANGES, trendDates, type RecordRange, type RecordsQuery } from './recordsQuery.ts'
import { ht } from './recordsText.ts'

type TrendRangePickerProps = {
  query: Pick<RecordsQuery, 'range' | 'from' | 'to'>
  today: string
  /** The days shown now, to start choosing from. */
  shown: { from: string; to: string } | null
  onChange: (range: Pick<RecordsQuery, 'range' | 'from' | 'to'>) => void
}

/** The period the trends compare. It doesn't filter the table. */
export function TrendRangePicker({ query, today, shown, onChange }: TrendRangePickerProps) {
  const id = useId()
  return (
    <div className="records__range">
      <div className="field hub__filter">
        <label className="field__label" htmlFor={id}>
          {ht('range.label')}
        </label>
        <select
          id={id}
          className="field__control"
          value={query.range}
          onChange={(event) => {
            const range = event.target.value as RecordRange
            const dates = range === 'custom' ? (trendDates(query, today) ?? shown ?? { from: today, to: today }) : { from: '', to: '' }
            onChange({ range, ...dates })
          }}
        >
          {[...Object.keys(RECORD_RANGES), 'custom'].map((range) => (
            <option key={range} value={range}>
              {ht(`range.${range}`)}
            </option>
          ))}
        </select>
      </div>
      {query.range === 'custom' ? (
        <CustomDates
          from={query.from}
          to={query.to}
          onChange={(from, to) => onChange({ range: 'custom', from, to })}
          label={(end) => ht(`range.${end}`)}
          isValid={(from, to) => isValidRange(from, to, today)}
          invalidText={ht('range.invalid')}
        />
      ) : null}
    </div>
  )
}
