import { RotateCcw } from 'lucide-react'
import { SelectField } from '../../components/form/SelectField.tsx'
import '../../components/data/FilterBar.css'
import { endMonths, monthsBetween, monthsOf, REPORT_PERIODS, startingIn, writeReportQuery, type ReportPeriod, type ReportQuery } from './reportQuery.ts'
import { monthText, rt } from './reportText.ts'
import type { ReportOptions } from './types.ts'

type ReportFilterBarProps = {
  query: ReportQuery
  options: ReportOptions
  onChange: (patch: Partial<ReportQuery>) => void
  onReset: () => void
}

const monthChoices = (months: readonly string[], current: string) =>
  // A month from an address that is out of range keeps its place, so the box never shows another one.
  (months.includes(current) ? months : [current, ...months]).map((month) => ({ value: month, label: monthText(month) }))

/** Period, purpose and, for those who may compare clinics, clinic. Every choice applies at once. */
export function ReportFilterBar({ query, options, onChange, onReset }: ReportFilterBarProps) {
  const months = monthsOf(query, options.thisMonth)
  const named = (items: ReportOptions['purposes'], current: number | null) => {
    const choices = items.map(({ id, name }) => ({ value: String(id), label: name }))
    return current === null || items.some((item) => item.id === current)
      ? choices
      : [...choices, { value: String(current), label: rt('filters.unknown', { id: current }) }]
  }
  const id = (value: string) => (value ? Number(value) : null)

  return (
    <form aria-label={rt('filters.label')} className="filter-bar reports__filters print-hidden" onSubmit={(event) => event.preventDefault()}>
      <SelectField
        label={rt('filters.period')}
        value={query.period}
        options={REPORT_PERIODS.map((value) => ({ value, label: rt(`filters.periods.${value}`) }))}
        // Choosing months starts from the ones shown now.
        onChange={(value) => onChange({ period: value as ReportPeriod, ...(value === 'custom' ? months : { from: '', to: '' }) })}
      />
      {query.period === 'custom' ? (
        <>
          <SelectField
            label={rt('filters.from')}
            value={query.from}
            options={monthChoices(monthsBetween(options.earliestMonth, options.thisMonth), query.from)}
            onChange={(from) => onChange(startingIn(from, query.to, options))}
          />
          <SelectField label={rt('filters.to')} value={query.to} options={monthChoices(endMonths(query.from, options), query.to)} onChange={(to) => onChange({ to })} />
        </>
      ) : null}
      <SelectField
        label={rt('filters.purpose')}
        placeholder={rt('filters.allPurposes')}
        value={String(query.purposeId ?? '')}
        options={named(options.purposes, query.purposeId)}
        onChange={(value) => onChange({ purposeId: id(value) })}
      />
      {options.clinics ? (
        <SelectField
          label={rt('filters.clinic')}
          placeholder={rt('filters.allClinics')}
          value={String(query.clinicId ?? '')}
          options={named(options.clinics, query.clinicId)}
          onChange={(value) => onChange({ clinicId: id(value) })}
        />
      ) : null}
      <button type="button" className="button" disabled={writeReportQuery(query) === ''} onClick={onReset}>
        <RotateCcw size={15} aria-hidden="true" />
        {rt('filters.reset')}
      </button>
    </form>
  )
}
