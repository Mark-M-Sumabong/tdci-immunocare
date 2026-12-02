/**
 * Number of medical requests at each stage of the request workflow.
 * Module 7 will load this from the API. Until then the dashboard uses sampleRequestPipeline.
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

/** Sample figures from the dashboard mockup. */
export const sampleRequestPipeline: RequestPipeline = {
  requested: 316,
  scheduled: 298,
  inProgress: 201,
  forReview: 112,
  completed: 982,
}
