import type { DeploymentOption, LookupOption } from '../types/medicalRequest.ts'
import { requestJson } from './http.ts'

/** The client's lists for Step 1: purposes, requesting units, and a crew member's current deployments. */
export interface LookupService {
  purposes(signal?: AbortSignal): Promise<LookupOption[]>
  requestingUnits(signal?: AbortSignal): Promise<LookupOption[]>
  /** Planned and Onboard deployments, soonest first; empty for an unknown or inactive crew member. */
  deployments(crewMemberId: number, signal?: AbortSignal): Promise<DeploymentOption[]>
}

export const apiLookupService: LookupService = {
  purposes: (signal) => requestJson<LookupOption[]>('/lookups/purposes', { signal }),
  requestingUnits: (signal) => requestJson<LookupOption[]>('/lookups/requesting-units', { signal }),
  deployments: (crewMemberId, signal) => requestJson<DeploymentOption[]>('/lookups/deployments', { query: { crewMemberId }, signal }),
}
