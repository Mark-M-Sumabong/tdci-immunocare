export type ReadinessTrendPoint = {
  /** Month, "YYYY-MM". */
  month: string
  /** Crew medically ready at the end of the month, in percent. */
  readyPercent: number
  /** Readiness target for that month, in percent. */
  targetPercent: number
}

/**
 * Sample monthly readiness from the dashboard mockup (Jan – Jun 2026).
 * Module 7 will load this from the API.
 */
export const sampleReadinessTrend: ReadinessTrendPoint[] = [
  { month: '2026-01', readyPercent: 72.4, targetPercent: 95 },
  { month: '2026-02', readyPercent: 74.0, targetPercent: 95 },
  { month: '2026-03', readyPercent: 75.9, targetPercent: 95 },
  { month: '2026-04', readyPercent: 76.8, targetPercent: 95 },
  { month: '2026-05', readyPercent: 77.8, targetPercent: 95 },
  { month: '2026-06', readyPercent: 78.7, targetPercent: 95 },
]
