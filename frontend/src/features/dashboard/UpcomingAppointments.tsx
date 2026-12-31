import { CalendarClock, MapPin } from 'lucide-react'
import { Panel } from '../../components/Panel.tsx'
import { formatCount, formatDate, formatTime, isToday } from '../../utils/format.ts'
import type { AppointmentDay } from './appointmentSchedule.ts'
import './UpcomingAppointments.css'

type UpcomingAppointmentsProps = {
  day: AppointmentDay
  className?: string
}

/** "Upcoming Appointments": the day's clinic appointments, earliest first. */
export function UpcomingAppointments({ day, className }: UpcomingAppointmentsProps) {
  const dateLabel = `${isToday(day.date) ? 'Today, ' : ''}${formatDate(day.date)}`

  return (
    <Panel
      title="Upcoming Appointments"
      icon={<CalendarClock size={18} aria-hidden="true" />}
      className={className}
      action={<span className="appointments__date">{dateLabel}</span>}
    >
      {day.appointments.length === 0 ? (
        <p className="appointments__empty">No appointments scheduled.</p>
      ) : (
        <ul className="appointments">
          {day.appointments.map((appointment) => (
            <li key={appointment.id} className="appointment">
              <time className="appointment__time" dateTime={`${day.date}T${appointment.time}`}>
                {formatTime(appointment.time)}
              </time>
              <span className="appointment__crew">
                {formatCount(appointment.crewCount)} Crew
              </span>
              <span className="appointment__details">
                <span className="appointment__type">{appointment.type}</span>
                <span className="appointment__clinic">
                  <MapPin size={12} aria-hidden="true" />
                  {appointment.clinic}
                </span>
              </span>
            </li>
          ))}
        </ul>
      )}
    </Panel>
  )
}
