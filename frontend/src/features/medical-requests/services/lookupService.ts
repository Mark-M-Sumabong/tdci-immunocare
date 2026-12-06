import type { CoverageDefault, DeploymentOption, LookupOption, PackageDetails, PackageOption, ServiceTypeOption } from '../types/medicalRequest.ts'
import { requestJson } from './http.ts'

/**
 * The client's lists: for Step 1 purposes, requesting units and a crew member's current deployments; for Step 2
 * service types, the packages valid for a selection, a package's inclusions and the coverage policy default.
 */
export interface LookupService {
  purposes(signal?: AbortSignal): Promise<LookupOption[]>
  requestingUnits(signal?: AbortSignal): Promise<LookupOption[]>
  /** Planned and Onboard deployments, soonest first; empty for an unknown or inactive crew member. */
  deployments(crewMemberId: number, signal?: AbortSignal): Promise<DeploymentOption[]>
  /** Active service types, by sort order. */
  serviceTypes(signal?: AbortSignal): Promise<ServiceTypeOption[]>
  /** The packages valid for these services and this purpose; empty for no services. */
  packages(serviceTypeIds: readonly number[], purposeId: number, signal?: AbortSignal): Promise<PackageOption[]>
  /** Rejects with ApiProblem kind 'not-found' when the package is not available. */
  packageDetails(packageId: number, signal?: AbortSignal): Promise<PackageDetails>
  /** Rejects with ApiProblem kind 'not-found' when the crew member or purpose is not available. */
  coverageDefault(crewMemberId: number, purposeId: number, signal?: AbortSignal): Promise<CoverageDefault>
}

export const apiLookupService: LookupService = {
  purposes: (signal) => requestJson<LookupOption[]>('/lookups/purposes', { signal }),
  requestingUnits: (signal) => requestJson<LookupOption[]>('/lookups/requesting-units', { signal }),
  deployments: (crewMemberId, signal) => requestJson<DeploymentOption[]>('/lookups/deployments', { query: { crewMemberId }, signal }),
  serviceTypes: (signal) => requestJson<ServiceTypeOption[]>('/lookups/service-types', { signal }),
  packages: (serviceTypeIds, purposeId, signal) =>
    requestJson<PackageOption[]>('/lookups/packages', { query: { serviceTypeIds: serviceTypeIds.join(','), purposeId }, signal }),
  packageDetails: (packageId, signal) => requestJson<PackageDetails>(`/lookups/packages/${packageId}`, { signal }),
  coverageDefault: (crewMemberId, purposeId, signal) =>
    requestJson<CoverageDefault>('/coverage-default', { query: { crewMemberId, purposeId }, signal }),
}
