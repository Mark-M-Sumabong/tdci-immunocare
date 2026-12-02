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

/**
 * Sample schedule from the dashboard mockup.
 * Module 7 will load the real schedule from the API.
 */
export const sampleAppointmentDay: AppointmentDay = {
  date: '2026-06-25',
  appointments: [
    { id: 'a1', time: '08:00', crewCount: 12, type: 'PEME (Pre-Employment)', clinic: 'HealthFirst Clinic – Pasay' },
    { id: 'a2', time: '10:30', crewCount: 8, type: 'Medical Fit-to-Work', clinic: 'PrimeCare Medical Center' },
    { id: 'a3', time: '13:30', crewCount: 15, type: 'Laboratory / Diagnostics', clinic: 'MetroHealth Clinic' },
  ],
}
