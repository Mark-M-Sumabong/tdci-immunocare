import type {
  ClinicDetails,
  ClinicPage,
  ClinicQuery,
  CoverageDefault,
  DaySlots,
  DeploymentOption,
  DocumentTypeOption,
  LookupOption,
  MonthAvailability,
  PackageDetails,
  PackageOption,
  ServiceTypeOption,
} from '../types/medicalRequest.ts'
import { requestJson } from './http.ts'

/**
 * The client's lists: for Step 1 purposes, requesting units and a crew member's current deployments; for Step 2
 * service types, the packages valid for a selection, a package's inclusions and the coverage policy default; for
 * Step 3 the clinics that can deliver the selection, a clinic's details, and its calendar and slots; for Step 4 the
 * document types.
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
  /** Active, accredited clinics that offer every selected service (and the package's), by name. */
  clinics(query: ClinicQuery, signal?: AbortSignal): Promise<ClinicPage>
  /** Rejects with ApiProblem kind 'not-found' when the clinic isn't offered. */
  clinic(clinicId: number, signal?: AbortSignal): Promise<ClinicDetails>
  /** Every day of `month` ("yyyy-MM"); `draftId` adds its joining-date limit and leaves out its own booking. */
  clinicAvailability(clinicId: number, month: string, draftId: number | null, signal?: AbortSignal): Promise<MonthAvailability>
  /** The day's slots; empty when the clinic is closed. */
  clinicSlots(clinicId: number, date: string, draftId: number | null, signal?: AbortSignal): Promise<DaySlots>
  /** Active document types, in display order. */
  documentTypes(signal?: AbortSignal): Promise<DocumentTypeOption[]>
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
  clinics: (query, signal) =>
    requestJson<ClinicPage>('/lookups/clinics', {
      query: {
        search: query.search.trim(),
        city: query.city,
        accreditation: query.accreditation,
        serviceTypeIds: query.serviceTypeIds.join(','),
        packageId: query.packageId,
        page: query.page,
      },
      signal,
    }),
  clinic: (clinicId, signal) => requestJson<ClinicDetails>(`/lookups/clinics/${clinicId}`, { signal }),
  clinicAvailability: (clinicId, month, draftId, signal) =>
    requestJson<MonthAvailability>(`/lookups/clinics/${clinicId}/availability`, { query: { month, draftId }, signal }),
  clinicSlots: (clinicId, date, draftId, signal) =>
    requestJson<DaySlots>(`/lookups/clinics/${clinicId}/slots`, { query: { date, draftId }, signal }),
  documentTypes: (signal) => requestJson<DocumentTypeOption[]>('/lookups/document-types', { signal }),
}
