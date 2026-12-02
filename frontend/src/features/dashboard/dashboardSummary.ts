/**
 * Headline numbers for the dashboard KPI row.
 * Module 7 will load this from the API. Until then the dashboard uses sampleDashboardSummary.
 */
export type DashboardSummary = {
  /** All crew in the selected period. */
  totalCrew: number
  /** Change in total crew against the previous period, in percent (3.2 means +3.2%). */
  totalCrewChangePercent: number
  /** Crew cleared as medically fit. */
  medicallyReady: number
  /** Crew with a medical process still running. */
  inProcess: number
  /** Crew whose medical case needs action. */
  forAction: number
  /** Medical appointments scheduled for today. */
  appointmentsToday: number
  /** Medically ready crew who can be deployed now. */
  readyForDeployment: number
  /** Share of crew with valid PEME and certificates, in percent. */
  medicalCompliancePercent: number
  /** Change in compliance against the previous period, in percentage points. */
  medicalComplianceChangePoints: number
  /** Readiness the organization aims for, in percent (shown under the readiness donut). */
  readinessTargetPercent: number
}

/** Sample figures from the dashboard mockup (Jan 1 – Jun 25, 2026). */
export const sampleDashboardSummary: DashboardSummary = {
  totalCrew: 1248,
  totalCrewChangePercent: 3.2,
  medicallyReady: 982,
  inProcess: 201,
  forAction: 65,
  appointmentsToday: 37,
  readyForDeployment: 92,
  medicalCompliancePercent: 98.6,
  medicalComplianceChangePoints: 1.4,
  readinessTargetPercent: 95,
}
