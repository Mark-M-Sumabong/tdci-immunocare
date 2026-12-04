export type Appointment = {
  id: string
  /** Start time, 24-hour "HH:mm". */
  time: string
  /** Number of crew booked in this slot. */
  crewCount: number
  /** Kind of medical appointment, e.g. "PEME (Pre-Employment)". */
  type: string
  clinic: string
}

export type AppointmentDay = {
  /** ISO date "YYYY-MM-DD". */
  date: string
  /** Appointments that day, earliest first. */
  appointments: Appointment[]
}
