/** Medical process turnaround time (TAT): days from request to clearance. */
export type TurnaroundSummary = {
  /** Average days from request to clearance in the selected period. */
  averageDays: number
  /** The same average for the previous period of equal length. */
  previousAverageDays: number
}

/**
 * Sample figures from the dashboard mockup.
 * Module 7 will calculate these from request and clearance dates.
 */
export const sampleTurnaround: TurnaroundSummary = {
  averageDays: 4.2,
  previousAverageDays: 5.1,
}
