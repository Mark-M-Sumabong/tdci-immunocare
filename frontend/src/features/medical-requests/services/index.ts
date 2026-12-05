import { apiCrewService, type CrewService } from './crewService.ts'
import { apiDraftService, type DraftService } from './draftService.ts'
import { apiLookupService, type LookupService } from './lookupService.ts'
import { apiRecommendationService, type RecommendationService } from './recommendationService.ts'

/** Everything the Create Medical Request screens fetch or save. Tests pass mocks (mockServices.ts). */
export type MedicalRequestServices = {
  crew: CrewService
  lookups: LookupService
  recommendations: RecommendationService
  drafts: DraftService
}

/** The real implementations, calling /api/medical-requests. */
export const apiServices: MedicalRequestServices = {
  crew: apiCrewService,
  lookups: apiLookupService,
  recommendations: apiRecommendationService,
  drafts: apiDraftService,
}

export type { CrewService, DraftService, LookupService, RecommendationService }
export { ApiProblem, type ApiProblemKind } from './http.ts'
