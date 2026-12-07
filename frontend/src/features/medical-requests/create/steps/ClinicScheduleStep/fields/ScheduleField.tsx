import { useEffect, useId } from 'react'
import { CircleAlert } from 'lucide-react'
import { MonthCalendar, type CalendarDayState } from '../../../../../../components/calendar/MonthCalendar.tsx'
import { addMonths, monthOf } from '../../../../../../components/calendar/calendarDates.ts'
import { TimeSlotGrid, type TimeSlot } from '../../../../../../components/form/TimeSlotGrid.tsx'
import { t } from '../../../../../../i18n/i18n.ts'
import { FieldKey, type DayStatus } from '../../../../types/medicalRequest.ts'
import { formatTime } from '../../../format.ts'
import { firstError } from '../../../wizard/formModel.ts'
import { useMedicalRequestForm } from '../../../wizard/MedicalRequestFormContext.ts'
import { fieldControlId } from '../../RequestDetailsStep/requestDetailsSchema.ts'

/** How far ahead the calendar goes, in months after the current one. */
const MONTHS_AHEAD = 12

const DAY_STATE: Record<DayStatus, CalendarDayState> = {
  available: { tone: 'available' },
  full: { disabled: true, tone: 'unavailable' },
  closed: { disabled: true },
  past: { disabled: true },
  unavailable: { disabled: true, tone: 'unavailable' },
}

/**
 * "Select Date" and "Select Time" for the chosen clinic: the month's days coloured by availability (asked once per
 * clinic and month, and kept while the user moves between steps), then the chosen day's time slots. Choosing another
 * day clears the time.
 */
