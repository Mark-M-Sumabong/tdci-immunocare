import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { ChevronLeft, ChevronRight, LoaderCircle } from 'lucide-react'
import {
  addDays,
  addMonths,
  addMonthsToDate,
  dayOfWeek,
  firstOfMonth,
  formatCalendarDate,
  monthOf,
  monthWeeks,
} from './calendarDates.ts'
import './MonthCalendar.css'

/** How one day looks and whether it can be chosen. */
export type CalendarDayState = {
  /** The day can't be chosen. It can still be focused, so screen-reader users hear why. */
  disabled?: boolean
  /** The day's colour; `description` says what it means, because colour alone isn't enough. */
  tone?: 'available' | 'limited' | 'unavailable'
  /** Read after the date by screen readers and shown as a tooltip, e.g. "Fully booked". */
  description?: string
}

type MonthCalendarProps = {
  /** Names the calendar for screen readers, e.g. "Appointment date". */
  label: string
  /** The month shown, "YYYY-MM". */
  month: string
  onMonthChange: (month: string) => void
  /** The chosen date, "YYYY-MM-DD", or null. */
  value: string | null
  onChange: (date: string) => void
  /** Each day's state; without it every day can be chosen. */
  getDayState?: (date: string) => CalendarDayState
  /** The earliest and latest months the calendar moves to, "YYYY-MM". */
  minMonth?: string
  maxMonth?: string
  /** Marked as today ("YYYY-MM-DD"), e.g. today on the clinic's clock. */
  today?: string
  previousMonthLabel: string
  nextMonthLabel: string
  /** While the month's day states load: the days are shown but can't be chosen. */
  loading?: boolean
  loadingText?: string
  /** 0 = Sunday (default) … 6 = Saturday. */
  weekStartsOn?: number
  /** For the month and weekday names; the browser's language by default. */
  locale?: string
  className?: string
}

/**
 * An inline month calendar for choosing one date, as a grid: Tab moves into the grid (to the chosen day, else today,
 * else the first day that can be chosen), the arrow keys move by day and week, Home and End to the start and end of
 * the week, PageUp and PageDown by month, and Enter or Space chooses the focused day. Moving past the month's edge
 * shows the next or previous month. Every visible text comes from the caller (translated).
 */
