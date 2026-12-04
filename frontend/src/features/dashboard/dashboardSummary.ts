/**
 * Headline numbers for the KPI row and the readiness donut.
 * "Last month" means the month-end snapshot before the current month.
 */
export type DashboardSummary = {
  /** Active crew. */
  totalCrew: number
  /** Change in total crew against last month, in percent (3.2 means +3.2%); null when there is no history. */
  totalCrewChangePercent: number | null
  /** Crew cleared as medically fit. */
  medicallyReady: number
  /** Crew with a medical process still running. */
  inProcess: number
  /** Crew whose medical case needs action. */
  forAction: number
  /** Crew booked for a medical appointment today. */
  appointmentsToday: number
  /** Medically ready crew who can be deployed now. */
  readyForDeployment: number
  /** Valid certificates as a share of the certificates required, in percent. */
  medicalCompliancePercent: number
  /** Change in compliance against last month, in percentage points; null when there is no history. */
  medicalComplianceChangePoints: number | null
  /** Readiness the organization aims for, in percent (shown under the readiness donut). */
  readinessTargetPercent: number
}
