import type { WorkforceBlocker } from '../workforce-readiness/types.ts'

export type AttentionCrew = {
  employeeNumber: string
  /** "Dela Cruz, Mark" */
  name: string
  vessel: string
  /** ISO date "YYYY-MM-DD". */
  joiningDate: string
  daysToJoining: number
  /** What is in the way, without any medical detail. */
  blocker: WorkforceBlocker | null
  progress: 'none' | 'late' | 'in-time'
}

/** Joining soon, not ready, and nothing will finish in time: Needs Attention in Workforce Readiness. */
export type CrewForAttention = {
  totalCount: number
  /** The soonest to join; null for a user who may not open Workforce Readiness. */
  items: AttentionCrew[] | null
}
