/** Medical process turnaround time (TAT): days from request to clearance. */
export type TurnaroundSummary = {
  /** Average days for requests completed in the last `windowDays`; null when none were completed. */
  averageDays: number | null
  /** The same average for the `windowDays` before that; null when none were completed. */
  previousAverageDays: number | null
  /** Length of each comparison window, in days. */
  windowDays: number
}