export function MonthCalendar({
  label,
  month,
  onMonthChange,
  value,
  onChange,
  getDayState,
  minMonth,
  maxMonth,
  today,
  previousMonthLabel,
  nextMonthLabel,
  loading = false,
  loadingText,
  weekStartsOn = 0,
  locale,
  className,
}: MonthCalendarProps) {
  const titleId = useId()
  const labelId = useId()
  const grid = useRef<HTMLTableElement>(null)
  const moveFocus = useRef(false)
  const [focused, setFocused] = useState<string | null>(null)

  const stateOf = (date: string): CalendarDayState => (loading ? { disabled: true } : (getDayState?.(date) ?? {}))
  const weeks = monthWeeks(month, weekStartsOn)
  const days = weeks.flat().filter((d): d is string => d !== null)
  const active =
    focused && monthOf(focused) === month
      ? focused
      : [value, today].find((d) => d && monthOf(d) === month) ?? days.find((d) => !stateOf(d).disabled) ?? firstOfMonth(month)

  const canShow = (target: string) => (!minMonth || target >= minMonth) && (!maxMonth || target <= maxMonth)

  // After a key moved the focus, put the browser's focus on the newly active day (once it is rendered).
  useEffect(() => {
    if (moveFocus.current) {
      moveFocus.current = false
      grid.current?.querySelector<HTMLButtonElement>(`button[data-date="${active}"]`)?.focus()
    }
  }, [active])

  const focusDate = (date: string) => {
    const target = monthOf(date)
    if (!canShow(target)) {
      return
    }

    moveFocus.current = true
    setFocused(date)
    if (target !== month) {
      onMonthChange(target)
    }
  }

  const onKeyDown = (event: KeyboardEvent<HTMLButtonElement>, date: string) => {
    const weekday = (dayOfWeek(date) - weekStartsOn + 7) % 7
    const moves: Record<string, () => string> = {
      ArrowLeft: () => addDays(date, -1),
      ArrowRight: () => addDays(date, 1),
      ArrowUp: () => addDays(date, -7),
      ArrowDown: () => addDays(date, 7),
      Home: () => addDays(date, -weekday),
      End: () => addDays(date, 6 - weekday),
      PageUp: () => addMonthsToDate(date, event.shiftKey ? -12 : -1),
      PageDown: () => addMonthsToDate(date, event.shiftKey ? 12 : 1),
    }
    const move = moves[event.key]
    if (move) {
      event.preventDefault()
      focusDate(move())
    }
  }

  const weekdayNames = Array.from({ length: 7 }, (_, i) => {
    // 2023-01-01 was a Sunday.
    const date = addDays('2023-01-01', (weekStartsOn + i) % 7)
    return { short: formatCalendarDate(date, { weekday: 'short' }, locale), long: formatCalendarDate(date, { weekday: 'long' }, locale) }
  })
  const previous = addMonths(month, -1)
  const next = addMonths(month, 1)

  return (
    <div className={`month-calendar${className ? ` ${className}` : ''}`}>
      <div className="month-calendar__header">
        <button
          type="button"
          className="month-calendar__nav"
          aria-label={previousMonthLabel}
          disabled={!canShow(previous)}
          onClick={() => onMonthChange(previous)}
        >
          <ChevronLeft size={18} aria-hidden="true" />
        </button>
        <h3 id={titleId} className="month-calendar__title" aria-live="polite">
          {formatCalendarDate(firstOfMonth(month), { month: 'long', year: 'numeric' }, locale)}
        </h3>
        <button
          type="button"
          className="month-calendar__nav"
          aria-label={nextMonthLabel}
          disabled={!canShow(next)}
          onClick={() => onMonthChange(next)}
        >
          <ChevronRight size={18} aria-hidden="true" />
        </button>
      </div>
      {/* The grid is named by the label and the month shown, e.g. "Appointment date, February 2026". */}
      <span id={labelId} className="visually-hidden">
        {label}
      </span>
      <table ref={grid} role="grid" className="month-calendar__grid" aria-labelledby={`${labelId} ${titleId}`} aria-busy={loading || undefined}>
        <thead>
          <tr>
            {weekdayNames.map((name) => (
              <th key={name.long} scope="col" abbr={name.long}>
                {name.short}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {weeks.map((week, row) => (
            <tr key={row}>
              {week.map((date, column) => {
                if (date === null) {
                  return <td key={`blank-${column}`} role="gridcell" />
                }

                const state = stateOf(date)
                const selected = date === value
                const fullDate = formatCalendarDate(date, { weekday: 'long', month: 'long', day: 'numeric', year: 'numeric' }, locale)
                return (
                  <td key={date} role="gridcell" aria-selected={selected}>
                    <button
                      type="button"
                      data-date={date}
                      tabIndex={date === active ? 0 : -1}
                      className={[
                        'month-calendar__day',
                        state.tone ? `month-calendar__day--${state.tone}` : '',
                        state.disabled ? 'month-calendar__day--disabled' : '',
                        selected ? 'month-calendar__day--selected' : '',
                        date === today ? 'month-calendar__day--today' : '',
                      ]
                        .filter(Boolean)
                        .join(' ')}
                      aria-label={state.description ? `${fullDate}, ${state.description}` : fullDate}
                      aria-disabled={state.disabled || undefined}
                      aria-current={date === today ? 'date' : undefined}
                      title={state.description}
                      onFocus={() => setFocused(date)}
                      onKeyDown={(event) => onKeyDown(event, date)}
                      onClick={() => {
                        if (!state.disabled) {
                          onChange(date)
                        }
                      }}
                    >
                      {Number(date.slice(8, 10))}
                    </button>
                  </td>
                )
              })}
            </tr>
          ))}
        </tbody>
      </table>
      {loading && loadingText ? (
        <p className="month-calendar__status" role="status">
          <LoaderCircle className="month-calendar__spinner" size={14} aria-hidden="true" />
          {loadingText}
        </p>
      ) : null}
    </div>
  )
}