export function ScheduleField() {
  const { values, setValue, errors, today, clinicSchedule } = useMedicalRequestForm()
  const { calendarMonth, setCalendarMonth, availability, slots, loadAvailability, loadSlots, refresh } = clinicSchedule
  const dateErrorId = useId()
  const clinicId = values.clinic?.id ?? null
  const date = values.appointmentDate
  const minMonth = monthOf(today)
  const month = calendarMonth ?? (date ? monthOf(date) : minMonth)

  const monthData = clinicId !== null ? availability(clinicId, month) : undefined
  const dayData = clinicId !== null && date ? slots(clinicId, date) : undefined
  // Missing from the cache (first time, or forgotten by refresh) means it must be asked for.
  const monthMissing = monthData === undefined
  const dayMissing = dayData === undefined

  useEffect(() => {
    if (clinicId !== null && monthMissing) {
      loadAvailability(clinicId, month)
    }
  }, [clinicId, month, monthMissing, loadAvailability])

  useEffect(() => {
    if (clinicId !== null && date && dayMissing) {
      loadSlots(clinicId, date)
    }
  }, [clinicId, date, dayMissing, loadSlots])

  if (clinicId === null) {
    return (
      <div className="clinic-schedule__when">
        <p className="clinic-schedule__empty">{t('medicalRequests.create.clinicSchedule.calendar.chooseClinicFirst')}</p>
      </div>
    )
  }

  const statuses = new Map((monthData?.data?.days ?? []).map((d) => [d.date, d.status]))
  const getDayState = (day: string): CalendarDayState => {
    const status = statuses.get(day)
    if (!status) {
      return { disabled: true }
    }
    return { ...DAY_STATE[status], description: t(`medicalRequests.create.clinicSchedule.calendar.status.${status}`) }
  }

  const chooseDate = (day: string) => {
    if (day === date) {
      return
    }
    setValue('appointmentDate', day)
    setValue('appointmentStartTime', '')
  }

  const timeSlots: TimeSlot[] = (dayData?.data?.slots ?? []).map((slot) => ({
    value: slot.startTime,
    label: formatTime(slot.startTime),
    disabled: slot.status !== 'available',
    status:
      slot.status === 'full'
        ? t('medicalRequests.create.clinicSchedule.slots.full')
        : slot.status === 'past'
          ? t('medicalRequests.create.clinicSchedule.slots.past')
          : undefined,
  }))
  // A saved time the slots no longer list (e.g. changed opening hours) stays shown so it can be seen and changed.
  if (values.appointmentStartTime && dayData?.data && !timeSlots.some((s) => s.value === values.appointmentStartTime)) {
    timeSlots.unshift({ value: values.appointmentStartTime, label: formatTime(values.appointmentStartTime), disabled: true })
  }
  const dateError = firstError(errors, FieldKey.AppointmentDate)

  return (
    <div className="clinic-schedule__when">
      <div
        id={fieldControlId(FieldKey.AppointmentDate)}
        className="clinic-schedule__calendar"
        tabIndex={-1}
        aria-describedby={dateError ? dateErrorId : undefined}
      >
        <h3 className="clinic-schedule__heading">{t('medicalRequests.create.clinicSchedule.calendar.heading')}</h3>
        <MonthCalendar
          label={t('medicalRequests.create.clinicSchedule.calendar.label')}
          month={month}
          onMonthChange={setCalendarMonth}
          value={date || null}
          onChange={chooseDate}
          getDayState={getDayState}
          minMonth={minMonth}
          maxMonth={addMonths(minMonth, MONTHS_AHEAD)}
          today={today}
          previousMonthLabel={t('medicalRequests.create.clinicSchedule.calendar.previousMonth')}
          nextMonthLabel={t('medicalRequests.create.clinicSchedule.calendar.nextMonth')}
          loading={monthMissing}
          loadingText={t('medicalRequests.create.clinicSchedule.calendar.loading')}
          locale="en"
        />
        {monthData?.error ? (
          <p className="clinic-schedule__problem" role="alert">
            {t('medicalRequests.create.clinicSchedule.calendar.failed', { message: monthData.error })}{' '}
            <button type="button" className="button button--small" onClick={() => refresh(clinicId)}>
              {t('medicalRequests.create.clinicSchedule.calendar.retry')}
            </button>
          </p>
        ) : null}
        {dateError ? (
          <p id={dateErrorId} className="field__error">
            <CircleAlert size={14} aria-hidden="true" />
            {dateError}
          </p>
        ) : null}
      </div>

      <div className="clinic-schedule__slots">
        {date ? (
          <>
            <TimeSlotGrid
              name={fieldControlId(FieldKey.AppointmentStartTime)}
              label={t('medicalRequests.create.clinicSchedule.slots.label')}
              slots={timeSlots}
              value={values.appointmentStartTime || null}
              onChange={(time) => setValue('appointmentStartTime', time)}
              emptyText={
                dayData?.error
                  ? t('medicalRequests.create.clinicSchedule.slots.failed', { message: dayData.error })
                  : t('medicalRequests.create.clinicSchedule.slots.closed')
              }
              loading={dayMissing}
              loadingText={t('medicalRequests.create.clinicSchedule.slots.loading')}
              required
              requiredText={t('medicalRequests.create.details.requiredText')}
              error={firstError(errors, FieldKey.AppointmentStartTime)}
              columns={2}
            />
            {dayData?.error ? (
              <button type="button" className="button button--small clinic-schedule__retry" onClick={() => refresh(clinicId)}>
                {t('medicalRequests.create.clinicSchedule.calendar.retry')}
              </button>
            ) : null}
          </>
        ) : (
          <>
            <h3 className="clinic-schedule__heading">{t('medicalRequests.create.clinicSchedule.slots.label')}</h3>
            <p className="clinic-schedule__empty">{t('medicalRequests.create.clinicSchedule.slots.chooseDateFirst')}</p>
            {firstError(errors, FieldKey.AppointmentStartTime) ? (
              <p className="field__error">
                <CircleAlert size={14} aria-hidden="true" />
                {firstError(errors, FieldKey.AppointmentStartTime)}
              </p>
            ) : null}
          </>
        )}
      </div>
    </div>
  )
}
