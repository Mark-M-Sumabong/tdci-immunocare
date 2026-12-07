import type { PackageRecommendation, Recommendation, ScheduleRecommendation } from '../types/medicalRequest.ts'
import { requestJson } from './http.ts'

/** Recommendations for the right rail (TODO(recommendations): fixed rules per purpose for now). */
export interface RecommendationService {
  /** Step 1's AI Assist. Rejects with ApiProblem kind 'not-found' when the crew member or purpose is not available. */
  get(crewMemberId: number, purposeId: number, signal?: AbortSignal): Promise<Recommendation>
  /**
   * Step 2's package recommendation. Rejects with ApiProblem kind 'not-found' when the crew member or purpose is not
   * available, or the deployment isn't the crew member's.
   */
  package(crewMemberId: number, purposeId: number, deploymentId: number | null, signal?: AbortSignal): Promise<PackageRecommendation>
  /**
   * Step 3's schedule optimisation for the draft's saved schedule. Rejects with ApiProblem kind 'not-found' when the
   * draft isn't the caller's.
   */
  schedule(draftId: number, signal?: AbortSignal): Promise<ScheduleRecommendation>
}

export const apiRecommendationService: RecommendationService = {
  get: (crewMemberId, purposeId, signal) =>
    requestJson<Recommendation>('/recommendations', { query: { crewMemberId, purposeId }, signal }),
  package: (crewMemberId, purposeId, deploymentId, signal) =>
    requestJson<PackageRecommendation>('/recommendations/package', { query: { crewMemberId, purposeId, deploymentId }, signal }),
  schedule: (draftId, signal) => requestJson<ScheduleRecommendation>('/recommendations/schedule', { query: { draftId }, signal }),
}
