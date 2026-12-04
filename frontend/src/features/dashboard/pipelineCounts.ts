/**
 * Number of medical requests at each stage of the request workflow.
 */
export type RequestPipeline = {
  /** Raised by HR or crewing, not yet scheduled. */
  requested: number
  /** Booked with a clinic. */
  scheduled: number
  /** Tests done or results pending. */
  inProgress: number
  /** Results waiting for HR or medical review. */
  forReview: number
  /** Reviewed and closed (crew cleared). */
  completed: number
}
