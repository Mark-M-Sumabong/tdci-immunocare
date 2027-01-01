import type { ReactNode } from 'react'
import { formatCalendarDate } from '../../../components/calendar/calendarDates.ts'
import { formatCount, formatTime } from '../../../utils/format.ts'
import { codeText, counted, ct } from '../clinicText.ts'
import type { ClinicDay } from '../types.ts'
import { bookedText } from './dayText.ts'

/** The day chosen in the calendar, with its slots. `children` are what can be done with it. */
export function DayDetails({ day, capacityPerSlot, children }: { day: ClinicDay; capacityPerSlot: number; children?: ReactNode }) {
  const booked = bookedText(day)
  return (
    <section className="clinic-day">
      <h3 className="clinic__subtitle">{formatCalendarDate(day.date, { weekday: 'long', month: 'long', day: 'numeric', year: 'numeric' }, 'en')}</h3>
      <p className="hub__note">
        {codeText('calendar.status', day.status)}
        {day.closureReason ? `: ${day.closureReason}` : ''}
        {booked ? ` · ${booked}` : ''}
      </p>
      {day.affected > 0 ? <p className="hub__note clinic-day__affected">{counted('panel.affected', day.affected)}</p> : null}
      {children ? <div className="clinic-day__actions">{children}</div> : null}
      {day.slots.length > 0 ? (
        <table className="clinic-day__slots">
          <caption className="visually-hidden">{ct('calendar.slots')}</caption>
          <thead>
            <tr>
              <th scope="col">{ct('calendar.time')}</th>
              <th scope="col">{ct('calendar.bookedColumn')}</th>
              <th scope="col">{ct('table.columns.status')}</th>
            </tr>
          </thead>
          <tbody>
            {day.slots.map(({ startTime, status, booked }) => (
              <tr key={startTime}>
                <th scope="row">{formatTime(startTime)}</th>
                <td>
                  {formatCount(booked)} / {formatCount(capacityPerSlot)}
                </td>
                <td>{codeText('calendar.status', status)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      ) : null}
    </section>
  )
}
