import { useId } from 'react'
import { CircleAlert } from 'lucide-react'
import { TimeSlotGrid, type TimeSlot } from '../form/TimeSlotGrid.tsx'
import { MonthCalendar, type CalendarDayState } from './MonthCalendar.tsx'
import './SlotPicker.css'

/** One day of the month: how it looks, and its time slots when it has any. */
export type SlotPickerDay = {
  /** "YYYY-MM-DD". */
  date: string
  state: CalendarDayState
  slots: readonly TimeSlot[]
}

/** The chosen day and time; either may be null. */
export type SlotChoice = { date: string | null; time: string | null }

export type SlotPickerTexts = {
  /** Names the calendar, e.g. "Appointment date". */
  calendarLabel: string
  /** The time slots' legend, e.g. "Select Time". */
  slotsLabel: string
  previousMonth: string
  nextMonth: string
  /** While the month loads. */
  loading: string
  /** Before a day is chosen, e.g. "Choose a date to see its times." */
  chooseDateFirst: string
  /** A chosen day without slots, e.g. "The clinic is closed on this day." */
  noSlots: string
  required?: string
}

type SlotPickerProps = {
  /** Groups the time radios; also the base of their ids. Must be unique on the page. */
  name: string
  /** The month shown, "YYYY-MM". */
  month: string
  onMonthChange: (month: string) => void
  /** The month's days. A day not listed can't be chosen (e.g. while loading). */
  days: readonly SlotPickerDay[]
  value: SlotChoice
  /** Choosing another day clears the time. */
  onChange: (choice: SlotChoice) => void
  minMonth?: string
  maxMonth?: string
  /** "YYYY-MM-DD", e.g. today on the clinic's clock. */
  today?: string
  loading?: boolean
  /** Shown under the calendar, e.g. why the month couldn't be loaded. */
  problem?: string
  dateError?: string
  timeError?: string
  required?: boolean
  texts: SlotPickerTexts
  /** For the month and weekday names. */
  locale?: string
  className?: string
}

/**
 * A month calendar and the chosen day's time slots, for one clinic: MonthCalendar and TimeSlotGrid from Step 3,
 * driven by one month of data (each day with its slots), so the dialogs need one request per month. Controlled:
 * the caller loads the month and keeps the choice. Side by side when there is room, stacked otherwise (it follows
 * its own width, so it works in a dialog). Every visible text comes from the caller.
 */
export function SlotPicker({
  name,
  month,
  onMonthChange,
  days,
  value,
  onChange,
  minMonth,
  maxMonth,
  today,
  loading = false,
  problem,
  dateError,
  timeError,
  required = false,
  texts,
  locale,
  className,
}: SlotPickerProps) {
  const dateErrorId = useId()
  const byDate = new Map(days.map((day) => [day.date, day]))
  const chosenDay = value.date ? byDate.get(value.date) : undefined

  const getDayState = (date: string): CalendarDayState => byDate.get(date)?.state ?? { disabled: true }

  const chooseDate = (date: string) => {
    if (date !== value.date) {
      onChange({ date, time: null })
    }
  }

  const slots: TimeSlot[] = [...(chosenDay?.slots ?? [])]
  // A chosen time the day no longer lists stays shown, disabled, so it can be seen and changed.
  if (value.time && chosenDay && !slots.some((slot) => slot.value === value.time)) {
    slots.unshift({ value: value.time, label: value.time, disabled: true })
  }

  return (
    <div className={`slot-picker${className ? ` ${className}` : ''}`}>
      <div className="slot-picker__layout">
        <div className="slot-picker__calendar" aria-describedby={dateError ? dateErrorId : undefined}>
          <MonthCalendar
            label={texts.calendarLabel}
            month={month}
            onMonthChange={onMonthChange}
            value={value.date}
            onChange={chooseDate}
            getDayState={getDayState}
            minMonth={minMonth}
            maxMonth={maxMonth}
            today={today}
            previousMonthLabel={texts.previousMonth}
            nextMonthLabel={texts.nextMonth}
            loading={loading}
            loadingText={texts.loading}
            locale={locale}
          />
          {problem ? (
            <p className="slot-picker__problem" role="alert">
              {problem}
            </p>
          ) : null}
          {dateError ? (
            <p id={dateErrorId} className="field__error">
              <CircleAlert size={14} aria-hidden="true" />
              {dateError}
            </p>
          ) : null}
        </div>

        <div className="slot-picker__slots">
          {value.date ? (
            <TimeSlotGrid
              name={name}
              label={texts.slotsLabel}
              slots={slots}
              value={value.time}
              onChange={(time) => onChange({ date: value.date, time })}
              emptyText={texts.noSlots}
              loading={loading}
              loadingText={texts.loading}
              required={required}
              requiredText={texts.required}
              error={timeError}
              columns={2}
            />
          ) : (
            <>
              <p className="slot-picker__heading">{texts.slotsLabel}</p>
              <p className="slot-picker__empty">{texts.chooseDateFirst}</p>
              {timeError ? (
                <p className="field__error">
                  <CircleAlert size={14} aria-hidden="true" />
                  {timeError}
                </p>
              ) : null}
            </>
          )}
        </div>
      </div>
    </div>
  )
}
