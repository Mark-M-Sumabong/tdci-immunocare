export type ReadinessTrendPoint = {
  /** Month, "YYYY-MM". */
  month: string
  /** Crew medically ready at the end of the month, in percent. */
  readyPercent: number
  /** Readiness target for that month, in percent. */
  targetPercent: number
}
