import type { Recommendation } from '../types/medicalRequest.ts'
import { requestJson } from './http.ts'

/** The AI Assist panel's recommendations (TODO(recommendations): fixed rules per purpose for now). */
export interface RecommendationService {
  /** Rejects with ApiProblem kind 'not-found' when the crew member or purpose is not available. */
  get(crewMemberId: number, purposeId: number, signal?: AbortSignal): Promise<Recommendation>
}

export const apiRecommendationService: RecommendationService = {
  get: (crewMemberId, purposeId, signal) =>
    requestJson<Recommendation>('/recommendations', { query: { crewMemberId, purposeId }, signal }),
}
