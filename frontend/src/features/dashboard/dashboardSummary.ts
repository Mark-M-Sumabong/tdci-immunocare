/**
 * Headline numbers for the KPI row and the readiness donut. Readiness and compliance come from the medical records, by
 * the rules of Workforce Readiness and the records hub. "Last month" means its last day.
 */
export type DashboardSummary = {
  /** Active crew. */
  totalCrew: number
  /** Crew ready today, with or without restrictions. */
  medicallyReady: number
  /** Crew who aren't ready and have an open medical request. */
  inProcess: number
  /** Crew who aren't ready and have no open medical request. */
  forAction: number
  /** Crew booked for a medical appointment today. */
  appointmentsToday: number
  /** Medically ready crew marked available for deployment. */
  readyForDeployment: number
  /** Compliant crew, as in the crew medical records, in percent. */
  medicalCompliancePercent: number
  /** Change in compliance against last month, in percentage points; null when nobody had a record yet. */
  medicalComplianceChangePoints: number | null
  /** Readiness the organization aims for, in percent (shown under the readiness donut). */
  readinessTargetPercent: number
}
